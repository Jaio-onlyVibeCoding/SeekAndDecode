using System.Globalization;

namespace SeekAndDecode.Core.Pixelmap;

/// <summary>An opaque 8-bit RGB colour of a pattern (spec/55: the export is 8-bit RGB).</summary>
public readonly record struct PatternColor(byte R, byte G, byte B)
{
    public static readonly PatternColor Black = new(0, 0, 0);
    public static readonly PatternColor White = new(255, 255, 255);

    /// <summary>"#RRGGBB" in upper case.</summary>
    public string ToHex() => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    public override string ToString() => ToHex();

    /// <summary>Reads "#RRGGBB" or "RRGGBB" (any case). False for anything else, never an exception.</summary>
    public static bool TryParse(string? text, out PatternColor color)
    {
        color = default;
        if (text is null)
        {
            return false;
        }

        var s = text.Trim();
        if (s.StartsWith('#'))
        {
            s = s[1..];
        }

        if (s.Length != 6 || !uint.TryParse(s, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var value))
        {
            return false;
        }

        color = new PatternColor((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <summary>The colour of "#RRGGBB", or <paramref name="fallback"/> when the text is not one.</summary>
    public static PatternColor ParseOr(string? text, PatternColor fallback) => TryParse(text, out var c) ? c : fallback;

    /// <summary>Relative luminance (WCAG), 0..1.</summary>
    public double Luminance => 0.2126 * Linear(R) + 0.7152 * Linear(G) + 0.0722 * Linear(B);

    /// <summary>Black or white, whichever reads better on this colour.</summary>
    public PatternColor Contrasting => (Luminance + 0.05) / 0.05 >= 1.05 / (Luminance + 0.05) ? Black : White;

    /// <summary>The colour as one little-endian RGBA word (R in the lowest byte), alpha 255.</summary>
    internal uint Rgba => R | ((uint)G << 8) | ((uint)B << 16) | 0xFF000000u;

    /// <summary>A colour from hue (0..360), saturation and value (0..1).</summary>
    public static PatternColor FromHsv(double hue, double saturation, double value)
    {
        var h = ((hue % 360) + 360) % 360 / 60.0;
        var c = value * saturation;
        var x = c * (1 - Math.Abs(h % 2 - 1));
        var m = value - c;
        var (r, g, b) = (int)h switch
        {
            0 => (c, x, 0.0),
            1 => (x, c, 0.0),
            2 => (0.0, c, x),
            3 => (0.0, x, c),
            4 => (x, 0.0, c),
            _ => (c, 0.0, x),
        };
        return new PatternColor(ToByte(r + m), ToByte(g + m), ToByte(b + m));
    }

    private static byte ToByte(double v) => (byte)Math.Clamp((int)Math.Round(v * 255), 0, 255);

    private static double Linear(byte channel)
    {
        var c = channel / 255.0;
        return c <= 0.03928 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);
    }
}
