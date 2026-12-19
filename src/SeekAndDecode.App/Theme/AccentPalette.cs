using Avalonia;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.Themes.Fluent;
using Avalonia.Threading;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.App.Theme;

/// <summary>
/// Puts the theme colour (Settings > Appearance: Windows accent or a custom colour) into the controls (spec/25 "Theme colour in the
/// controls"): check boxes, switches, accent and checked buttons, focus lines, progress bars, selected rows. Colours come from Core
/// <see cref="UiAccent"/>, adapted for readability; they follow every change of the theme colour while the app runs.
/// </summary>
public sealed class AccentPalette : IDisposable
{
    private readonly Application _app;
    private readonly IThemeColorSource _colors;

    private AccentPalette(Application app, IThemeColorSource colors)
    {
        _app = app;
        _colors = colors;
        _colors.Changed += OnChanged;
        Apply();
    }

    /// <summary>Opacity of the theme-colour veil on the sidebar sub-items: a hint of colour, the text stays readable.</summary>
    public const byte SubItemTintAlpha = 0x29;

    /// <summary>The colours in use.</summary>
    public UiAccentColors Current { get; private set; } = UiAccent.Derive(ThemeColors.Fallback);

    /// <summary>Applies the theme colour now and on every change. Dispose to stop following it.</summary>
    public static AccentPalette Attach(Application app, IThemeColorSource colors)
    {
        ArgumentNullException.ThrowIfNull(app);
        ArgumentNullException.ThrowIfNull(colors);
        return new AccentPalette(app, colors);
    }

    public static Color ToColor(Rgb c) => Color.FromRgb(c.R, c.G, c.B);

    public void Dispose() => _colors.Changed -= OnChanged;

    private void OnChanged(object? sender, EventArgs e)
    {
        if (Dispatcher.UIThread.CheckAccess())
        {
            Apply();
        }
        else
        {
            Dispatcher.UIThread.Post(Apply);
        }
    }

    private void Apply()
    {
        Current = UiAccent.Derive(_colors.Current);
        SetBrush("SadAccentBrush", Current.Accent);
        SetBrush("SadOnAccentBrush", Current.OnAccent);
        SetBrush("SadAccentTextBrush", Current.AccentText);
        SetBrush("SadSelectedBrush", Current.Selected);
        SetBrush("SadSelectedHoverBrush", Current.SelectedHover);
        if (_app.Resources.TryGetResource("SadDropHintBrush", null, out var hint) && hint is SolidColorBrush hintBrush)
        {
            hintBrush.Color = Color.FromArgb(0x99, Current.Selected.R, Current.Selected.G, Current.Selected.B);
        }

        if (_app.Resources.TryGetResource("SadSubItemTintBrush", null, out var tint) && tint is SolidColorBrush tintBrush)
        {
            tintBrush.Color = Color.FromArgb(SubItemTintAlpha, Current.Accent.R, Current.Accent.G, Current.Accent.B);
        }

        // Fluent derives its accent fills (check boxes, switches, accent buttons, focus, progress) from the palette's accent
        var fluent = _app.Styles.OfType<FluentTheme>().FirstOrDefault();
        if (fluent?.Palettes.TryGetValue(ThemeVariant.Dark, out var palette) == true && palette is ColorPaletteResources dark)
        {
            dark.Accent = ToColor(Current.Accent);
        }
    }

    /// <summary>The brushes are shared objects: changing their colour updates every control that uses them.</summary>
    private void SetBrush(string key, Rgb color)
    {
        if (_app.Resources.TryGetResource(key, null, out var value) && value is SolidColorBrush brush)
        {
            brush.Color = ToColor(color);
        }
    }
}
