namespace SeekAndDecode.Core.Theme;

/// <summary>Whether a text colour chosen by the user can be read on the dark list (spec/40).</summary>
public static class ReadableColors
{
    /// <summary>Background of the file list.</summary>
    public static readonly Rgb DarkList = new(0x1E, 0x1F, 0x22);

    /// <summary>WCAG minimum for large or bold text; the highlighted cells are semi-bold.</summary>
    public const double MinContrast = 3.0;

    public static bool IsPoorOnDarkList(Rgb color) => ColorMath.ContrastRatio(color, DarkList) < MinContrast;
}
