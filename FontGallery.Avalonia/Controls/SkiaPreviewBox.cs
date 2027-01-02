using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.TextInput;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using Avalonia.Threading;
using FontGallery.Services;
using SkiaSharp;

namespace FontGallery.Controls;

/// <summary>
/// Editable multi-line font preview drawn with Skia using an exact (file, faceIndex)
/// typeface. Supports word/CJK-aware wrapping, 2-D caret movement, keyboard and mouse
/// selection, clipboard, wheel scrolling and IME preedit.
/// </summary>
public sealed class SkiaPreviewBox : Control
{
    private const float Pad = 8f;

    private readonly DispatcherTimer _blink;
    private readonly PreviewImeClient _imeClient;
    private string _text = string.Empty;
    private string _preedit = string.Empty;
    private int _caret;
    private int _anchor;
    private int _desiredCol;
    private bool _caretVisible = true;
    private RefCountedTypeface? _typefaceRef;
    private List<VisualLine> _lines = new();
    private float _lineHeight = 24f;
    private float _scrollY;
    private bool _layoutDirty = true;
    private double _lastLayoutWidth = double.NaN;
    private double _lastLayoutHeight = double.NaN;

    public SkiaPreviewBox()
    {
        Focusable = true;
        _blink = new DispatcherTimer(TimeSpan.FromMilliseconds(500), DispatcherPriority.Normal, (_, _) =>
        {
            _caretVisible = !_caretVisible;
            InvalidateVisual();
        });
        _imeClient = new PreviewImeClient(this);
        TextInputMethodClientRequested += (_, e) => e.Client = _imeClient;
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    public string FontPath { get; set; } = string.Empty;
    public int FaceIndex { get; set; }
    public float FontSize { get; set; } = 22f;

    public string Text
    {
        get => _text;
        set
        {
            _text = value ?? string.Empty;
            _caret = Math.Min(_caret, _text.Length);
            _anchor = _caret;
            Changed();
        }
    }

    public int CaretIndex => _caret;

    /// <summary>Switches the rendered face; releases the previously loaded typeface once in-flight draws finish.</summary>
    public void SetFont(string? path, int faceIndex)
    {
        ReleaseTypefaceRef();
        FontPath = path ?? string.Empty;
        FaceIndex = faceIndex;
        _layoutDirty = true;
        InvalidateVisual();
    }

    /// <summary>Test hook: feeds the same path as real TextInput events.</summary>
    internal void SimulateTextInput(string text) => InsertText(text);

    /// <summary>Test hook: sets a selection range as mouse/shift-key would.</summary>
    internal void SimulateSelect(int anchor, int caret)
    {
        _anchor = Math.Clamp(anchor, 0, _text.Length);
        _caret = Math.Clamp(caret, 0, _text.Length);
        Changed();
    }

    internal int VisualLineCount => _lines.Count;
    internal bool IsBlinkTimerRunning => _blink.IsEnabled;
    internal void RefreshLayoutForTest() => EnsureLayout();

    private RefCountedTypeface? EnsureTypefaceRef()
    {
        if (_typefaceRef is null && !string.IsNullOrEmpty(FontPath))
        {
            _typefaceRef = new RefCountedTypeface(SKTypeface.FromFile(FontPath, FaceIndex));
        }
        return _typefaceRef;
    }

    private void ReleaseTypefaceRef()
    {
        var previous = _typefaceRef;
        _typefaceRef = null;
        previous?.Release();
    }

    private SKTypeface? Typeface => EnsureTypefaceRef()?.Typeface;

    private int SelMin => Math.Min(_anchor, _caret);
    private int SelMax => Math.Max(_anchor, _caret);
    private bool HasSelection => SelMin != SelMax;
    private string SelectedText => _text[SelMin..SelMax];

    public override void Render(DrawingContext context)
    {
        EnsureLayout();
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var textColor = isDark ? new SKColor(0xF0, 0xF0, 0xF0) : SKColors.Black;
        var selectionColor = isDark ? new SKColor(0x26, 0x4F, 0x78) : new SKColor(0xCC, 0xE8, 0xFF);
        var lease = EnsureTypefaceRef()?.TryAcquireLease();

        context.Custom(new PreviewDrawOperation(
            new Rect(0, 0, Bounds.Width, Bounds.Height),
            lease, FontSize, _lines.ToList(), _lineHeight, _scrollY,
            _caret, SelMin, SelMax, _preedit, IsFocused, _caretVisible,
            textColor, selectionColor));
    }

    protected override void OnSizeChanged(SizeChangedEventArgs e)
    {
        base.OnSizeChanged(e);
        _layoutDirty = true;
        InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (IsFocused)
        {
            _blink.Start();
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        _blink.Stop();
        ReleaseTypefaceRef();
        base.OnDetachedFromVisualTree(e);
    }

    protected override void OnGotFocus(FocusChangedEventArgs e)
    {
        base.OnGotFocus(e);
        _caretVisible = true;
        _blink.Start();
        InvalidateVisual();
    }

    protected override void OnLostFocus(FocusChangedEventArgs e)
    {
        base.OnLostFocus(e);
        _blink.Stop();
        _caretVisible = false;
        _preedit = string.Empty;
        InvalidateVisual();
    }

    protected override void OnTextInput(TextInputEventArgs e)
    {
        if (!string.IsNullOrEmpty(e.Text))
        {
            _preedit = string.Empty;
            InsertText(e.Text);
            e.Handled = true;
        }
        base.OnTextInput(e);
    }

    private static KeyModifiers GetCommandModifier() =>
        Application.Current?.PlatformSettings?.HotkeyConfiguration.CommandModifiers
        ?? (OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control);

    protected override void OnKeyDown(KeyEventArgs e)
    {
        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var primary = e.KeyModifiers.HasFlag(GetCommandModifier());
        EnsureLayout();

        switch (e.Key)
        {
            case Key.Left:
                if (HasSelection && !shift) _caret = SelMin;
                else MoveCaret(_caret - 1, shift);
                e.Handled = true;
                break;
            case Key.Right:
                if (HasSelection && !shift) _caret = SelMax;
                else MoveCaret(_caret + 1, shift);
                e.Handled = true;
                break;
            case Key.Up:
                MoveVertical(-1, shift);
                e.Handled = true;
                break;
            case Key.Down:
                MoveVertical(1, shift);
                e.Handled = true;
                break;
            case Key.Home:
                MoveCaret(primary ? 0 : LineStartOf(_caret), shift);
                e.Handled = true;
                break;
            case Key.End:
                MoveCaret(primary ? _text.Length : LineEndOf(_caret), shift);
                e.Handled = true;
                break;
            case Key.Enter:
                InsertText("\n");
                e.Handled = true;
                break;
            case Key.Back:
                if (HasSelection) DeleteSelection();
                else if (_caret > 0)
                {
                    var step = char.IsLowSurrogate(_text[_caret - 1]) && _caret > 1 ? 2 : 1;
                    _text = _text.Remove(_caret - step, step);
                    _caret -= step;
                }
                _anchor = _caret;
                Changed();
                e.Handled = true;
                break;
            case Key.Delete:
                if (HasSelection) DeleteSelection();
                else if (_caret < _text.Length)
                {
                    var step = char.IsHighSurrogate(_text[_caret]) && _caret + 1 < _text.Length ? 2 : 1;
                    _text = _text.Remove(_caret, step);
                }
                _anchor = _caret;
                Changed();
                e.Handled = true;
                break;
            case Key.A when primary:
                _anchor = 0;
                _caret = _text.Length;
                Changed();
                e.Handled = true;
                break;
            case Key.C when primary:
                _ = CopyAsync();
                e.Handled = true;
                break;
            case Key.X when primary:
                if (HasSelection)
                {
                    var cutText = SelectedText;
                    DeleteSelection();
                    _anchor = _caret;
                    Changed();
                    _ = SetClipboardTextAsync(cutText);
                }
                e.Handled = true;
                break;
            case Key.V when primary:
                _ = PasteAsync();
                e.Handled = true;
                break;
        }

        base.OnKeyDown(e);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        Focus();
        EnsureLayout();
        var point = e.GetCurrentPoint(this);
        var index = HitTestIndex(point.Position.X, point.Position.Y);

        if (point.Properties.IsLeftButtonPressed && e.ClickCount == 2)
        {
            SelectWordAt(index);
        }
        else
        {
            _caret = index;
            _anchor = index;
            _desiredCol = ColumnOf(index);
        }

        e.Pointer.Capture(this);
        Changed();
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (e.Pointer.Captured == this)
        {
            EnsureLayout();
            var p = e.GetPosition(this);
            _caret = HitTestIndex(p.X, p.Y);
            _desiredCol = ColumnOf(_caret);
            Changed();
            e.Handled = true;
        }
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        if (e.Pointer.Captured == this)
        {
            e.Pointer.Capture(null);
            e.Handled = true;
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        EnsureLayout();
        _scrollY = ClampScroll(_scrollY - (float)e.Delta.Y * _lineHeight * 3);
        InvalidateVisual();
        e.Handled = true;
    }

    // ---- layout ----

    private sealed record VisualLine(int Start, int Length, string Text, float Y);

    private void EnsureLayout()
    {
        var widthChanged = double.IsNaN(_lastLayoutWidth) || Math.Abs(_lastLayoutWidth - Bounds.Width) >= 0.5;
        if (!_layoutDirty && !widthChanged && _lines.Count > 0)
        {
            if (double.IsNaN(_lastLayoutHeight) || Math.Abs(_lastLayoutHeight - Bounds.Height) >= 0.5)
            {
                _lastLayoutHeight = Bounds.Height;
                _scrollY = ClampScroll(_scrollY);
            }
            return;
        }
        _layoutDirty = false;
        _lastLayoutWidth = Bounds.Width;
        _lastLayoutHeight = Bounds.Height;
        _lines = new List<VisualLine>();

        var width = (float)Bounds.Width - 2 * Pad;
        if (width <= 0)
        {
            width = 1;
        }

        using var font = new SKFont(Typeface ?? SkiaTypefaceCache.DefaultTypeface, FontSize);
        var metrics = font.Metrics;
        _lineHeight = (metrics.Descent - metrics.Ascent) * 1.15f;

        var y = 0f;
        var pos = 0;
        while (pos <= _text.Length)
        {
            var newline = _text.IndexOf('\n', pos);
            var end = newline < 0 ? _text.Length : newline;

            if (end == pos)
            {
                _lines.Add(new VisualLine(pos, 0, string.Empty, y));
                y += _lineHeight;
            }
            else
            {
                var segStart = pos;
                while (segStart < end)
                {
                    var fit = FitCount(font, _text, segStart, end, width);
                    var breakAt = segStart + fit;
                    if (breakAt < end && !char.IsWhiteSpace(_text[breakAt]))
                    {
                        var lastSpace = _text.LastIndexOf(' ', breakAt - 1, breakAt - segStart);
                        if (lastSpace > segStart)
                        {
                            breakAt = lastSpace + 1;
                        }
                    }
                    _lines.Add(new VisualLine(segStart, breakAt - segStart, _text[segStart..breakAt], y));
                    y += _lineHeight;
                    segStart = breakAt;
                }
            }

            if (newline < 0)
            {
                break;
            }
            pos = newline + 1;
        }

        _scrollY = ClampScroll(_scrollY);
    }

    private static int FitCount(SKFont font, string text, int start, int end, float width)
    {
        int lo = 1, hi = end - start;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (font.MeasureText(text.AsSpan(start, mid)) <= width)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return lo;
    }

    private float ClampScroll(float value)
    {
        var content = _lines.Count * _lineHeight;
        var max = Math.Max(0f, content - (float)Bounds.Height);
        return Math.Clamp(value, 0f, max);
    }

    private int LineIndexOf(int index)
    {
        for (var i = 0; i < _lines.Count; i++)
        {
            if (index <= _lines[i].Start + _lines[i].Length)
            {
                return i;
            }
        }
        return Math.Max(0, _lines.Count - 1);
    }

    private int LineStartOf(int index) => _lines[LineIndexOf(index)].Start;

    private int LineEndOf(int index)
    {
        var line = _lines[LineIndexOf(index)];
        return line.Start + line.Length;
    }

    private int ColumnOf(int index)
    {
        var line = _lines[LineIndexOf(index)];
        return index - line.Start;
    }

    private void MoveVertical(int direction, bool extend)
    {
        var lineIdx = LineIndexOf(_caret);
        var target = lineIdx + direction;
        if (target < 0 || target >= _lines.Count)
        {
            return;
        }
        var col = Math.Min(_desiredCol, _lines[target].Length);
        _caret = _lines[target].Start + col;
        if (!extend)
        {
            _anchor = _caret;
        }
        Changed();
    }

    private void MoveCaret(int target, bool extend)
    {
        _caret = Math.Clamp(target, 0, _text.Length);
        _desiredCol = ColumnOf(_caret);
        if (!extend)
        {
            _anchor = _caret;
        }
        Changed();
    }

    private int HitTestIndex(double x, double y)
    {
        if (_lines.Count == 0)
        {
            return 0;
        }
        var ty = y + _scrollY;
        var lineIdx = Math.Clamp((int)(ty / _lineHeight), 0, _lines.Count - 1);
        var line = _lines[lineIdx];
        using var font = new SKFont(Typeface ?? SkiaTypefaceCache.DefaultTypeface, FontSize);
        var tx = (float)x - Pad;
        int lo = 0, hi = line.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (font.MeasureText(line.Text.AsSpan(0, mid)) <= tx)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }
        return line.Start + lo;
    }

    private void SelectWordAt(int index)
    {
        if (_text.Length == 0)
        {
            return;
        }
        var start = Math.Min(index, _text.Length - 1);
        var end = start;
        bool IsWord(char c) => char.IsLetterOrDigit(c) || c == '_';
        if (IsWord(_text[start]))
        {
            while (start > 0 && IsWord(_text[start - 1])) start--;
            while (end < _text.Length && IsWord(_text[end])) end++;
        }
        else
        {
            end = Math.Min(start + 1, _text.Length);
        }
        _anchor = start;
        _caret = end;
    }

    private void InsertText(string text)
    {
        DeleteSelection();
        _text = _text.Insert(_caret, text);
        _caret += text.Length;
        _anchor = _caret;
        _desiredCol = 0;
        Changed();
    }

    private void DeleteSelection()
    {
        if (HasSelection)
        {
            _text = _text.Remove(SelMin, SelMax - SelMin);
            _caret = SelMin;
        }
    }

    private void Changed()
    {
        _layoutDirty = true;
        _caretVisible = true;
        _blink.Stop();
        if (IsFocused)
        {
            _blink.Start();
        }
        EnsureLayout();
        EnsureCaretVisible();
        _imeClient.NotifyCursor();
        InvalidateVisual();
    }

    private void EnsureCaretVisible()
    {
        if (_lines.Count == 0)
        {
            return;
        }
        var y = _lines[LineIndexOf(_caret)].Y;
        if (y < _scrollY)
        {
            _scrollY = y;
        }
        else if (y + _lineHeight > _scrollY + (float)Bounds.Height)
        {
            _scrollY = y + _lineHeight - (float)Bounds.Height;
        }
        _scrollY = ClampScroll(_scrollY);
    }

    internal Rect GetCaretRect()
    {
        EnsureLayout();
        if (_lines.Count == 0)
        {
            return new Rect(Pad, 0, 1, _lineHeight);
        }
        var line = _lines[LineIndexOf(_caret)];
        using var font = new SKFont(Typeface ?? SkiaTypefaceCache.DefaultTypeface, FontSize);
        var x = Pad + font.MeasureText(line.Text.AsSpan(0, _caret - line.Start));
        return new Rect(x, line.Y - _scrollY, 1, _lineHeight);
    }

    internal void SetPreedit(string text)
    {
        _preedit = text;
        InvalidateVisual();
    }

    private async Task CopyAsync()
    {
        if (HasSelection)
        {
            await SetClipboardTextAsync(SelectedText);
        }
    }

    private async Task SetClipboardTextAsync(string text)
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            await clipboard.SetTextAsync(text);
        }
    }

