namespace SeekAndDecode.Core.Cutter;

/// <summary>The stretch of the file the Cutter's bar shows: from <see cref="Start"/>, <see cref="Length"/> seconds (since the first frame).</summary>
public readonly record struct CutView(double Start, double Length)
{
    public double End => Start + Length;
}

/// <summary>Zoom of the Cutter's bar (decision M5f-10): pure, every view stays inside the file.</summary>
public static class CutZoom
{
    /// <summary>The closest view: one second across the bar.</summary>
    public const double MinLength = 1;

    /// <summary>The - and + buttons halve or double the seconds shown.</summary>
    public const double ButtonFactor = 2;

    /// <summary>One notch of Ctrl+wheel.</summary>
    public const double WheelFactor = 1.25;

    /// <summary>The whole file.</summary>
    public static CutView Fit(double duration) => new(0, Math.Max(0, Finite(duration)));

    /// <summary>The bar shows less than the whole file.</summary>
    public static bool IsZoomed(CutView view, double duration) => duration > 0 && view.Length < duration - 1e-9;

    /// <summary>A view moved and sized back inside the file: at least <see cref="MinLength"/> (or the whole of a shorter file), at most the file.</summary>
    public static CutView Clamp(CutView view, double duration)
    {
        duration = Math.Max(0, Finite(duration));
        var length = Math.Clamp(Finite(view.Length, duration), Math.Min(MinLength, duration), duration);
        var start = Math.Clamp(Finite(view.Start), 0, duration - length);
        return new CutView(start, length);
    }

    /// <summary>
    /// Zooms in (<paramref name="factor"/> above 1) or out (below 1) keeping <paramref name="anchor"/> where it is on the bar (the pointer for the
    /// wheel, the cursor for the buttons).
    /// </summary>
    public static CutView ZoomAt(CutView view, double duration, double anchor, double factor)
    {
        view = Clamp(view, duration);
        if (!(factor > 0) || !double.IsFinite(factor) || view.Length <= 0)
        {
            return view;
        }

        var place = Math.Clamp((Finite(anchor) - view.Start) / view.Length, 0, 1);
        var length = Math.Clamp(view.Length / factor, Math.Min(MinLength, duration), duration);
        var start = Math.Clamp(anchor, view.Start, view.End) - (place * length);
        return Clamp(new CutView(start, length), duration);
    }

    /// <summary>
    /// The view that keeps <paramref name="position"/> on the bar: unchanged while it is inside; past the right edge the view turns a page so the
    /// cursor is near the left, past the left edge so it is near the right (playing or stepping goes on without jumping back and forth).
    /// </summary>
    public static CutView Follow(CutView view, double duration, double position)
    {
        view = Clamp(view, duration);
        if (!double.IsFinite(position) || (position >= view.Start && position <= view.End))
        {
            return view;
        }

        var start = position > view.End ? position - (0.1 * view.Length) : position - (0.9 * view.Length);
        return Clamp(view with { Start = start }, duration);
    }

    private static double Finite(double value, double fallback = 0) => double.IsFinite(value) ? value : fallback;
}
