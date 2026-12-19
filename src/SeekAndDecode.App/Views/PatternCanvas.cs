using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Input;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Pixelmap;
using FramePixelSize = SeekAndDecode.Core.Frames.PixelSize;

namespace SeekAndDecode.App.Views;

/// <summary>A click on the pattern, in canvas pixels.</summary>
public sealed class PatternClickEventArgs(double x, double y) : EventArgs
{
    public double X { get; } = x;

    public double Y { get; } = y;
}

/// <summary>
/// The live preview of a pattern (spec/55): Fit, or a scale with the wheel around the pointer, dragged to pan (the Frame viewer's zoom).
/// Only the visible part is rendered, at the screen's own pixels, off the UI thread; the last picture is stretched meanwhile so zoom and pan
/// answer at once. A click without a drag reports the canvas pixel (to turn a tile off or on).
/// </summary>
public sealed class PatternCanvas : Control
{
    public static readonly StyledProperty<PatternScene?> SceneProperty = AvaloniaProperty.Register<PatternCanvas, PatternScene?>(nameof(Scene));

    public static readonly StyledProperty<FrameZoom> ZoomProperty =
        AvaloniaProperty.Register<PatternCanvas, FrameZoom>(nameof(Zoom), FrameZoom.Fit, defaultBindingMode: BindingMode.TwoWay);

    public static readonly DirectProperty<PatternCanvas, string> ZoomTextProperty =
        AvaloniaProperty.RegisterDirect<PatternCanvas, string>(nameof(ZoomText), c => c.ZoomText);

    /// <summary>Larger renders are capped (a 4K monitor at 200% is 7680 px wide).</summary>
    private const int MaxRenderSide = 8192;

    private const double ClickSlop = 4;

    private WriteableBitmap? _bitmap;
    private Rect _bitmapCanvasRect;
    private PatternScene? _bitmapScene;
    private bool _renderRunning;
    private bool _renderPending;
    private Point? _pressedAt;
    private Point? _dragFrom;
    private string _zoomText = "";

    static PatternCanvas()
    {
        AffectsRender<PatternCanvas>(SceneProperty, ZoomProperty);
        FocusableProperty.OverrideDefaultValue<PatternCanvas>(false);
    }