    private async Task PasteAsync()
    {
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
        {
            var text = await clipboard.TryGetTextAsync();
            if (!string.IsNullOrEmpty(text))
            {
                InsertText(text);
            }
        }
    }

    private sealed class PreviewImeClient : TextInputMethodClient
    {
        private readonly SkiaPreviewBox _owner;

        public PreviewImeClient(SkiaPreviewBox owner) => _owner = owner;

        public override Visual TextViewVisual => _owner;

        public override Rect CursorRectangle => _owner.GetCaretRect();

        public override bool SupportsPreedit => true;

        public override bool SupportsSurroundingText => true;

        public override string SurroundingText => _owner.Text;

        public override TextSelection Selection
        {
            get => new(_owner.SelMin, _owner.SelMax);
            set { }
        }

        public override void SetPreeditText(string? text, int? cursor) => _owner.SetPreedit(text ?? string.Empty);

        internal void NotifyCursor() => RaiseCursorRectangleChanged();
    }

    private sealed class PreviewDrawOperation : ICustomDrawOperation
    {
        private readonly Rect _bounds;
        private readonly SkiaTypefaceLease? _typefaceLease;
        private readonly float _fontSize;
        private readonly List<VisualLine> _lines;
        private readonly float _lineHeight;
        private readonly float _scrollY;
        private readonly int _caret;
        private readonly int _selMin;
        private readonly int _selMax;
        private readonly string _preedit;
        private readonly bool _focused;
        private readonly bool _caretVisible;
        private readonly SKColor _textColor;
        private readonly SKColor _selectionColor;

