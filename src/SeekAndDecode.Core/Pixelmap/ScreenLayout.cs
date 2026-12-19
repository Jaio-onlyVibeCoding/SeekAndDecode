namespace SeekAndDecode.Core.Pixelmap;

public enum ProjectorOrientation
{
    Landscape,

    /// <summary>The projector is turned on its side: its width and height swap.</summary>
    Portrait,
}

/// <summary>How the overlaps are entered (spec/56): whole pixels or % of the projector image.</summary>
public enum OverlapUnit
{
    Pixels,
    Percent,
}

public enum ScreenMode
{
    /// <summary>The canvas follows from the projectors and the overlaps.</summary>
    FromProjectors,

    /// <summary>The user enters the canvas; the overlaps are solved (best fit with residual).</summary>
    FitToTarget,
}

/// <summary>What fills the canvas behind the overlays (spec/56, decision M5c-1).</summary>
public enum ScreenBackground
{
    /// <summary>Single, double and quadruple zones in their own colours.</summary>
    Zones,

    /// <summary>Each zone in the average colour of the projectors covering it.</summary>
    ProjectorColours,

    /// <summary>The cell backgrounds of the Display Builder, one colour per grid cell.</summary>
    ColourTiles,
    Rainbow,
    Checker,
    RgbTiles,
    CmyTiles,

    HueSweepHorizontal,
    HueSweepVertical,
    GreyRampHorizontal,
    GreyRampVertical,
    Solid,
    Black,
}

/// <summary>The blend mask curve (spec/56): linear light weights, or weights raised to 1 / gamma.</summary>
public enum BlendCurve
{
    Gamma,
    Linear,
}

/// <summary>The overlays of the Screen Builder (spec/56), each on or off.</summary>
public sealed record ScreenOverlays
{
    /// <summary>P1, P2 ... in each projector's own part.</summary>
    public bool Ids { get; init; } = true;

    /// <summary>Each projector image outlined in its colour.</summary>
    public bool Outlines { get; init; } = true;

    /// <summary>The middle of every overlap band.</summary>
    public bool CentreLines { get; init; } = true;

    /// <summary>Alignment crosses in the double and quadruple zones.</summary>
    public bool Crosses { get; init; } = true;

    public bool Grid { get; init; } = true;

    /// <summary>A circle on the canvas and one in each projector image.</summary>
    public bool Circles { get; init; } = true;

    /// <summary>The canvas diagonals.</summary>
    public bool Diagonals { get; init; } = true;

    /// <summary>The screen name, large.</summary>
    public bool Name { get; init; } = true;

    /// <summary>The data text at the bottom-left.</summary>
    public bool Stats { get; init; } = true;
}

/// <summary>A projector resolution saved by the user (spec/56 "User presets"), at its landscape size.</summary>
public sealed record ProjectorPreset(int Width, int Height);

/// <summary>
/// Everything the Screen Builder draws (spec/56). Saved in settings: every member has a safe default and <see cref="ScreenCanvas.Normalize"/> repairs
/// enums, colours and numbers that cannot be typed; sizes out of range stay as typed and are reported as problems by <see cref="ScreenCanvas.Build"/>.
/// </summary>
public sealed record ScreenLayout
{
    public const int MaxGrid = 16;
    public const double MinGamma = 1.0;
    public const double MaxGamma = 3.0;
    public const double DefaultGamma = 2.2;
    public const int MinCell = 8;

    public string Name { get; init; } = "Screen 1";

    /// <summary>The projector's native size, landscape (portrait swaps it).</summary>
    public int ProjectorWidth { get; init; } = 1920;

    public int ProjectorHeight { get; init; } = 1080;

    public ProjectorOrientation Orientation { get; init; } = ProjectorOrientation.Landscape;

    public int Columns { get; init; } = 2;

    public int Rows { get; init; } = 1;

    public OverlapUnit OverlapUnit { get; init; } = OverlapUnit.Pixels;

    /// <summary>Overlap between neighbours in a row, in <see cref="OverlapUnit"/> (From projectors mode).</summary>
    public double OverlapH { get; init; } = 288;

    /// <summary>Overlap between neighbours in a column.</summary>
    public double OverlapV { get; init; } = 162;

    public ScreenMode Mode { get; init; } = ScreenMode.FromProjectors;

    /// <summary>The wanted canvas size (Fit to target mode).</summary>
    public int TargetWidth { get; init; } = 3552;

    public int TargetHeight { get; init; } = 1080;

    /// <summary>Physical screen width in metres for pixels per metre; null or not positive = not entered.</summary>
    public double? ScreenWidthM { get; init; }

    public ScreenBackground Background { get; init; } = ScreenBackground.Zones;

    /// <summary>100, 50 or 25 (%), for the zone, projector and cell colours.</summary>
    public int Brightness { get; init; } = 100;

    /// <summary>#RRGGBB of <see cref="ScreenBackground.Solid"/>.</summary>
    public string SolidColor { get; init; } = "#1E5AA8";

    /// <summary>Grid cell side in px (grid lines and cell backgrounds).</summary>
    public int CellSize { get; init; } = 120;

    public ScreenOverlays Overlays { get; init; } = new();

    /// <summary>Colour of the name and data text; default amber as in the Display Builder.</summary>
    public string TextColor { get; init; } = "#DCB422";

    public bool Shadow { get; init; } = true;

    public BlendCurve Curve { get; init; } = BlendCurve.Gamma;

    public double Gamma { get; init; } = DefaultGamma;

    /// <summary>Most decimals a % overlap gets when it is converted from pixels: enough for every pixel up to a 16384 px projector side.</summary>
    public const int MaxPercentDecimals = 3;

    /// <summary>The whole pixels an overlap of <paramref name="percent"/> of a projector side of <paramref name="side"/> px gives (nearest, half away from zero).</summary>
    public static int OverlapPixels(double percent, int side) => (int)Math.Round(side * percent / 100, MidpointRounding.AwayFromZero);

    /// <summary>
    /// The shortest % (0 to <see cref="MaxPercentDecimals"/> decimals) that gives back exactly <paramref name="pixels"/> on a side of <paramref name="side"/> px,
    /// so switching the overlap unit from px to % and back never changes the canvas.
    /// </summary>
    public static decimal OverlapPercent(int pixels, int side)
    {
        if (side <= 0)
        {
            return 0;
        }

        var exact = pixels * 100m / side;
        for (var decimals = 0; decimals < MaxPercentDecimals; decimals++)
        {
            var percent = Math.Round(exact, decimals, MidpointRounding.AwayFromZero);
            if (OverlapPixels((double)percent, side) == pixels)
            {
                return percent;
            }
        }

        return Math.Round(exact, MaxPercentDecimals, MidpointRounding.AwayFromZero);
    }
}
