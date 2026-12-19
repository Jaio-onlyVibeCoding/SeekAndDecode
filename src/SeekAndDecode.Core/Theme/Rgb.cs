using System.Globalization;

namespace SeekAndDecode.Core.Theme;

/// <summary>An opaque sRGB colour (8 bits per channel).</summary>
public readonly record struct Rgb(byte R, byte G, byte B)
{
    /// <summary>Parses <c>#RRGGBB</c> (the leading '#' is optional, surrounding spaces are ignored). Anything else is rejected.</summary>
    public static bool TryParseHex(string? text, out Rgb color)
    {
        color = default;
        if (text is null)
        {
            return false;
        }

        var span = text.AsSpan().Trim();
        if (span.StartsWith("#", StringComparison.Ordinal))
        {
            span = span[1..];
        }

        if (span.Length != 6)
        {
            return false;
        }

        foreach (var c in span)
        {
            if (!char.IsAsciiHexDigit(c))
            {
                return false;
            }
        }

        var value = int.Parse(span, NumberStyles.HexNumber, CultureInfo.InvariantCulture);
        color = new Rgb((byte)(value >> 16), (byte)(value >> 8), (byte)value);
        return true;
    }

    /// <summary>Formats as <c>#RRGGBB</c> (upper case).</summary>
    public string ToHex() => string.Create(CultureInfo.InvariantCulture, $"#{R:X2}{G:X2}{B:X2}");

    public override string ToString() => ToHex();
}
