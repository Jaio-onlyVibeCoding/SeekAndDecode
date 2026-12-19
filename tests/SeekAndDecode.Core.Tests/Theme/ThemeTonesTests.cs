using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Tests.Theme;

public class ThemeTonesTests
{
    public static TheoryData<string> EdgeColours =>
    [
        "#000000", "#FFFFFF", "#FF0000", "#00FF00", "#0000FF", "#FFFF00", "#00FFFF", "#FF00FF",
        "#F2D21B", "#B7410E", "#808080", "#0078D4",
    ];

    [Theory]
    [MemberData(nameof(EdgeColours))]
    public void Every_tone_stays_below_the_artwork_luminance_limit(string hex)
    {
        var tones = ThemeTones.Derive(Parse(hex));

        foreach (var tone in tones.All)
        {
            Assert.True(ColorMath.RelativeLuminance(tone) <= SidebarReadability.MaxArtLuminance, $"{hex}: {tone} too light");
        }
    }

    [Theory]
    [MemberData(nameof(EdgeColours))]
    public void Tones_keep_their_order_from_dark_base_to_highlight(string hex)
    {
        var t = ThemeTones.Derive(Parse(hex));


        Assert.True(L(t.Base) < L(t.InkDim));
        Assert.True(L(t.InkDim) < L(t.Ink));
        Assert.True(L(t.Ink) <= L(t.Highlight));

        Assert.True(L(t.Base) < 0.015, "the base stays dark so the sidebar stays dark");
    }

    [Fact]
    public void Tones_keep_the_hue_of_the_theme()
    {
        var t = ThemeTones.Derive(new Rgb(0x46, 0x82, 0xB4)); // steel blue, hue ~207

        Assert.InRange(ColorMath.ToHsl(t.Ink).H, 190, 225);
        Assert.InRange(ColorMath.ToHsl(t.Highlight).H, 190, 225);
    }

    [Theory]
    [MemberData(nameof(EdgeColours))]
    public void Faces_stay_below_the_limit_and_each_kind_is_apart_from_the_next(string hex)
    {
        var tones = ThemeTones.Derive(Parse(hex));

        foreach (var kind in Enum.GetValues<TileFaceKind>())
        {
            Assert.True(L(tones.FaceColour(kind, 1)) <= SidebarReadability.MaxArtLuminance, $"{hex}: {kind}");
        }

        Assert.True(L(tones.FaceColour(TileFaceKind.Top, 1)) > L(tones.FaceColour(TileFaceKind.Top, 0)), "nearer faces are brighter");
        Assert.True(L(tones.FaceColour(TileFaceKind.Top, 0)) > L(tones.FaceColour(TileFaceKind.FacingX, 0)), "each axis stands apart from the next");
        Assert.True(L(tones.FaceColour(TileFaceKind.FacingX, 0)) > L(tones.FaceColour(TileFaceKind.FacingZ, 0)));
        Assert.True(L(tones.FaceColour(TileFaceKind.FacingZ, 0)) > L(tones.FaceColour(TileFaceKind.WindowOnX, 0)));
        Assert.True(L(tones.FaceColour(TileFaceKind.WindowOnZ, 0)) > L(tones.Base), "a window is not black");
    }

    [Fact]
    public void Same_colour_gives_same_tones()
    {
        Assert.Equal(ThemeTones.Derive(ThemeColors.Fallback), ThemeTones.Derive(ThemeColors.Fallback));
    }

    [Fact]
    public void Label_on_plate_keeps_wcag_aa_over_any_allowed_artwork_colour()
    {
        Assert.True(SidebarReadability.WorstCaseLabelContrast() >= ColorMath.TextContrastAA);
    }

    private static double L(Rgb c) => ColorMath.RelativeLuminance(c);

    private static Rgb Parse(string hex) => Rgb.TryParseHex(hex, out var c) ? c : throw new ArgumentException(hex);
}
