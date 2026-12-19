using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;

namespace SeekAndDecode.App.Views;

/// <summary>
/// A thin timeline of the Frame viewer (decision M4b-10). Every bar of the window uses the same scale (<see cref="Scale"/>, the longer file):
/// the same second is at the same place on all of them. A bar is as long as its own file (<see cref="Length"/>), so a shorter file ends
/// earlier; its cursor stays at the time of the frame shown, the last one once the other file goes on. Press and drag: a quick look;
/// release: the exact frame. Disabled: drawn grey, and without a cursor when <see cref="ShowCursor"/> is off.
/// </summary>
public class TimelineBar : Control
{
    /// <summary>Room at both ends so that the cursor is whole at 0 and at the end.</summary>
    public const double Pad = 7;

    private const double TrackThickness = 4;
    private const double CursorRadius = 6;

    public static readonly StyledProperty<double> ScaleProperty = AvaloniaProperty.Register<TimelineBar, double>(nameof(Scale), 1);

    public static readonly StyledProperty<double> LengthProperty = AvaloniaProperty.Register<TimelineBar, double>(nameof(Length), 1);

    public static readonly StyledProperty<double> ValueProperty = AvaloniaProperty.Register<TimelineBar, double>(nameof(Value));

    public static readonly StyledProperty<bool> ShowCursorProperty = AvaloniaProperty.Register<TimelineBar, bool>(nameof(ShowCursor), true);

    private double? _dragged;

    static TimelineBar()
    {
        AffectsRender<TimelineBar>(ScaleProperty, LengthProperty, ValueProperty, ShowCursorProperty, IsEnabledProperty);
        FocusableProperty.OverrideDefaultValue<TimelineBar>(false);
    }

    public TimelineBar()
    {
        Height = 16;
        Cursor = new Cursor(StandardCursorType.Hand);
    }

    /// <summary>Seconds across the whole width: the same for every bar of the window.</summary>
    public double Scale
    {
        get => GetValue(ScaleProperty);
        set => SetValue(ScaleProperty, value);
    }

    /// <summary>Seconds of this bar's file; at most <see cref="Scale"/>.</summary>
    public double Length
    {
        get => GetValue(LengthProperty);
        set => SetValue(LengthProperty, value);
    }

    /// <summary>Seconds of the frame shown, from the first frame.</summary>
    public double Value
    {
        get => GetValue(ValueProperty);
        set => SetValue(ValueProperty, value);
    }

    public bool ShowCursor
    {
        get => GetValue(ShowCursorProperty);
        set => SetValue(ShowCursorProperty, value);
    }

    /// <summary>Pressed: seconds under the pointer.</summary>
    public event EventHandler<double>? DragStarted;

    /// <summary>Moved while pressed.</summary>
    public event EventHandler<double>? Dragged;

    /// <summary>Released (or the capture was lost): the exact frame goes there.</summary>
    public event EventHandler<double>? DragEnded;

    /// <summary>Where a time is drawn on a bar of this width: the same for every bar with the same scale.</summary>
    public static double XFor(double seconds, double scale, double width)
    {
        var usable = Math.Max(0, width - (2 * Pad));
        return Pad + (scale > 0 ? Math.Clamp(seconds / scale, 0, 1) * usable : 0);
    }

    /// <summary>Where the cursor is drawn now (tests).</summary>
    public double CursorX => XFor(Math.Clamp(_dragged ?? Value, 0, Math.Max(0, Length)), Scale, Bounds.Width);

    /// <summary>The right end of this file's bar.</summary>
    public double EndX => XFor(Length, Scale, Bounds.Width);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var y = Bounds.Height / 2;
        var enabled = IsEffectivelyEnabled;
        var accent = Brush("SadAccentBrush", Brushes.DodgerBlue);
        var track = new SolidColorBrush(Color.FromRgb(0x5A, 0x5F, 0x66));
        var start = XFor(0, Scale, width);
        var end = EndX;
        context.DrawRectangle(track, null, new Rect(start, y - (TrackThickness / 2), Math.Max(0, end - start), TrackThickness), 2, 2);
        if (!ShowCursor)
        {
            return;
        }

        var x = CursorX;
        var fill = enabled ? accent : new SolidColorBrush(Color.FromRgb(0x8A, 0x8F, 0x96));
        context.DrawRectangle(fill, null, new Rect(start, y - (TrackThickness / 2), Math.Max(0, x - start), TrackThickness), 2, 2);
        context.DrawEllipse(fill, null, new Point(x, y), CursorRadius, CursorRadius);
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsEffectivelyEnabled || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Pointer.Capture(this);
        _dragged = SecondsAt(e.GetPosition(this).X);
        InvalidateVisual();
        DragStarted?.Invoke(this, _dragged.Value);
        e.Handled = true;
    }

    protected override void OnPointerMoved(PointerEventArgs e)
    {
        base.OnPointerMoved(e);
        if (_dragged is null)
        {
            return;
        }

        _dragged = SecondsAt(e.GetPosition(this).X);
        InvalidateVisual();
        Dragged?.Invoke(this, _dragged.Value);
    }

    protected override void OnPointerReleased(PointerReleasedEventArgs e)
    {
        base.OnPointerReleased(e);
        End();
        e.Pointer.Capture(null);
    }

    protected override void OnPointerCaptureLost(PointerCaptureLostEventArgs e)
    {
        base.OnPointerCaptureLost(e);
        End();
    }

    private void End()
    {
        if (_dragged is not { } seconds)
        {
            return;
        }

        _dragged = null;
        InvalidateVisual();
        DragEnded?.Invoke(this, seconds);
    }

    /// <summary>Seconds under a point, inside this file.</summary>
    public double SecondsAt(double x)
    {
        var usable = Math.Max(1, Bounds.Width - (2 * Pad));
        return Math.Clamp((x - Pad) / usable * Scale, 0, Math.Max(0, Length));
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;
}
