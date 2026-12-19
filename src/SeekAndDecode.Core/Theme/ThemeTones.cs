namespace SeekAndDecode.Core.Theme;

/// <summary>
/// The tone set derived from one theme colour (spec/25). Tones keep the theme hue and saturation but get fixed target luminances,
/// so the artwork has the same depth and stays equally dark for every theme colour (white and yellow included), always at or below
/// <see cref="SidebarReadability.MaxArtLuminance"/>.
/// </summary>
/// <param name="Base">The near-black the windows lean towards.</param>
/// <param name="InkDim">Faces looking along Z, the darker ones.</param>
/// <param name="Ink">Faces looking along X.</param>
/// <param name="Highlight">Faces looking along Y, the brightest.</param>
public sealed record ThemeTones(Rgb Base, Rgb InkDim, Rgb Ink, Rgb Highlight)
{
    /// <summary>How far faces looking along Y go from the tone of X towards the brightest at the far corner of a room.</summary>
    private const double TopFar = 0.4;

    /// <summary>How much brighter faces looking along X and Z get towards the viewer.</summary>
    private const double NearLift = 0.3;

    /// <summary>A window is not black, only darker than its wall.</summary>
    private const double WindowTone = 0.35;

    public IEnumerable<Rgb> All => [Base, InkDim, Ink, Highlight];

    /// <summary>The colour of a face: one tone for each axis, brighter towards the viewer, so that the corner of a room looks deep.</summary>
    public Rgb FaceColour(TileFaceKind kind, double nearness)
    {
        var near = Math.Clamp(nearness, 0, 1);
        return kind switch
        {
            TileFaceKind.Top => ColorMath.Lerp(ColorMath.Lerp(Ink, Highlight, TopFar), Highlight, near),
            TileFaceKind.FacingX => ColorMath.Lerp(Ink, Highlight, near * NearLift),
            TileFaceKind.FacingZ => ColorMath.Lerp(InkDim, Ink, near * NearLift),
            _ => ColorMath.Lerp(Base, InkDim, WindowTone),
        };
    }

    public static ThemeTones Derive(Rgb theme)
    {
        var (h, s, _) = ColorMath.ToHsl(theme);
        var ink = Math.Min(s, 0.85);
        var max = SidebarReadability.MaxArtLuminance;

        return new ThemeTones(
            Base: Tone(h, ink * 0.30, 0.0016),
            InkDim: Tone(h, ink * 0.55, max * 0.28),
            Ink: Tone(h, ink * 0.80, max * 0.6),
            Highlight: Tone(h, ink * 0.65, max * 0.97));
    }

    /// <summary>The colour of this hue and saturation whose luminance is closest to (never above) the target.</summary>
    private static Rgb Tone(double h, double s, double targetLuminance) =>
        ColorMath.ToneAtLuminance(h, s, targetLuminance);
}