    public PatternCanvas()
    {
        ClipToBounds = true;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    /// <summary>Tests render on the UI thread so a captured frame is complete without waiting.</summary>
    public static bool RenderInline { get; set; }

    public event EventHandler<PatternClickEventArgs>? CanvasClicked;

    public PatternScene? Scene
    {
        get => GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public FrameZoom Zoom
    {
        get => GetValue(ZoomProperty);
        set => SetValue(ZoomProperty, value);
    }

    /// <summary>"Fit (12%)" or "200%".</summary>
    public string ZoomText
    {
        get => _zoomText;
        private set => SetAndRaise(ZoomTextProperty, ref _zoomText, value);
    }

    /// <summary>Where the canvas sits in the control (DIPs) with the current zoom.</summary>
    public (double X, double Y, double Width, double Height) Placement()
    {
        var scene = Scene;
        return scene is null ? default : Zoom.Placement(new FramePixelSize(scene.Width, scene.Height), Bounds.Width, Bounds.Height);
    }

    /// <summary>The canvas pixel under a point of the control, or null outside the canvas.</summary>
    public Point? CanvasPointAt(Point point)
    {
        var scene = Scene;
        if (scene is null)
        {
            return null;
        }

        var (x, y, w, h) = Placement();
        if (w <= 0 || h <= 0)
        {
            return null;
        }

        var cx = (point.X - x) * scene.Width / w;
        var cy = (point.Y - y) * scene.Height / h;
        return cx < 0 || cy < 0 || cx >= scene.Width || cy >= scene.Height ? null : new Point(cx, cy);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        ArgumentNullException.ThrowIfNull(change);
        base.OnPropertyChanged(change);
        if (change.Property == SceneProperty || change.Property == ZoomProperty || change.Property == BoundsProperty)
        {
            UpdateZoomText();
            ScheduleRender();
        }
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        ScheduleRender();
    }

    public override void Render(DrawingContext context)
    {
        ArgumentNullException.ThrowIfNull(context);
        var scene = Scene;
        if (scene is null || _bitmap is null || _bitmapScene is null)
        {
            return;
        }

        var (x, y, w, h) = Placement();
        if (w <= 0 || h <= 0)
        {
            return;
        }

        // The last picture, placed where its part of the canvas is now (stretched until the new one arrives).
        var sx = w / scene.Width;
        var sy = h / scene.Height;
        var dest = new Rect(x + (_bitmapCanvasRect.X * sx), y + (_bitmapCanvasRect.Y * sy), _bitmapCanvasRect.Width * sx, _bitmapCanvasRect.Height * sy);
        if (_bitmapScene.Transparent)
        {
            // A transparent background shows a checkerboard, as image editors do.
            using (context.PushClip(new Rect(Bounds.Size).Intersect(new Rect(x, y, w, h))))
            {
                context.FillRectangle(Checker, new Rect(x, y, w, h));
            }
        }

        using (context.PushRenderOptions(new RenderOptions { BitmapInterpolationMode = BitmapInterpolationMode.None }))
        {
            context.DrawImage(_bitmap, new Rect(0, 0, _bitmap.PixelSize.Width, _bitmap.PixelSize.Height), dest);
        }

        // A thin outline shows where the canvas ends, as its black edges would otherwise melt into the dark background.
        context.DrawRectangle(null, CanvasOutline, new Rect(x - 0.5, y - 0.5, w + 1, h + 1));
    }

    private static readonly Pen CanvasOutline = new(new SolidColorBrush(Color.FromRgb(0x5A, 0x5E, 0x66)), 1);

    private static readonly DrawingBrush Checker = MakeChecker();

    private static DrawingBrush MakeChecker()
    {
        var light = new SolidColorBrush(Color.FromRgb(0x50, 0x50, 0x50));
        var dark = new SolidColorBrush(Color.FromRgb(0x30, 0x30, 0x30));
        var group = new DrawingGroup();
        group.Children.Add(new GeometryDrawing { Brush = dark, Geometry = new RectangleGeometry(new Rect(0, 0, 16, 16)) });
        group.Children.Add(new GeometryDrawing { Brush = light, Geometry = new RectangleGeometry(new Rect(0, 0, 8, 8)) });
        group.Children.Add(new GeometryDrawing { Brush = light, Geometry = new RectangleGeometry(new Rect(8, 8, 8, 8)) });
        return new DrawingBrush(group)
        {
            TileMode = TileMode.Tile,
            DestinationRect = new RelativeRect(0, 0, 16, 16, RelativeUnit.Absolute),
            Stretch = Stretch.None,
        };
    }

    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerWheelChanged(e);
        if (Scene is not { } scene || e.Delta.Y == 0)
        {
            return;
        }

        var point = e.GetPosition(this);
        Zoom = Zoom.ZoomAt(Math.Pow(1.25, e.Delta.Y), point.X, point.Y, new FramePixelSize(scene.Width, scene.Height), Bounds.Width, Bounds.Height);
        e.Handled = true;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerPressed(e);
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _pressedAt = e.GetPosition(this);
            _dragFrom = null;
            e.Pointer.Capture(this);
            e.Handled = true;
        }
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerMoved(e);
        if (_pressedAt is not { } pressed || Scene is not { } scene)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (_dragFrom is null)
        {
            if (Math.Abs(point.X - pressed.X) < ClickSlop && Math.Abs(point.Y - pressed.Y) < ClickSlop)
            {
                return;
            }

            _dragFrom = pressed;
        }

        var from = _dragFrom.Value;
        Zoom = Zoom.PanBy(point.X - from.X, point.Y - from.Y, new FramePixelSize(scene.Width, scene.Height), Bounds.Width, Bounds.Height);
        _dragFrom = point;
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        ArgumentNullException.ThrowIfNull(e);
        base.OnPointerReleased(e);
        var wasClick = _pressedAt is not null && _dragFrom is null;
        var at = e.GetPosition(this);
        _pressedAt = null;
        _dragFrom = null;
        e.Pointer.Capture(null);
        if (wasClick && CanvasPointAt(at) is { } canvas)
        {
            CanvasClicked?.Invoke(this, new PatternClickEventArgs(canvas.X, canvas.Y));
        }
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        _pressedAt = null;
        _dragFrom = null;
    }

