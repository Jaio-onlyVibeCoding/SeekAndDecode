using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using SeekAndDecode.Core.Frames;
using FramePixelSize = SeekAndDecode.Core.Frames.PixelSize;

namespace SeekAndDecode.App.Views;

/// <summary>
/// Draws one frame of the Frame viewer with the shared zoom (decision M4b-1): Fit, or a scale with the wheel around the pointer, dragged to pan.
/// A preview smaller than the frame is stretched to the frame's place. Zoomed in, pixels are drawn as squares so that they can be inspected.
/// </summary>
public sealed class FrameCanvas : Control
{
    public static readonly StyledProperty<Bitmap?> SourceProperty = AvaloniaProperty.Register<FrameCanvas, Bitmap?>(nameof(Source));

    public static readonly StyledProperty<FrameZoom> ZoomProperty =
        AvaloniaProperty.Register<FrameCanvas, FrameZoom>(nameof(Zoom), FrameZoom.Fit, defaultBindingMode: BindingMode.TwoWay);

    /// <summary>The size of the frame on screen at 100% (its displayed size), whatever the size of the bitmap.</summary>
    public static readonly StyledProperty<FramePixelSize> FrameSizeProperty =
        AvaloniaProperty.Register<FrameCanvas, FramePixelSize>(nameof(FrameSize), new FramePixelSize(16, 9));

    private Point? _dragFrom;

    static FrameCanvas()
    {
        AffectsRender<FrameCanvas>(SourceProperty, ZoomProperty, FrameSizeProperty);
        FocusableProperty.OverrideDefaultValue<FrameCanvas>(false);
    }

    public FrameCanvas()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    public Bitmap? Source
    {
        get => GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public FrameZoom Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    public FramePixelSize FrameSize
    {
        get => GetValue(FrameSizeProperty);
        set => SetValue(FrameSizeProperty, value);
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        if (Source is not { } bitmap || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            return;
        }

        var (x, y, width, height) = Zoom.Placement(FrameSize, Bounds.Width, Bounds.Height);
        var scale = width / Math.Max(1, FrameSize.Width);
        var mode = scale >= 2 ? BitmapInterpolationMode.None : BitmapInterpolationMode.HighQuality;
        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = mode }))
        {
            context.DrawImage(bitmap, new Rect(0, 0, bitmap.PixelSize.Width, bitmap.PixelSize.Height), new Rect(x, y, width, height));
        }
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerWheelChanged(e);
        if (Source is null || e.Delta.Y == 0)
        {
            return;
        }

        var point = e.GetPosition(this);
        Zoom = Zoom.ZoomAt(Math.Pow(1.25, e.Delta.Y), point.X, point.Y, FrameSize, Bounds.Width, Bounds.Height);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _dragFrom = e.GetPosition(this);
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        if (_dragFrom is not { } from)
        {
            return;
        }

        var point = e.GetPosition(this);
        Zoom = Zoom.PanBy(point.X - from.X, point.Y - from.Y, FrameSize, Bounds.Width, Bounds.Height);
        _dragFrom = point;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerReleased(e);
        _dragFrom = null;
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _dragFrom = null;
    }
}
