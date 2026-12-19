using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Media;
using SeekAndDecode.Core.Cutter;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The bar of the Cutter page (spec/59, decision M5f-2): the stretch of the file the page shows (the whole file, or less when zoomed: decision
/// M5f-10), the kept parts numbered, the In or Out mark waiting for its pair, the cursor, and the waveform under it when there is one. Press and
/// drag: a quick look; release: the exact frame. Ctrl+wheel asks the page to zoom around the pointer.
/// </summary>
public sealed class CutBar : Control
{
    /// <summary>Room at both ends so that the cursor is whole at 0 and at the end.</summary>
    public const double Pad = 7;

    private const double PartsHeight = 26;
    private const double WaveHeight = 44;

    public static readonly StyledProperty<double> DurationProperty = AvaloniaProperty.Register<CutBar, double>(nameof(Duration));

    public static readonly StyledProperty<double> PositionProperty = AvaloniaProperty.Register<CutBar, double>(nameof(Position));

    /// <summary>The first second shown; with <see cref="ViewLength"/> 0 the bar shows the whole file.</summary>
    public static readonly StyledProperty<double> ViewStartProperty = AvaloniaProperty.Register<CutBar, double>(nameof(ViewStart));

    public static readonly StyledProperty<double> ViewLengthProperty = AvaloniaProperty.Register<CutBar, double>(nameof(ViewLength));

    public static readonly StyledProperty<IReadOnlyList<CutPart>?> PartsProperty = AvaloniaProperty.Register<CutBar, IReadOnlyList<CutPart>?>(nameof(Parts));

    public static readonly StyledProperty<double?> MarkInProperty = AvaloniaProperty.Register<CutBar, double?>(nameof(MarkIn));

    public static readonly StyledProperty<double?> MarkOutProperty = AvaloniaProperty.Register<CutBar, double?>(nameof(MarkOut));

    public static readonly StyledProperty<Waveform?> WaveformProperty = AvaloniaProperty.Register<CutBar, Waveform?>(nameof(Waveform));

    public static readonly StyledProperty<bool> ShowWaveformProperty = AvaloniaProperty.Register<CutBar, bool>(nameof(ShowWaveform));

    /// <summary>Seconds of the file at the bar's 0 (a video's first frame is not always at the start of the file, where the waveform begins).</summary>
    public static readonly StyledProperty<double> WaveformOffsetProperty = AvaloniaProperty.Register<CutBar, double>(nameof(WaveformOffset));

    public static readonly StyledProperty<bool> IsRemoveModeProperty = AvaloniaProperty.Register<CutBar, bool>(nameof(IsRemoveMode));

    private double? _dragged;

    // The loudest peak of every column, kept while the waveform, the view, the width and the offset stay: a cursor that moves (playing, dragging)
    // redraws the bar without reading up to a million peaks again
    private float[] _columnPeaks = [];
    private Waveform? _columnWave;
    private (CutView View, int Columns, double Offset, double Duration) _columnKey;

    static CutBar()
    {
        AffectsRender<CutBar>(DurationProperty, PositionProperty, ViewStartProperty, ViewLengthProperty, PartsProperty, MarkInProperty, MarkOutProperty,
            WaveformProperty, ShowWaveformProperty, WaveformOffsetProperty, IsRemoveModeProperty, IsEnabledProperty);
        AffectsMeasure<CutBar>(ShowWaveformProperty);
        FocusableProperty.OverrideDefaultValue<CutBar>(false);
    }

    public CutBar()
    {
        Cursor = new Cursor(StandardCursorType.Hand);
        ClipToBounds = true;
    }

    public double Duration
    {
        get => GetValue(DurationProperty);
        set => SetValue(DurationProperty, value);
    }

    /// <summary>The cursor: seconds since the first frame.</summary>
    public double Position
    {
        get => GetValue(PositionProperty);
        set => SetValue(PositionProperty, value);
    }

    public double ViewStart
    {
        get => GetValue(ViewStartProperty);
        set => SetValue(ViewStartProperty, value);
    }

    public double ViewLength
    {
        get => GetValue(ViewLengthProperty);
        set => SetValue(ViewLengthProperty, value);
    }

    public IReadOnlyList<CutPart>? Parts
    {
        get => GetValue(PartsProperty);
        set => SetValue(PartsProperty, value);
    }

    public double? MarkIn
    {
        get => GetValue(MarkInProperty);
        set => SetValue(MarkInProperty, value);
    }

    public double? MarkOut
    {
        get => GetValue(MarkOutProperty);
        set => SetValue(MarkOutProperty, value);
    }

    public Waveform? Waveform
    {
        get => GetValue(WaveformProperty);
        set => SetValue(WaveformProperty, value);
    }

    /// <summary>The waveform lane is there (the waveform itself may still be on its way).</summary>
    public bool ShowWaveform
    {
        get => GetValue(ShowWaveformProperty);
        set => SetValue(ShowWaveformProperty, value);
    }

    public double WaveformOffset
    {
        get => GetValue(WaveformOffsetProperty);
        set => SetValue(WaveformOffsetProperty, value);
    }

    public bool IsRemoveMode
    {
        get => GetValue(IsRemoveModeProperty);
        set => SetValue(IsRemoveModeProperty, value);
    }

    /// <summary>Pressed or dragged: seconds under the pointer and whether it is the release (the exact frame) or a quick look.</summary>
    public event EventHandler<(double Seconds, bool Final)>? Seek;

    /// <summary>Ctrl+wheel: the seconds under the pointer and the zoom factor (above 1 zooms in).</summary>
    public event EventHandler<(double Anchor, double Factor)>? Zoom;

    /// <summary>The stretch drawn: the view, or the whole file when there is none.</summary>
    public CutView View => ViewLength > 0 ? new CutView(ViewStart, ViewLength) : new CutView(0, Math.Max(0, Duration));

    /// <summary>Where a time is drawn on a bar of this width showing <paramref name="view"/> (outside the view: past the ends).</summary>
    public static double XFor(double seconds, CutView view, double width)
    {
        var usable = Math.Max(0, width - (2 * Pad));
        return Pad + (view.Length > 0 ? (seconds - view.Start) / view.Length * usable : 0);
    }

    /// <summary>Seconds under a point, inside the view.</summary>
    public double SecondsAt(double x)
    {
        var view = View;
        var usable = Math.Max(1, Bounds.Width - (2 * Pad));
        return Math.Clamp(view.Start + ((x - Pad) / usable * view.Length), view.Start, Math.Max(view.Start, view.End));
    }

    protected override Size MeasureOverride(Size availableSize) =>
        new(double.IsInfinity(availableSize.Width) ? 300 : availableSize.Width, PartsHeight + (ShowWaveform ? WaveHeight + 2 : 0) + 4);

    public override void Render(DrawingContext context)
    {
        var width = Bounds.Width;
        var height = Bounds.Height;
        var view = View;
        var accent = Brush("SadAccentBrush", Brushes.DodgerBlue);
        var text = Brush("SadTextBrush", Brushes.White);
        var warning = Brush("SadWarningBrush", Brushes.Orange);
        var error = Brush("SadErrorBrush", Brushes.IndianRed);
        var track = new SolidColorBrush(Color.FromArgb(0x55, 0x80, 0x86, 0x8E));
        var left = Pad;
        var right = Math.Max(Pad, width - Pad);
        var partsTop = 2.0;
        double X(double seconds) => XFor(seconds, view, width);

        // The file, or the stretch shown
        context.DrawRectangle(track, null, new Rect(left, partsTop, Math.Max(0, right - left), PartsHeight), 3, 3);

        // The kept parts in the view, numbered in play order
        if (Parts is { } parts && view.Length > 0)
        {
            var fill = new SolidColorBrush(((accent as ISolidColorBrush)?.Color ?? Colors.DodgerBlue), 0.6);
            var edge = new Pen(accent, 1);
            for (var i = 0; i < parts.Count; i++)
            {
                if (parts[i].End < view.Start || parts[i].Start > view.End)
                {
                    continue;
                }

                var a = Math.Max(left - 2, X(parts[i].Start));
                var b = Math.Max(a + 1, Math.Min(right + 2, X(parts[i].End)));
                var rect = new Rect(a, partsTop, b - a, PartsHeight);
                context.DrawRectangle(fill, edge, rect, 2, 2);
                var label = new FormattedText((i + 1).ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                    Typeface.Default, 11, text);
                if (label.Width + 4 < rect.Width)
                {
                    context.DrawText(label, new Point(a + ((rect.Width - label.Width) / 2), partsTop + ((PartsHeight - label.Height) / 2)));
                }
            }
        }

        // The waveform: one line per column, from the middle
        var waveTop = partsTop + PartsHeight + 2;
        if (ShowWaveform)
        {
            var waveHeight = Math.Max(WaveHeight, height - waveTop - 2);
            context.DrawRectangle(new SolidColorBrush(Color.FromArgb(0x30, 0x80, 0x86, 0x8E)), null, new Rect(left, waveTop, Math.Max(0, right - left), waveHeight), 3, 3);
            if (Waveform is { } wave && wave.Peaks.Count > 0 && view.Length > 0)
            {
                DrawWaveform(context, wave, view, new Pen(accent, 1), left, right, waveTop + (waveHeight / 2), (waveHeight / 2) - 1);
            }
        }

        // The mark waiting for its pair
        var markBrush = IsRemoveMode ? error : warning;
        var markPen = new Pen(markBrush, 2);
        foreach (var mark in new[] { MarkIn, MarkOut })
        {
            if (mark is { } m && m >= view.Start && m <= view.End)
            {
                var x = X(m);
                context.DrawLine(markPen, new Point(x, 0), new Point(x, height));
            }
        }

        // The cursor
        var position = _dragged ?? Position;
        if (position >= view.Start - 1e-9 && position <= view.End + 1e-9)
        {
            var cx = X(position);
            context.DrawLine(new Pen(text, 2), new Point(cx, 0), new Point(cx, height));
            context.DrawEllipse(text, null, new Point(cx, 3), 4, 4);
        }
    }

    /// <summary>The loudest peak of every column's seconds; the waveform counts from the start of the file, WaveformOffset seconds before the bar's 0.</summary>
    private void DrawWaveform(DrawingContext context, Waveform wave, CutView view, Pen pen, double left, double right, double middle, double half)
    {
        var columns = (int)Math.Max(1, right - left);
        // The waveform by reference: its record equality would compare every peak
        var key = (view, columns, WaveformOffset, Duration);
        if (!ReferenceEquals(wave, _columnWave) || key != _columnKey)
        {
            _columnPeaks = ColumnPeaks(wave, view, columns);
            (_columnWave, _columnKey) = (wave, key);
        }

        for (var c = 0; c < _columnPeaks.Length; c++)
        {
            if (_columnPeaks[c] < 0)
            {
                continue;
            }

            var h = Math.Max(0.5, _columnPeaks[c] * half);
            context.DrawLine(pen, new Point(left + c + 0.5, middle - h), new Point(left + c + 0.5, middle + h));
        }
    }

    /// <summary>The loudest peak of each column (-1: no sound there, before the start or after the end of the waveform).</summary>
    private float[] ColumnPeaks(Waveform wave, CutView view, int columns)
    {
        var peaks = wave.Peaks;
        var result = new float[columns];
        Array.Fill(result, -1f);
        var perSecond = peaks.Count / (wave.DurationSeconds > 0 ? wave.DurationSeconds : Math.Max(Duration, 1e-9));
        for (var c = 0; c < columns; c++)
        {
            var from = (int)Math.Floor((view.Start + ((double)c / columns * view.Length) + WaveformOffset) * perSecond);
            var to = Math.Min(peaks.Count, (int)Math.Floor((view.Start + ((double)(c + 1) / columns * view.Length) + WaveformOffset) * perSecond));
            if (from >= peaks.Count)
            {
                break;
            }

            if (to <= 0)
            {
                continue;
            }

            from = Math.Max(0, from);
            var peak = 0f;
            for (var p = from; p < Math.Max(to, from + 1); p++)
            {
                peak = Math.Max(peak, peaks[p]);
            }

            result[c] = peak;
        }

        return result;
    }

    protected override void OnPointerPressed(PointerPressedEventArgs e)
    {
        base.OnPointerPressed(e);
        if (!IsEffectivelyEnabled || Duration <= 0 || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        e.Pointer.Capture(this);
        _dragged = SecondsAt(e.GetPosition(this).X);
        InvalidateVisual();
        Seek?.Invoke(this, (_dragged.Value, false));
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
        Seek?.Invoke(this, (_dragged.Value, false));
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

    /// <summary>Ctrl+wheel zooms around the pointer; the plain wheel is left to the page.</summary>
    protected override void OnPointerWheelChanged(PointerWheelEventArgs e)
    {
        base.OnPointerWheelChanged(e);
        if (!IsEffectivelyEnabled || Duration <= 0 || !e.KeyModifiers.HasFlag(KeyModifiers.Control) || e.Delta.Y == 0)
        {
            return;
        }

        Zoom?.Invoke(this, (SecondsAt(e.GetPosition(this).X), Math.Pow(CutZoom.WheelFactor, e.Delta.Y)));
        e.Handled = true;
    }

    private void End()
    {
        if (_dragged is not { } seconds)
        {
            return;
        }

        _dragged = null;
        InvalidateVisual();
        Seek?.Invoke(this, (seconds, true));
    }

    private IBrush Brush(string key, IBrush fallback) =>
        this.TryFindResource(key, ActualThemeVariant, out var value) && value is IBrush brush ? brush : fallback;
}
