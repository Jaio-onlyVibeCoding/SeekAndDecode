using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Tests.Theme;

public class ReadableColorsTests
{
    [Theory]
    [InlineData(0x20, 0x26, 0x2E)] // almost the list background
    [InlineData(0x00, 0x00, 0x00)]
    [InlineData(0x1E, 0x1F, 0x22)] // exactly the list background
    [InlineData(0x40, 0x40, 0x80)] // dark blue
    public void Dark_colours_are_poor_on_the_list(byte r, byte g, byte b) =>
        Assert.True(ReadableColors.IsPoorOnDarkList(new Rgb(r, g, b)));

    [Theory]
    [InlineData(0xFF, 0xFF, 0xFF)]
    [InlineData(0x4F, 0xC3, 0xF7)] // default rule colour
    [InlineData(0xFF, 0xB0, 0x20)] // default alert colour
    [InlineData(0x7C, 0xE3, 0x8B)]
    public void Light_colours_are_fine_on_the_list(byte r, byte g, byte b) =>
        Assert.False(ReadableColors.IsPoorOnDarkList(new Rgb(r, g, b)));
}