    private void UpdateZoomText()
    {
        var scene = Scene;
        if (scene is null || Bounds.Width <= 0)
        {
            ZoomText = "";
            return;
        }

        var frame = new FramePixelSize(scene.Width, scene.Height);
        var percent = Math.Round(Zoom.EffectiveScale(frame, Bounds.Width, Bounds.Height) * 100).ToString("0", System.Globalization.CultureInfo.InvariantCulture) + "%";
        ZoomText = Zoom.IsFit ? $"Fit ({percent})" : percent;
    }

    /// <summary>
    /// Renders the visible part of the scene. At most one render runs in the background: a request made meanwhile (wheel, pan, resize) only marks
    /// that a new one is needed, and it starts with the latest view when the running one ends, so a fast drag never stacks renders and their buffers.
    /// </summary>
    private void ScheduleRender()
    {
        var scene = Scene;
        if (scene is null || Bounds.Width <= 0 || Bounds.Height <= 0)
        {
            _renderPending = false;
            _bitmap = null;
            _bitmapScene = null;
            InvalidateVisual();
            return;
        }

        var (x, y, w, h) = Placement();
        var left = Math.Max(0, x);
        var top = Math.Max(0, y);
        var right = Math.Min(Bounds.Width, x + w);
        var bottom = Math.Min(Bounds.Height, y + h);
        if (right <= left || bottom <= top)
        {
            return;
        }

        var scaling = TopLevel.GetTopLevel(this)?.RenderScaling ?? 1;
        var scale = w / scene.Width * scaling;
        var offsetX = (int)Math.Floor((left - x) * scaling);
        var offsetY = (int)Math.Floor((top - y) * scaling);
        var width = Math.Clamp((int)Math.Ceiling((right - left) * scaling) + 1, 1, MaxRenderSide);
        var height = Math.Clamp((int)Math.Ceiling((bottom - top) * scaling) + 1, 1, MaxRenderSide);
        var view = new PatternView(scale, offsetX, offsetY, width, height);
        var canvasRect = new Rect(offsetX / scale, offsetY / scale, width / scale, height / scale);

        if (RenderInline)
        {
            Apply(scene, canvasRect, view, new PatternRasterizer(scene, view).RenderAll());
            return;
        }

        if (_renderRunning)
        {
            _renderPending = true;
            return;
        }

        _renderRunning = true;
        _ = Task.Run(() =>
        {
            byte[]? pixels = null;
            try
            {
                pixels = new PatternRasterizer(scene, view).RenderAll();
            }
#pragma warning disable CA1031 // Never a crash, and the running flag must be cleared: a preview that cannot be drawn leaves the last picture
            catch (Exception)
#pragma warning restore CA1031
            {
                // The export reports its own problems.
            }

            Dispatcher.UIThread.Post(() =>
            {
                _renderRunning = false;
                if (pixels is not null)
                {
                    Apply(scene, canvasRect, view, pixels);
                }

                if (_renderPending)
                {
                    _renderPending = false;
                    ScheduleRender();
                }
            });
        });
    }

    /// <summary>Shows a finished render, unless the scene has changed since. The picture keeps the canvas area it was made for, so an older view is still in place.</summary>
    private void Apply(PatternScene scene, Rect canvasRect, PatternView view, byte[] pixels)
    {
        if (!ReferenceEquals(scene, Scene))
        {
            return;
        }

        var bitmap = new WriteableBitmap(new Avalonia.PixelSize(view.Width, view.Height), new Vector(96, 96), PixelFormat.Rgba8888,
            scene.Transparent ? AlphaFormat.Unpremul : AlphaFormat.Opaque);
        using (var buffer = bitmap.Lock())
        {
            var rowBytes = view.Width * 4;
            for (var row = 0; row < view.Height; row++)
            {
                System.Runtime.InteropServices.Marshal.Copy(pixels, row * rowBytes, buffer.Address + (row * buffer.RowBytes), rowBytes);
            }
        }

        _bitmap?.Dispose();
        _bitmap = bitmap;
        _bitmapScene = scene;
        _bitmapCanvasRect = canvasRect;
        InvalidateVisual();
    }
}
