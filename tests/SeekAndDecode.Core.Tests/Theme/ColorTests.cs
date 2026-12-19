using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Tests.Theme;

public class ColorTests
{
    [Theory]
    [InlineData("#B7410E", 0xB7, 0x41, 0x0E)]
    [InlineData("b7410e", 0xB7, 0x41, 0x0E)]
    [InlineData("  #ffFFff ", 0xFF, 0xFF, 0xFF)]
    [InlineData("#000000", 0, 0, 0)]
    public void Valid_hex_is_parsed(string text, int r, int g, int b)
    {
        Assert.True(Rgb.TryParseHex(text, out var color));
        Assert.Equal(new Rgb((byte)r, (byte)g, (byte)b), color);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("#")]
    [InlineData("#FFF")]
    [InlineData("#GG0000")]
    [InlineData("#12345")]
    [InlineData("#1234567")]
    [InlineData("##123456")]
    [InlineData("+12345")]
    [InlineData("#12 345")]
    public void Invalid_hex_is_rejected(string? text)
    {
        Assert.False(Rgb.TryParseHex(text, out _));
    }

    [Fact]
    public void Hex_round_trip_is_upper_case()
    {
        Assert.Equal("#0AB7FF", new Rgb(0x0A, 0xB7, 0xFF).ToHex());
        Assert.True(Rgb.TryParseHex(new Rgb(1, 2, 3).ToHex(), out var back));
        Assert.Equal(new Rgb(1, 2, 3), back);
    }

    [Fact]
    public void Contrast_matches_wcag_reference_values()
    {
        Assert.Equal(21, ColorMath.ContrastRatio(new Rgb(0, 0, 0), new Rgb(255, 255, 255)), 3);
        Assert.Equal(1, ColorMath.ContrastRatio(new Rgb(90, 90, 90), new Rgb(90, 90, 90)), 6);
        // #767676 on white is the classic 4.54:1 grey
        Assert.Equal(4.54, ColorMath.ContrastRatio(new Rgb(0x76, 0x76, 0x76), new Rgb(255, 255, 255)), 2);
    }

    [Theory]
    [InlineData(0xB7, 0x41, 0x0E)]
    [InlineData(0x46, 0x82, 0xB4)]
    [InlineData(0, 0, 0)]
    [InlineData(255, 255, 255)]
    [InlineData(255, 0, 255)]
    public void Hsl_round_trip_is_within_one_step(int r, int g, int b)
    {
        var c = new Rgb((byte)r, (byte)g, (byte)b);
        var (h, s, l) = ColorMath.ToHsl(c);
        var back = ColorMath.FromHsl(h, s, l);
        Assert.InRange(Math.Abs(back.R - c.R), 0, 1);
        Assert.InRange(Math.Abs(back.G - c.G), 0, 1);
        Assert.InRange(Math.Abs(back.B - c.B), 0, 1);
    }

    [Fact]
    public void Limit_luminance_keeps_dark_colours_and_darkens_light_ones()
    {
        var dark = new Rgb(20, 30, 40);
        Assert.Equal(dark, ColorMath.LimitLuminance(dark, 0.15));

        var limited = ColorMath.LimitLuminance(new Rgb(255, 255, 0), 0.15);
        Assert.InRange(ColorMath.RelativeLuminance(limited), 0.10, 0.15);
        Assert.True(limited.B < 10, "hue kept: still yellow");
    }

    [Fact]
    public void Presets_are_twelve_distinct_colours_and_include_the_fallback()
    {
        Assert.Equal(12, ThemeColors.Presets.Count);
        Assert.Equal(12, ThemeColors.Presets.Select(p => p.Color).Distinct().Count());
        Assert.Contains(ThemeColors.Presets, p => p.Color == ThemeColors.Fallback);
    }
}
