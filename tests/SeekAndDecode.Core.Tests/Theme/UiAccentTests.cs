using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Tests.Theme;

public class UiAccentTests
{
    public static TheoryData<string> Colours => new()
    {
        "#B7410E", "#2F7FD1", "#4C9EEB", "#FFFFFF", "#000000", "#FFFF00", "#00FF66", "#101010", "#7F7F7F", "#0000FF", "#FF0000", "#5A2D82",
    };

    [Theory]
    [MemberData(nameof(Colours))]
    public void Every_theme_colour_gives_readable_controls(string hex)
    {
        Assert.True(Rgb.TryParseHex(hex, out var theme));
        var c = UiAccent.Derive(theme);

        Assert.True(ColorMath.ContrastRatio(c.Accent, UiAccent.Panel) >= UiAccent.UiContrast);
        Assert.True(ColorMath.ContrastRatio(c.Accent, UiAccent.Window) >= UiAccent.UiContrast);
        Assert.True(ColorMath.ContrastRatio(c.OnAccent, c.Accent) >= ColorMath.TextContrastAA, $"check mark on {c.Accent}");
        Assert.True(ColorMath.ContrastRatio(c.AccentText, UiAccent.Panel) >= ColorMath.TextContrastAA);
        Assert.True(ColorMath.ContrastRatio(UiAccent.Text, c.Selected) >= UiAccent.SelectedTextContrast);
        Assert.True(ColorMath.ContrastRatio(UiAccent.Text, c.SelectedHover) >= UiAccent.SelectedTextContrast);
        Assert.NotEqual(UiAccent.Window, c.Selected); // a selected row is visible
    }

    [Fact]
    public void A_colour_that_already_reads_well_is_used_as_it_is()
    {
        Assert.True(Rgb.TryParseHex("#4C9EEB", out var blue));
        Assert.Equal(blue, UiAccent.Derive(blue).Accent);
        Assert.True(Rgb.TryParseHex("#FFFF00", out var yellow));
        var c = UiAccent.Derive(yellow);
        Assert.Equal(yellow, c.Accent);
        Assert.Equal(UiAccent.NearBlack, c.OnAccent); // dark check mark on a light colour
    }

    [Fact]
    public void A_dark_colour_is_made_just_light_enough_keeping_its_hue()
    {
        Assert.True(Rgb.TryParseHex("#5A2D82", out var purple));
        var accent = UiAccent.Derive(purple).Accent;
        Assert.NotEqual(purple, accent);
        Assert.InRange(ColorMath.ContrastRatio(accent, UiAccent.Panel), UiAccent.UiContrast, UiAccent.UiContrast + 0.4);
        Assert.InRange(ColorMath.ToHsl(accent).H, ColorMath.ToHsl(purple).H - 3, ColorMath.ToHsl(purple).H + 3);
    }
}
