namespace SeekAndDecode.Core.Theme;

/// <summary>Colour conversions and WCAG contrast maths (spec/25).</summary>
public static class ColorMath
{
    /// <summary>WCAG AA minimum contrast for normal text.</summary>
    public const double TextContrastAA = 4.5;

    public static double SrgbToLinear(double c) => c <= 0.04045 ? c / 12.92 : Math.Pow((c + 0.055) / 1.055, 2.4);

    public static double LinearToSrgb(double c) => c <= 0.0031308 ? c * 12.92 : (1.055 * Math.Pow(c, 1 / 2.4)) - 0.055;

    /// <summary>WCAG relative luminance (0 = black, 1 = white).</summary>
    public static double RelativeLuminance(Rgb c) =>
        (0.2126 * SrgbToLinear(c.R / 255.0)) + (0.7152 * SrgbToLinear(c.G / 255.0)) + (0.0722 * SrgbToLinear(c.B / 255.0));

    /// <summary>WCAG contrast ratio between two luminances (1..21).</summary>
    public static double ContrastRatio(double luminanceA, double luminanceB)
    {
        var hi = Math.Max(luminanceA, luminanceB);
        var lo = Math.Min(luminanceA, luminanceB);
        return (hi + 0.05) / (lo + 0.05);
    }

    public static double ContrastRatio(Rgb a, Rgb b) => ContrastRatio(RelativeLuminance(a), RelativeLuminance(b));

    /// <summary>Source-over blend in sRGB space (what the renderer does): <paramref name="top"/> with <paramref name="alpha"/> over <paramref name="bottom"/>.</summary>
    public static Rgb Blend(Rgb top, double alpha, Rgb bottom)
    {
        alpha = Math.Clamp(alpha, 0, 1);
        return new Rgb(Mix(bottom.R, top.R, alpha), Mix(bottom.G, top.G, alpha), Mix(bottom.B, top.B, alpha));
    }

    /// <summary>Linear interpolation in sRGB space (t = 0 gives <paramref name="a"/>).</summary>
    public static Rgb Lerp(Rgb a, Rgb b, double t) => Blend(b, t, a);

    /// <summary>Converts to hue (0..360), saturation and lightness (0..1).</summary>
    public static (double H, double S, double L) ToHsl(Rgb c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var l = (max + min) / 2;
        var d = max - min;
        if (d < 1e-9)
        {
            return (0, 0, l);
        }

        var s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
        double h;
        if (max == r)
        {
            h = ((g - b) / d) + (g < b ? 6 : 0);
        }
        else if (max == g)
        {
            h = ((b - r) / d) + 2;
        }
        else
        {
            h = ((r - g) / d) + 4;
        }

        return (h * 60, s, l);
    }

    public static Rgb FromHsl(double h, double s, double l)
    {
        h = ((h % 360) + 360) % 360 / 360;
        s = Math.Clamp(s, 0, 1);
        l = Math.Clamp(l, 0, 1);
        if (s < 1e-9)
        {
            var v = ToByte(l);
            return new Rgb(v, v, v);
        }

        var q = l < 0.5 ? l * (1 + s) : l + s - (l * s);
        var p = (2 * l) - q;
        return new Rgb(ToByte(HueToChannel(p, q, h + (1.0 / 3))), ToByte(HueToChannel(p, q, h)), ToByte(HueToChannel(p, q, h - (1.0 / 3))));
    }

    /// <summary>
    /// Returns the colour with its HSL lightness lowered (hue and saturation kept) until its luminance is at most <paramref name="maxLuminance"/>.
    /// Colours already below the limit are returned unchanged.
    /// </summary>
    public static Rgb LimitLuminance(Rgb c, double maxLuminance)
    {
        if (RelativeLuminance(c) <= maxLuminance)
        {
            return c;
        }

        var (h, s, l) = ToHsl(c);
        return ToneAtLuminance(h, s, maxLuminance, l);
    }

    /// <summary>
    /// The lightest colour of hue <paramref name="h"/> and saturation <paramref name="s"/> (HSL lightness at most <paramref name="maxLightness"/>)
    /// whose luminance does not exceed <paramref name="targetLuminance"/>.
    /// </summary>
    public static Rgb ToneAtLuminance(double h, double s, double targetLuminance, double maxLightness = 1)
    {
        double lo = 0, hi = maxLightness;
        var best = FromHsl(h, s, 0);
        for (var i = 0; i < 24; i++)
        {
            var mid = (lo + hi) / 2;
            var candidate = FromHsl(h, s, mid);
            if (RelativeLuminance(candidate) <= targetLuminance)
            {
                best = candidate;
                lo = mid;
            }
            else
            {
                hi = mid;
            }
        }

        return best;
    }

    private static double HueToChannel(double p, double q, double t)
    {
        if (t < 0)
        {
            t += 1;
        }

        if (t > 1)
        {
            t -= 1;
        }

        if (t < 1.0 / 6)
        {
            return p + ((q - p) * 6 * t);
        }

        if (t < 1.0 / 2)
        {
            return q;
        }

        return t < 2.0 / 3 ? p + ((q - p) * ((2.0 / 3) - t) * 6) : p;
    }

    private static byte Mix(byte a, byte b, double t) => (byte)Math.Clamp(Math.Round(a + ((b - a) * t)), 0, 255);

    private static byte ToByte(double v) => (byte)Math.Clamp(Math.Round(v * 255), 0, 255);
}
