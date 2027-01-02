using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.Styling;
using Avalonia.VisualTree;
using FontGallery.Models;
using FontGallery.Services;
using SkiaSharp;

namespace FontGallery.Controls;

/// <summary>
/// One font list row drawn with Skia using the entry's exact (file, faceIndex) typeface:
/// right-aligned VF pill badge, symbol-font fallback (UI-font name + glyph sample),
/// end ellipsis, and selection/theme-aware foreground. Selection background comes from the
/// ListBoxItem theme; this control only paints text/badge.
/// </summary>
public sealed class FontListItemControl : Control
{
    public static readonly StyledProperty<FontEntry?> EntryProperty =
        AvaloniaProperty.Register<FontListItemControl, FontEntry?>(nameof(Entry));

    private ListBoxItem? _ancestorItem;
    private SkiaTypefaceCache? _cache;

    static FontListItemControl()
    {
        EntryProperty.Changed.AddClassHandler<FontListItemControl>((control, _) => control.InvalidateVisual());
    }

    public FontListItemControl()
    {
        ActualThemeVariantChanged += (_, _) => InvalidateVisual();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Container recycling between rows (selection always lands on row 0) reuses the
        // same ListBoxItem/control; cache the ancestor so detach can reliably unsubscribe
        // and Render avoids repeated visual-tree walks.
        if (_ancestorItem is not null)
        {
            _ancestorItem.PropertyChanged -= OnAncestorItemPropertyChanged;
        }
        _ancestorItem = this.FindAncestorOfType<ListBoxItem>();
        if (_ancestorItem is not null)
        {
            _ancestorItem.PropertyChanged += OnAncestorItemPropertyChanged;
        }
        _cache = this.FindAncestorOfType<Views.MainWindow>()?.ListCache;
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (_ancestorItem is not null)
        {
            _ancestorItem.PropertyChanged -= OnAncestorItemPropertyChanged;
            _ancestorItem = null;
        }
        _cache = null;
        base.OnDetachedFromVisualTree(e);
    }

