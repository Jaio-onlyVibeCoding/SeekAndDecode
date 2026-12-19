using SeekAndDecode.Core.Pixelmap;

namespace SeekAndDecode.Core.Tests.Pixelmap;

/// <summary>
/// A font for tests: every character but the space is a solid block 0.5 x 0.7 of the size (0.6 wide when bold) standing on the baseline,
/// advance 0.6 of the size (0.7 bold); ascent 0.8, descent 0.2.
/// </summary>
internal sealed class FakeGlyphs : IGlyphSource
{
    public static FakeGlyphs Instance { get; } = new();

    public GlyphMask Glyph(char c, int size, bool bold)
    {
        var advance = size * (bold ? 0.7 : 0.6);
        if (c == ' ' || size <= 0)
        {
            return GlyphMask.Empty(advance);
        }

        var w = Math.Max(1, (int)(size * (bold ? 0.6 : 0.5)));
        var h = Math.Max(1, (int)(size * 0.7));
        return new GlyphMask(w, h, 0, -h, advance, Enumerable.Repeat((byte)255, w * h).ToArray());
    }

    public GlyphMetrics Metrics(int size, bool bold) => new(size * 0.8, size * 0.2);
}
