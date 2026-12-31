using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using Avalonia.VisualTree;
using FontGallery.Models;
using SkiaSharp;

namespace FontGallery.Controls;

/// <summary>
/// One font list row drawn with Skia using the entry's exact (file, faceIndex) typeface:
/// right-aligned VF pill badge, symbol-font fallback (UI-font name + glyph sample),
/// end ellipsis, and selection-aware foreground. Selection background comes from the
/// ListBoxItem theme; this control only paints text/badge.
/// </summary>
public sealed class FontListItemControl : Control
{
    public static readonly StyledProperty<FontEntry?> EntryProperty =
        AvaloniaProperty.Register<FontListItemControl, FontEntry?>(nameof(Entry));

    static FontListItemControl()
    {
        EntryProperty.Changed.AddClassHandler<FontListItemControl>((control, _) => control.InvalidateVisual());
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        // Container recycling between rows (selection always lands on row 0) reuses the
        // same ListBoxItem/control; re-render when the ancestor item's selection changes.
        if (this.FindAncestorOfType<ListBoxItem>() is { } item)
        {
            item.PropertyChanged += OnAncestorItemPropertyChanged;
        }
        InvalidateVisual();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (this.FindAncestorOfType<ListBoxItem>() is { } item)
        {
            item.PropertyChanged -= OnAncestorItemPropertyChanged;
        }
        base.OnDetachedFromVisualTree(e);
    }

    private void OnAncestorItemPropertyChanged(object? sender, AvaloniaPropertyChangedEventArgs e)
    {
        if (e.Property == ListBoxItem.IsSelectedProperty)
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

        var selected = this.FindAncestorOfType<ListBoxItem>()?.IsSelected ?? false;
        var cache = this.FindAncestorOfType<Views.MainWindow>()?.ListCache;
        var typeface = cache?.GetOrCreate(entry.FilePath, entry.FaceIndex);

        context.Custom(new ItemDrawOperation(
            new Rect(0, 0, Bounds.Width, Bounds.Height), entry, selected, typeface));
    }

    private sealed class ItemDrawOperation : ICustomDrawOperation
    {
        private const float TextSize = 16f;
        private const float SymbolNameSize = 14.7f;
        private const float BadgeTextSize = 10f;

        private static readonly SKColor BadgeFill = new(0xE8, 0xF0, 0xFE);
        private static readonly SKColor BadgeBorder = new(0xC5, 0xD9, 0xF8);
        private static readonly SKColor BadgeText = new(0x1A, 0x56, 0xDB);
        private static readonly SKColor SelectedBadgeFill = new(0xFF, 0xFF, 0xFF, 45);
        private static readonly SKColor SelectedBadgeBorder = new(0xFF, 0xFF, 0xFF, 140);
        private static readonly SKColor NormalForeground = new(0x1F, 0x1F, 0x1F);

        private readonly Rect _bounds;
        private readonly FontEntry _entry;
        private readonly bool _selected;
        private readonly SKTypeface? _typeface;

        public ItemDrawOperation(Rect bounds, FontEntry entry, bool selected, SKTypeface? typeface)
        {
            _bounds = bounds;
            _entry = entry;
            _selected = selected;
            _typeface = typeface;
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

            using var textPaint = new SKPaint
            {
                Color = _selected ? SKColors.White : NormalForeground,
                IsAntialias = true,
            };

            if (_entry.IsVariable)
            {
                var badgeWidth = 26f;
                var badgeHeight = 18f;
                var badgeX = availableRight - badgeWidth;
                var badgeY = (height - badgeHeight) / 2f;
                var rect = new SKRect(badgeX, badgeY, badgeX + badgeWidth, badgeY + badgeHeight);

                using var fill = new SKPaint { Color = _selected ? SelectedBadgeFill : BadgeFill, IsAntialias = true };
                using var border = new SKPaint
                {
                    Color = _selected ? SelectedBadgeBorder : BadgeBorder,
                    IsStroke = true,
                    StrokeWidth = 1f,
                    IsAntialias = true,
                };
                canvas.DrawRoundRect(rect, 4f, 4f, fill);
                canvas.DrawRoundRect(rect, 4f, 4f, border);

                using var badgeFont = new SKFont(SKTypeface.Default, BadgeTextSize) { Embolden = true };
                using var badgePaint = new SKPaint { Color = _selected ? SKColors.White : BadgeText, IsAntialias = true };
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
                using var nameFont = new SKFont(SKTypeface.Default, SymbolNameSize);
                var name = Ellipsize(nameFont, _entry.DisplayName, textWidth);
                var nameWidth = nameFont.MeasureText(name);
                canvas.DrawText(name, left, height / 2f + SymbolNameSize * 0.35f, nameFont, textPaint);

                var sampleLeft = left + nameWidth + 8f;
                if (availableRight - sampleLeft >= 36f && _typeface is not null)
                {
                    using var sampleFont = new SKFont(_typeface, TextSize);
                    canvas.DrawText("Abc", sampleLeft, baseline, sampleFont, textPaint);
                }
            }
            else
            {
                using var font = new SKFont(_typeface ?? SKTypeface.Default, TextSize);
                var text = Ellipsize(font, _entry.DisplayName, textWidth);
                canvas.DrawText(text, left, baseline, font, textPaint);
            }

            canvas.Restore();
        }

        private static string Ellipsize(SKFont font, string text, float maxWidth)
        {
            if (font.MeasureText(text) <= maxWidth)
            {
                return text;
            }
            var length = text.Length;
            while (length > 0 && font.MeasureText(text.AsSpan(0, length)) + font.MeasureText("…") > maxWidth)
            {
                length--;
            }
            return string.Concat(text.AsSpan(0, length), "…");
        }

        public void Dispose()
        {
        }

        public bool Equals(ICustomDrawOperation? other) =>
            other is ItemDrawOperation op &&
            op._bounds == _bounds &&
            ReferenceEquals(op._entry, _entry) &&
            op._selected == _selected &&
            ReferenceEquals(op._typeface, _typeface);

        public override bool Equals(object? obj) => Equals(obj as ICustomDrawOperation);

        public override int GetHashCode() => HashCode.Combine(_bounds, _entry, _selected, _typeface);
    }
}