namespace SeekAndDecode.Core.Pixelmap;

/// <summary>A rectangle in whole canvas pixels; <see cref="Right"/> and <see cref="Bottom"/> are exclusive.</summary>
public readonly record struct PixelRect(int X, int Y, int Width, int Height)
{
    public int Right => X + Width;

    public int Bottom => Y + Height;

    public bool IsEmpty => Width <= 0 || Height <= 0;

    public bool Contains(double x, double y) => x >= X && x < Right && y >= Y && y < Bottom;

    public PixelRect Offset(int dx, int dy) => this with { X = X + dx, Y = Y + dy };
}

/// <summary>
/// One area of the canvas (spec/55 shared engine): an LED tile here, a projector image in Screen Builder.
/// The id is what the tool uses to find it again (hit test).
/// </summary>
public sealed record PatternArea(string Id, PixelRect Bounds);

/// <summary>Something drawn on the canvas. Shapes are drawn in list order, later ones on top.</summary>
public abstract record PatternShape(PatternColor Color)
{
    /// <summary>The first canvas row the shape can touch.</summary>
    internal abstract double Top { get; }

    /// <summary>The canvas row after the last one the shape can touch.</summary>
    internal abstract double Bottom { get; }
}

/// <summary>A filled rectangle in whole canvas pixels.</summary>
public sealed record RectShape(PixelRect Rect, PatternColor Color) : PatternShape(Color)
{
    internal override double Top => Rect.Y;

    internal override double Bottom => Rect.Bottom;
}

/// <summary>
/// A straight line from (X0, Y0) to (X1, Y1) in canvas coordinates (pixel edges, so the centre of pixel 0 is 0.5), <see cref="Width"/> pixels wide,
/// with square-cut ends. A pixel is drawn when its centre is inside the band of the line.
/// </summary>
public sealed record LineShape(double X0, double Y0, double X1, double Y1, double Width, PatternColor Color) : PatternShape(Color)
{
    internal override double Top => Math.Min(Y0, Y1) - Width;

    internal override double Bottom => Math.Max(Y0, Y1) + Width;
}

/// <summary>A circle line: pixels whose centre is between Radius - Width/2 and Radius + Width/2 from the centre.</summary>
public sealed record RingShape(double CenterX, double CenterY, double Radius, double Width, PatternColor Color) : PatternShape(Color)
{
    internal override double Top => CenterY - Radius - Width;

    internal override double Bottom => CenterY + Radius + Width;
}

/// <summary>
/// An image in straight (not premultiplied) RGBA bytes, row after row: a logo of the Display Builder (decision M5b-4). Decoded by the App, never by Core.
/// </summary>
public sealed class PatternImage
{
    public PatternImage(int width, int height, byte[] rgba)
    {
        ArgumentNullException.ThrowIfNull(rgba);
        if (width <= 0 || height <= 0 || rgba.Length != checked(width * height * 4))
        {
            throw new ArgumentException("The pixels do not match the size.", nameof(rgba));
        }

        Width = width;
        Height = height;
        Rgba = rgba;
    }

    public int Width { get; }

    public int Height { get; }

    public byte[] Rgba { get; }
}

/// <summary>
/// An image drawn with its top-left at (X, Y) in canvas pixels, <see cref="Scale"/> canvas pixels per image pixel (aspect kept), blended by its alpha.
/// Sampled bilinearly when it is not drawn one to one.
/// </summary>
public sealed record ImageShape(double X, double Y, double Scale, PatternImage Image) : PatternShape(PatternColor.White)
{
    public double Width => Image.Width * Scale;

    public double Height => Image.Height * Scale;

    internal override double Top => Y;

    internal override double Bottom => Y + Height;
}

/// <summary>One glyph as an alpha mask (0..255, row after row) with where it sits from the pen position on the baseline, and how far the pen then moves.</summary>
public sealed record GlyphMask(int Width, int Height, int OffsetX, int OffsetY, double Advance, byte[] Alpha)
{
    public static GlyphMask Empty(double advance) => new(0, 0, 0, 0, advance, []);
}

/// <summary>Font sizes of a glyph source at one size: ascent and descent in pixels (both positive).</summary>
public readonly record struct GlyphMetrics(double Ascent, double Descent);

/// <summary>
/// Turns characters into glyph masks in a real font (decision M5b-4: Arial, bold for display names). The App implements it with the system font;
/// Core only places the glyphs, so it has no I/O. Implementations must be thread-safe (scenes are built off the UI thread).
/// </summary>
public interface IGlyphSource
{
    GlyphMask Glyph(char c, int size, bool bold);

    GlyphMetrics Metrics(int size, bool bold);
}

/// <summary>A glyph of a run, at its pen position relative to the run's origin.</summary>
public readonly record struct PlacedGlyph(double X, GlyphMask Mask);

/// <summary>
/// A line of text: glyph masks placed along a baseline at (X, Baseline) in canvas pixels, painted in its colour by their alpha times
/// <see cref="Opacity"/>. <see cref="Ascent"/> and <see cref="Descent"/> bound it vertically.
/// </summary>
public sealed record GlyphRunShape(double X, double Baseline, IReadOnlyList<PlacedGlyph> Glyphs, double Ascent, double Descent, PatternColor Color, double Opacity = 1)
    : PatternShape(Color)
{
    internal override double Top => Baseline - Ascent - 2;

    internal override double Bottom => Baseline + Descent + 2;
}

public enum RampKind
{
    /// <summary>Red, yellow, green, cyan, blue, magenta and back to red.</summary>
    Hue,

    /// <summary>Black to white.</summary>
    Grey,
}

/// <summary>A rectangle filled with a colour ramp from its left to its right edge (top to bottom when <see cref="Vertical"/>), at a brightness level 0..1.</summary>
public sealed record RampShape(PixelRect Rect, RampKind Kind, bool Vertical, double Level) : PatternShape(PatternColor.Black)
{
    internal override double Top => Rect.Y;

    internal override double Bottom => Rect.Bottom;
}

/// <summary>Everything needed to render a pattern: canvas size, background, shapes in drawing order and the areas.</summary>
public sealed record PatternScene(int Width, int Height, PatternColor Background, IReadOnlyList<PatternShape> Shapes, IReadOnlyList<PatternArea> Areas)
{
    public const int MinSide = 16;
    public const int MaxSide = 16384;

    /// <summary>The background is fully transparent (alpha 0) instead of <see cref="Background"/>; the PNG then has an alpha channel.</summary>
    public bool Transparent { get; init; }
}
