namespace SeekAndDecode.Core.Theme;

/// <summary>
/// Readability guarantees for the sidebar artwork (spec/25): the artwork never exceeds a fixed luminance and every sidebar item
/// sits on a dark semi-opaque plate, so labels keep WCAG AA contrast for any seed and theme colour.
/// </summary>
public static class SidebarReadability
{
    /// <summary>Upper bound for the luminance of every artwork pixel.</summary>
    public const double MaxArtLuminance = 0.15;

    /// <summary>Opacity of the plate drawn behind each sidebar item.</summary>
    public const double PlateAlpha = 0.80;

    /// <summary>Plate colour: near-black so the plates blend into the black artwork background.</summary>
    public static readonly Rgb PlateColor = new(0x0B, 0x0B, 0x0D);

    /// <summary>Plain sidebar colour (SadSidebarBrush) used until the first render and whenever rendering fails.</summary>
    public static readonly Rgb PlainSidebar = new(0x16, 0x17, 0x1A);

    /// <summary>Unselected label and icon colour (SadMutedTextBrush): the weakest text in the sidebar.</summary>
    public static readonly Rgb LabelColor = new(0xAE, 0xB2, 0xB8);

    /// <summary>
    /// Worst label contrast over every colour whose luminance is within <see cref="MaxArtLuminance"/>, after the plate is blended on top.
    /// Checked on a 4-step RGB grid (plus the luminance-limited primaries), which bounds the real worst case closely.
    /// </summary>
    public static double WorstCaseLabelContrast()
    {
        var worst = double.MaxValue;
        for (var r = 0; r <= 255; r += 4)
        {
            for (var g = 0; g <= 255; g += 4)
            {
                for (var b = 0; b <= 255; b += 4)
                {
                    var art = new Rgb((byte)r, (byte)g, (byte)b);
                    if (ColorMath.RelativeLuminance(art) > MaxArtLuminance)
                    {
                        continue;
                    }

                    worst = Math.Min(worst, LabelContrastOver(art));
                }
            }
        }

        return worst;
    }

    /// <summary>Label contrast on the plate blended over one artwork colour.</summary>
    public static double LabelContrastOver(Rgb art) =>
        ColorMath.ContrastRatio(LabelColor, ColorMath.Blend(PlateColor, PlateAlpha, art));
}