    private void OnAncestorItemPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ListBoxItem.IsSelectedProperty || e.Property == ListBoxItem.ForegroundProperty)
        {
            InvalidateVisual();
        }
    }

    public FontEntry? Entry
    {
        get => GetValue(EntryProperty);
        set => SetValue(EntryProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        var entry = Entry;
        if (entry is null)
        {
            return;
        }

        var selected = _ancestorItem?.IsSelected ?? false;
        var isDark = ActualThemeVariant == ThemeVariant.Dark;
        var textColor = ResolveTextColor(selected, isDark);
        var lease = _cache?.TryAcquire(entry.FilePath, entry.FaceIndex);

        context.Custom(new ItemDrawOperation(
            new Rect(0, 0, Bounds.Width, Bounds.Height), entry, selected, isDark, textColor, lease));
    }

    private SKColor ResolveTextColor(bool selected, bool isDark)
    {
        if (_ancestorItem?.Foreground is ISolidColorBrush brush)
        {
            var c = brush.Color;
            return new SKColor(c.R, c.G, c.B, c.A);
        }
        if (selected)
        {
            return SKColors.White;
        }
        return isDark ? new SKColor(0xF0, 0xF0, 0xF0) : new SKColor(0x1F, 0x1F, 0x1F);
    }

    internal static string Ellipsize(SKFont font, string text, float maxWidth)
    {
        if (string.IsNullOrEmpty(text) || font.MeasureText(text) <= maxWidth)
        {
            return text;
        }

        var ellipsisWidth = font.MeasureText("…");
        var budget = maxWidth - ellipsisWidth;
        if (budget <= 0f)
        {
            return "…";
        }

        int lo = 0, hi = text.Length;
        while (lo < hi)
        {
            var mid = (lo + hi + 1) / 2;
            if (font.MeasureText(text.AsSpan(0, mid)) <= budget)
            {
                lo = mid;
            }
            else
            {
                hi = mid - 1;
            }
        }

        if (lo > 0 && char.IsHighSurrogate(text[lo - 1]))
        {
            lo--;
        }

        return string.Concat(text.AsSpan(0, lo), "…");
    }

    private sealed class ItemDrawOperation : ICustomDrawOperation
    {
        private const float TextSize = 16f;
        private const float SymbolNameSize = 14.7f;
        private const float BadgeTextSize = 10f;

        private static readonly SKColor LightBadgeFill = new(0xE8, 0xF0, 0xFE);
        private static readonly SKColor LightBadgeBorder = new(0xC5, 0xD9, 0xF8);
        private static readonly SKColor LightBadgeText = new(0x1A, 0x56, 0xDB);
        private static readonly SKColor DarkBadgeFill = new(0x1E, 0x3A, 0x5F);
        private static readonly SKColor DarkBadgeBorder = new(0x2D, 0x53, 0x87);
        private static readonly SKColor DarkBadgeText = new(0x93, 0xC5, 0xFD);
        private static readonly SKColor SelectedLightTextBadgeFill = new(0xFF, 0xFF, 0xFF, 45);
        private static readonly SKColor SelectedLightTextBadgeBorder = new(0xFF, 0xFF, 0xFF, 140);

        private readonly Rect _bounds;
        private readonly FontEntry _entry;
        private readonly bool _selected;
        private readonly bool _isDark;
        private readonly SKColor _textColor;
        private readonly SkiaTypefaceLease? _typefaceLease;

        public ItemDrawOperation(
            Rect bounds, FontEntry entry, bool selected, bool isDark,
            SKColor textColor, SkiaTypefaceLease? typefaceLease)
        {
            _bounds = bounds;
            _entry = entry;
            _selected = selected;
            _isDark = isDark;
            _textColor = textColor;
            _typefaceLease = typefaceLease;
        }

        public Rect Bounds => _bounds;

        public bool HitTest(Point p) => _bounds.Contains(p);

        public void Render(ImmediateDrawingContext context)
        {
            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            using var lease = leaseFeature.Lease();
            var canvas = lease.SkCanvas;
            canvas.Save();

            var width = (float)_bounds.Width;
            var height = (float)_bounds.Height;
            var left = 10f;
            var availableRight = width - 8f;
            var typeface = _typefaceLease?.Typeface;

            using var textPaint = new SKPaint
            {
                Color = _textColor,
                IsAntialias = true,
            };

            if (_entry.IsVariable)
            {
                var badgeWidth = 26f;
                var badgeHeight = 18f;
                var badgeX = availableRight - badgeWidth;
                var badgeY = (height - badgeHeight) / 2f;
                var rect = new SKRect(badgeX, badgeY, badgeX + badgeWidth, badgeY + badgeHeight);

                var useLightOnDarkBadge = _selected && IsLightColor(_textColor);
                var badgeFillColor = useLightOnDarkBadge
                    ? SelectedLightTextBadgeFill
                    : (_isDark ? DarkBadgeFill : LightBadgeFill);
                var badgeBorderColor = useLightOnDarkBadge
                    ? SelectedLightTextBadgeBorder
                    : (_isDark ? DarkBadgeBorder : LightBadgeBorder);
                var badgeTextColor = useLightOnDarkBadge
                    ? SKColors.White
                    : (_isDark ? DarkBadgeText : LightBadgeText);

                using var fill = new SKPaint { Color = badgeFillColor, IsAntialias = true };
                using var border = new SKPaint
                {
                    Color = badgeBorderColor,
                    IsStroke = true,
                    StrokeWidth = 1f,
                    IsAntialias = true,
                };
                canvas.DrawRoundRect(rect, 4f, 4f, fill);
                canvas.DrawRoundRect(rect, 4f, 4f, border);

                using var badgeFont = new SKFont(SkiaTypefaceCache.DefaultTypeface, BadgeTextSize) { Embolden = true };
                using var badgePaint = new SKPaint { Color = badgeTextColor, IsAntialias = true };
                var badgeTextWidth = badgeFont.MeasureText("VF");
                canvas.DrawText("VF", badgeX + (badgeWidth - badgeTextWidth) / 2f, badgeY + badgeHeight / 2f + BadgeTextSize * 0.35f, badgeFont, badgePaint);

                availableRight = badgeX - 8f;
            }

            var textWidth = Math.Max(0f, availableRight - left);
            if (textWidth <= 0f)
            {
                canvas.Restore();
                return;
            }

            var baseline = height / 2f + TextSize * 0.35f;
            if (_entry.IsSymbolFont)
            {
                using var nameFont = new SKFont(SkiaTypefaceCache.DefaultTypeface, SymbolNameSize);
                var name = Ellipsize(nameFont, _entry.DisplayName, textWidth);
                var nameWidth = nameFont.MeasureText(name);
                canvas.DrawText(name, left, height / 2f + SymbolNameSize * 0.35f, nameFont, textPaint);

                var sampleLeft = left + nameWidth + 8f;
                if (availableRight - sampleLeft >= 36f && typeface is not null)
                {
                    using var sampleFont = new SKFont(typeface, TextSize);
                    canvas.DrawText("Abc", sampleLeft, baseline, sampleFont, textPaint);
                }
            }
            else
            {
                using var font = new SKFont(typeface ?? SkiaTypefaceCache.DefaultTypeface, TextSize);
                var text = Ellipsize(font, _entry.DisplayName, textWidth);
                canvas.DrawText(text, left, baseline, font, textPaint);
            }

            canvas.Restore();
        }

        private static bool IsLightColor(SKColor color) =>
            (0.299 * color.Red + 0.587 * color.Green + 0.114 * color.Blue) >= 160.0;

        public void Dispose()
        {
            _typefaceLease?.Dispose();
        }

        public bool Equals(ICustomDrawOperation? other) =>
            other is ItemDrawOperation op &&
            op._bounds == _bounds &&
            ReferenceEquals(op._entry, _entry) &&
            op._selected == _selected &&
            op._isDark == _isDark &&
            op._textColor == _textColor &&
            ReferenceEquals(op._typefaceLease?.Typeface, _typefaceLease?.Typeface);

        public override bool Equals(object? obj) => Equals(obj as ICustomDrawOperation);

        public override int GetHashCode() =>
            HashCode.Combine(_bounds, _entry, _selected, _isDark, _textColor, _typefaceLease?.Typeface);
    }
}