        public PreviewDrawOperation(
            Rect bounds, SkiaTypefaceLease? typefaceLease, float fontSize, List<VisualLine> lines,
            float lineHeight, float scrollY, int caret, int selMin, int selMax,
            string preedit, bool focused, bool caretVisible,
            SKColor textColor, SKColor selectionColor)
        {
            _bounds = bounds;
            _typefaceLease = typefaceLease;
            _fontSize = fontSize;
            _lines = lines;
            _lineHeight = lineHeight;
            _scrollY = scrollY;
            _caret = caret;
            _selMin = selMin;
            _selMax = selMax;
            _preedit = preedit;
            _focused = focused;
            _caretVisible = caretVisible;
            _textColor = textColor;
            _selectionColor = selectionColor;
        }

        public Rect Bounds => _bounds;

        public bool HitTest(Point p) => _bounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            var typeface = _typefaceLease?.Typeface;
            if (leaseFeature is null || typeface is null)
            {
                return;
            }

            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;
            canvas.Save();
            canvas.ClipRect(new SKRect(0, 0, (float)_bounds.Width, (float)_bounds.Height));
            canvas.Translate(0, -_scrollY);

            using var font = new SKFont(typeface, _fontSize);
            var metrics = font.Metrics;
            using var textPaint = new SKPaint { Color = _textColor, IsAntialias = true };
            using var selPaint = new SKPaint { Color = _selectionColor };

