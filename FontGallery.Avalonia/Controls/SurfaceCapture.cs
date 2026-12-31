using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using Avalonia.Rendering.SceneGraph;
using Avalonia.Skia;
using SkiaSharp;

namespace FontGallery.Controls;

/// <summary>
/// Transparent control that snapshots the real Avalonia render surface once, on its first
/// render. Used to capture what a tab actually draws on screen (off-tree RenderTargetBitmap
/// proved unreliable for TextBox text layout).
/// </summary>
public sealed class SurfaceCapture : Control
{
    private bool _captured;

    public string FileName { get; set; } = string.Empty;

    /// <summary>When false, renders nothing until armed (e.g. after async load completes).</summary>
    public bool IsArmed { get; set; } = true;

    public void Rearm()
    {
        _captured = false;
        InvalidateVisual();
    }

    public override void Render(DrawingContext context) =>
        context.Custom(new CaptureOperation(new Rect(0, 0, Bounds.Width, Bounds.Height), this, IsArmed));

    private sealed class CaptureOperation : ICustomDrawOperation
    {
        private readonly Rect _bounds;
        private readonly SurfaceCapture _owner;
        private readonly bool _armed;

        public CaptureOperation(Rect bounds, SurfaceCapture owner, bool armed)
        {
            _bounds = bounds;
            _owner = owner;
            _armed = armed;
        }

        public Rect Bounds => _bounds;

        public bool HitTest(Point p) => false;

        public void Render(ImmediateDrawingContext context)
        {
            if (_owner._captured || !_armed || string.IsNullOrEmpty(_owner.FileName))
            {
                return;
            }

            var leaseFeature = context.TryGetFeature<ISkiaSharpApiLeaseFeature>();
            if (leaseFeature is null)
            {
                return;
            }

            using var lease = leaseFeature.Lease();
            if (lease.SkSurface is not { } surface)
            {
                return;
            }

            _owner._captured = true;
            using var snapshot = surface.Snapshot();
            using var data = snapshot.Encode(SKEncodedImageFormat.Png, 100);
            using var stream = File.OpenWrite(Path.Combine(AppContext.BaseDirectory, _owner.FileName));
            data.SaveTo(stream);
        }

        public void Dispose()
        {
        }

        public bool Equals(ICustomDrawOperation? other) =>
            other is CaptureOperation op && op._bounds == _bounds && ReferenceEquals(op._owner, _owner);

        public override bool Equals(object? obj) => Equals(obj as ICustomDrawOperation);

        public override int GetHashCode() => HashCode.Combine(_bounds, _owner);
    }
}