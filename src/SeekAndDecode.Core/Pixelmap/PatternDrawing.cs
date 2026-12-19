namespace SeekAndDecode.Core.Pixelmap;

/// <summary>Drawing helpers shared by the Display Builder (spec/55) and the Screen Builder (spec/56): text runs, borders, text measuring.</summary>
public static class PatternDrawing
{
    /// <summary>The width of a text in pixels at a font size.</summary>
    public static double Measure(IGlyphSource glyphs, string text, int size, bool bold)
    {
        ArgumentNullException.ThrowIfNull(glyphs);
        var width = 0.0;
        foreach (var c in text ?? "")
        {
            width += glyphs.Glyph(c, size, bold).Advance;
        }

        return width;
    }

    /// <summary>The font size, at most <paramref name="size"/>, at which the text is at most <paramref name="maxWidth"/> wide.</summary>
    public static int FitSize(IGlyphSource glyphs, string text, int size, bool bold, int maxWidth)
    {
        if (size <= 0 || maxWidth <= 0 || string.IsNullOrEmpty(text))
        {
            return 0;
        }

        var width = Measure(glyphs, text, size, bold);
        if (width <= maxWidth)
        {
            return size;
        }

        var fit = (int)Math.Floor(size * maxWidth / width);
        while (fit > 0 && Measure(glyphs, text, fit, bold) > maxWidth)
        {
            fit--;
        }

        return fit;
    }

    /// <summary>Adds a line of text with its pen at (x, baseline), rounded to whole pixels; with <paramref name="shadow"/> a soft black copy goes under it.</summary>
    public static void AddText(List<PatternShape> shapes, IGlyphSource glyphs, string text, int size, bool bold, double x, double baseline, PatternColor color, bool shadow)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        ArgumentNullException.ThrowIfNull(glyphs);
        ArgumentNullException.ThrowIfNull(text);
        var placed = new List<PlacedGlyph>(text.Length);
        var pen = 0.0;
        foreach (var c in text)
        {
            var g = glyphs.Glyph(c, size, bold);
            placed.Add(new PlacedGlyph(Math.Round(pen), g));
            pen += g.Advance;
        }

        var m = glyphs.Metrics(size, bold);
        x = Math.Round(x);
        baseline = Math.Round(baseline);
        if (shadow)
        {
            var off = Math.Max(1, Math.Round(size * 0.06));
            shapes.Add(new GlyphRunShape(x + off, baseline + off, placed, m.Ascent, m.Descent, PatternColor.Black, 0.75));
        }

        shapes.Add(new GlyphRunShape(x, baseline, placed, m.Ascent, m.Descent, color));
    }

    /// <summary>A 1 px line along the four inner edges of a rectangle.</summary>
    public static void AddBorder(List<PatternShape> shapes, PixelRect r, PatternColor color)
    {
        ArgumentNullException.ThrowIfNull(shapes);
        shapes.Add(new RectShape(new PixelRect(r.X, r.Y, r.Width, 1), color)); // top
        shapes.Add(new RectShape(new PixelRect(r.X, r.Y, 1, r.Height), color)); // left
        shapes.Add(new RectShape(new PixelRect(r.Right - 1, r.Y, 1, r.Height), color)); // right
        shapes.Add(new RectShape(new PixelRect(r.X, r.Bottom - 1, r.Width, 1), color)); // bottom
    }
}