            foreach (var line in _lines)
            {
                var baseline = line.Y - metrics.Ascent;

                if (_selMin != _selMax)
                {
                    var lineEnd = line.Start + line.Length;
                    var from = Math.Max(_selMin, line.Start);
                    var to = Math.Min(_selMax, lineEnd);
                    if (from < to)
                    {
                        var x1 = Pad + font.MeasureText(line.Text.AsSpan(0, from - line.Start));
                        var x2 = Pad + font.MeasureText(line.Text.AsSpan(0, to - line.Start));
                        if (_selMax > lineEnd)
                        {
                            x2 += font.MeasureText(" ");
                        }
                        canvas.DrawRect(x1, line.Y, x2 - x1, _lineHeight, selPaint);
                    }
                    else if (from == to && from == lineEnd && _selMax > lineEnd)
                    {
                        var x1 = Pad + font.MeasureText(line.Text);
                        canvas.DrawRect(x1, line.Y, font.MeasureText(" "), _lineHeight, selPaint);
                    }
                }

                canvas.DrawText(line.Text, Pad, baseline, font, textPaint);
            }

            // Caret (and IME preedit run) at the caret position.
            var caretLine = _lines.Count == 0 ? null : _lines[Math.Max(0, LineIndexOfStatic(_lines, _caret))];
            if (caretLine is not null)
            {
                var col = Math.Clamp(_caret - caretLine.Start, 0, caretLine.Length);
                var x = Pad + font.MeasureText(caretLine.Text.AsSpan(0, col));
                var baseline = caretLine.Y - metrics.Ascent;

                if (_preedit.Length > 0)
                {
                    canvas.DrawText(_preedit, x, baseline, font, textPaint);
                    var preeditWidth = font.MeasureText(_preedit);
                    using var underline = new SKPaint { Color = _textColor, StrokeWidth = 1f, IsStroke = true };
                    canvas.DrawLine(x, baseline + 3f, x + preeditWidth, baseline + 3f, underline);
                    x += preeditWidth;
                }

                if (_focused && _caretVisible)
                {
                    using var caretPaint = new SKPaint { Color = _textColor, StrokeWidth = 1.5f, IsStroke = true };
                    canvas.DrawLine(x, caretLine.Y + 2f, x, caretLine.Y + _lineHeight - 2f, caretPaint);
                }
            }

