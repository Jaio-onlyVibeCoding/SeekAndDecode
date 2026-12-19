namespace SeekAndDecode.Core.Theme;

/// <summary>The theme-coloured parts of the controls (spec/25 "Theme colour in the controls"), derived from one theme colour.</summary>
/// <param name="Accent">Fills, lines and marks (check boxes, switches, accent buttons, focus, progress): at least 3:1 against the panels.</param>
/// <param name="OnAccent">Text and check marks drawn on <paramref name="Accent"/>: white or near-black, whichever reads better.</param>
/// <param name="AccentText">The theme colour used as text or a thin icon on the dark background: at least 4.5:1.</param>
/// <param name="Selected">Background of a selected row or item: a dark tint of the theme colour, the normal text keeps 7:1 on it.</param>
/// <param name="SelectedHover">Selected row under the pointer: a little more colour, same text contrast.</param>
public sealed record UiAccentColors(Rgb Accent, Rgb OnAccent, Rgb AccentText, Rgb Selected, Rgb SelectedHover);

/// <summary>
/// Derives the control colours from the theme colour (Appearance): the colour is used as it is when it reads well on the dark palette,
/// otherwise its lightness is changed only as much as needed (user 2026-11-03, "adapt for readability").
/// </summary>
public static class UiAccent
{
    /// <summary>Window background of the fixed dark palette.</summary>
    public static readonly Rgb Window = new(0x1E, 0x1F, 0x22);

    /// <summary>Panel background (cards, toolbars) of the fixed dark palette.</summary>
    public static readonly Rgb Panel = new(0x26, 0x28, 0x2C);

    /// <summary>Normal text colour of the fixed dark palette.</summary>
    public static readonly Rgb Text = new(0xEC, 0xED, 0xEF);

    public static readonly Rgb White = new(0xFF, 0xFF, 0xFF);

    public static readonly Rgb NearBlack = new(0x14, 0x15, 0x18);

    /// <summary>WCAG 1.4.11: user interface components and graphics.</summary>
    public const double UiContrast = 3.0;

    /// <summary>Text on a selected row: AAA, the row must stay as readable as the rest of the list.</summary>
    public const double SelectedTextContrast = 7.0;

    public static UiAccentColors Derive(Rgb theme)
    {
        var accent = AtLeastContrast(theme, Panel, UiContrast + 0.05);
        Rgb onAccent;
        if (ColorMath.ContrastRatio(White, accent) >= ColorMath.TextContrastAA + 0.05)
        {
            onAccent = White;
        }
        else if (ColorMath.ContrastRatio(NearBlack, accent) >= ColorMath.TextContrastAA + 0.05)
        {
            onAccent = NearBlack;
        }
        else
        {
            // Mid tones (such as the Windows blue): neither white nor black text reaches 4.5:1 on them. Move the lightness the least:
            // a little darker for white text (only while the colour keeps 3:1 against the panels), or a little lighter for black text.
            var maxForWhite = ((ColorMath.RelativeLuminance(White) + 0.05) / (ColorMath.TextContrastAA + 0.05)) - 0.05;
            var darker = ColorMath.LimitLuminance(accent, maxForWhite);
            var lighter = AtLeastContrast(accent, NearBlack, ColorMath.TextContrastAA + 0.05);
            var darkerOk = ColorMath.ContrastRatio(darker, Panel) >= UiContrast + 0.05
                && ColorMath.ContrastRatio(White, darker) >= ColorMath.TextContrastAA;
            var l = ColorMath.ToHsl(accent).L;
            var useDarker = darkerOk && Math.Abs(ColorMath.ToHsl(darker).L - l) <= Math.Abs(ColorMath.ToHsl(lighter).L - l);
            accent = useDarker ? darker : lighter;
            onAccent = useDarker ? White : NearBlack;
        }
        var accentText = AtLeastContrast(theme, Panel, ColorMath.TextContrastAA + 0.1);

        // The text must keep 7:1 on the selected background: its luminance has an upper limit
        var maxSelected = ((ColorMath.RelativeLuminance(Text) + 0.05) / SelectedTextContrast) - 0.05 - 0.002;
        var selected = ColorMath.LimitLuminance(ColorMath.Blend(accent, 0.38, Window), maxSelected);
        var selectedHover = ColorMath.LimitLuminance(ColorMath.Blend(accent, 0.48, Window), maxSelected);
        return new UiAccentColors(accent, onAccent, accentText, selected, selectedHover);
    }

    /// <summary>
    /// The colour itself when it already has <paramref name="contrast"/> against the dark <paramref name="background"/>, otherwise the
    /// same hue and saturation made just light enough.
    /// </summary>
    public static Rgb AtLeastContrast(Rgb color, Rgb background, double contrast)
    {
        if (ColorMath.ContrastRatio(color, background) >= contrast)
        {
            return color;
        }

        var (h, s, l) = ColorMath.ToHsl(color);
        double lo = l, hi = 1;
        var best = ColorMath.FromHsl(h, s, 1);
        for (var i = 0; i < 24; i++)
        {
            var mid = (lo + hi) / 2;
            var candidate = ColorMath.FromHsl(h, s, mid);
            if (ColorMath.ContrastRatio(candidate, background) >= contrast)
            {
                best = candidate;
                hi = mid;
            }
            else
            {
                lo = mid;
            }
        }

        return best;
    }
}