            canvas.Restore();
        }

        private static int LineIndexOfStatic(List<VisualLine> lines, int index)
        {
            for (var i = 0; i < lines.Count; i++)
            {
                if (index <= lines[i].Start + lines[i].Length)
                {
                    return i;
                }
            }
            return lines.Count - 1;
        }

        public void Dispose()
        {
            _typefaceLease?.Dispose();
        }

        public bool Equals(ICustomDrawOperation? other) =>
            other is PreviewDrawOperation op &&
            op._bounds == _bounds &&
            ReferenceEquals(op._typefaceLease?.Typeface, _typefaceLease?.Typeface) &&
            op._fontSize == _fontSize &&
            op._scrollY == _scrollY &&
            op._caret == _caret &&
            op._selMin == _selMin &&
            op._selMax == _selMax &&
            op._preedit == _preedit &&
            op._focused == _focused &&
            op._caretVisible == _caretVisible &&
            op._textColor == _textColor &&
            op._selectionColor == _selectionColor &&
            op._lineHeight == _lineHeight &&
            op._lines.Count == _lines.Count &&
            LinesEqual(op._lines, _lines);

        private static bool LinesEqual(List<VisualLine> a, List<VisualLine> b)
        {
            for (var i = 0; i < a.Count; i++)
            {
                if (a[i].Start != b[i].Start ||
                    a[i].Length != b[i].Length ||
                    a[i].Y != b[i].Y ||
                    !string.Equals(a[i].Text, b[i].Text, StringComparison.Ordinal))
                {
                    return false;
                }
            }
            return true;
        }

        public override bool Equals(object? obj) => Equals(obj as ICustomDrawOperation);

        public override int GetHashCode()
        {
            var hc = new HashCode();
            hc.Add(_bounds);
            hc.Add(_caret);
            hc.Add(_selMin);
            hc.Add(_selMax);
            hc.Add(_scrollY);
            hc.Add(_preedit);
            hc.Add(_focused);
            hc.Add(_textColor);
            hc.Add(_selectionColor);
            hc.Add(_lines.Count);
            return hc.ToHashCode();
        }
    }
}