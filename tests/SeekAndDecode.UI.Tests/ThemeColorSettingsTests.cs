using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.VisualTree;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.UI.Tests;

/// <summary>spec/25: Settings > Appearance > Theme colour, applied live to the sidebar artwork.</summary>
public class ThemeColorSettingsTests
{
    private static readonly Rgb SteelBlue = new(0x46, 0x82, 0xB4);

    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"{typeof(T).Name} '{name}' not found");

    private static TestHost OpenSettings(Func<AppSettings, AppSettings>? savedSettings = null)
    {
        var host = new TestHost(savedSettings: savedSettings);
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        host.Settle();
        return host;
    }

    private static int RendersWithColour(TestHost host, Rgb color) =>
        host.Log.Entries.Count(e => e.Level == LogLevel.Info && e.Message.Contains($"colour {color.ToHex()}", StringComparison.Ordinal));

    private static Button Swatch(TestHost host, string name) =>
        Find<ItemsControl>(host, "ThemeSwatches").GetVisualDescendants().OfType<Button>()
            .Single(b => Avalonia.Automation.AutomationProperties.GetName(b) == name);

    [AvaloniaFact]
    public void Default_follows_the_Windows_accent_colour_live()
    {
        var host = OpenSettings();

        Assert.True(Find<RadioButton>(host, "ThemeAccentOption").IsChecked);
        Assert.False(Find<ItemsControl>(host, "ThemeSwatches").IsEffectivelyEnabled);
        Assert.False(Find<TextBox>(host, "ThemeHexBox").IsEffectivelyEnabled);
        Assert.Equal(TestHost.ArtColor, host.Colors.Current);

        host.Accent.Set(SteelBlue);
        host.Settle();

        Assert.Equal(SteelBlue, host.Colors.Current);
        Assert.Equal(1, RendersWithColour(host, SteelBlue));
        Assert.Equal(2, host.SidebarTheme.RenderCount);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Palette_has_twelve_colours_and_a_choice_applies_live()
    {
        var host = OpenSettings();
        Find<RadioButton>(host, "ThemeCustomOption").IsChecked = true;
        host.Settle();

        // Custom mode starts from the stored custom colour (rust): same colour as the accent here, so no extra render
        Assert.Equal(ThemeColorMode.Custom, host.Settings.Current.Ui.Theme.Mode);
        Assert.Equal(1, host.SidebarTheme.RenderCount);
        var swatches = Find<ItemsControl>(host, "ThemeSwatches").GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal(12, swatches.Count);
        Assert.All(swatches, s => Assert.True(s.IsEffectivelyEnabled));
        Assert.Contains("selected", Swatch(host, "Rust").Classes);

        var steel = Swatch(host, "Steel blue");
        steel.Command!.Execute(steel.CommandParameter);
        host.Settle();

        Assert.Equal("#4682B4", host.Settings.Current.Ui.Theme.CustomColor);
        Assert.Equal("#4682B4", Find<TextBox>(host, "ThemeHexBox").Text);
        Assert.Contains("selected", steel.Classes);
        Assert.DoesNotContain("selected", Swatch(host, "Rust").Classes);
        Assert.Equal(SteelBlue, host.Colors.Current);
        Assert.Equal(1, RendersWithColour(host, SteelBlue));

        // The Windows accent no longer matters in custom mode
        host.Accent.Set(new Rgb(0x10, 0xA0, 0x10));
        host.Settle();
        Assert.Equal(SteelBlue, host.Colors.Current);
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Hex_field_applies_valid_colours_and_flags_invalid_ones()
    {
        var host = OpenSettings(s => s with { Ui = s.Ui with { Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#B7410E" } } });
        var box = Find<TextBox>(host, "ThemeHexBox");
        var error = Find<TextBlock>(host, "ThemeHexError");
        Assert.False(error.IsVisible);
        var renders = host.SidebarTheme.RenderCount;

        foreach (var invalid in new[] { "#12", "#GGGGGG", "", "red", "#1234567" })
        {
            box.Text = invalid;
            host.Settle();
            Assert.True(error.IsVisible, $"No error for '{invalid}'");
            Assert.Equal("#B7410E", host.Settings.Current.Ui.Theme.CustomColor);
        }

        Assert.Equal(renders, host.SidebarTheme.RenderCount);

        box.Text = "ffff00";
        host.Settle();
        Assert.False(error.IsVisible);
        Assert.Equal("#FFFF00", host.Settings.Current.Ui.Theme.CustomColor);
        Assert.Equal(new Rgb(0xFF, 0xFF, 0x00), host.Colors.Current);
        Assert.Equal(1, RendersWithColour(host, new Rgb(0xFF, 0xFF, 0x00)));
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Switching_back_to_the_accent_keeps_the_custom_colour_for_later()
    {
        var host = OpenSettings(s => s with { Ui = s.Ui with { Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#4682B4" } } });
        Assert.Equal(SteelBlue, host.Colors.Current);

        Find<RadioButton>(host, "ThemeAccentOption").IsChecked = true;
        host.Settle();

        Assert.Equal(ThemeColorMode.WindowsAccent, host.Settings.Current.Ui.Theme.Mode);
        Assert.Equal("#4682B4", host.Settings.Current.Ui.Theme.CustomColor);
        Assert.Equal(TestHost.ArtColor, host.Colors.Current);
        Assert.Equal(1, RendersWithColour(host, TestHost.ArtColor));
        host.Window.Close();
    }

    [AvaloniaFact]
    public void Reset_to_defaults_restores_the_accent_colour()
    {
        var host = OpenSettings(s => s with { Ui = s.Ui with { Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#4682B4" } } });

        host.ViewModel.Settings.ConfirmResetCommand.Execute(null);
        host.Settle();

        Assert.True(Find<RadioButton>(host, "ThemeAccentOption").IsChecked);
        Assert.Equal("#B7410E", Find<TextBox>(host, "ThemeHexBox").Text);
        Assert.Equal(TestHost.ArtColor, host.Colors.Current);
        host.Window.Close();
    }

    private static Avalonia.Media.Color AppBrush(string key) =>
        ((Avalonia.Media.ISolidColorBrush)Avalonia.Application.Current!.FindResource(key)!).Color;

    [AvaloniaFact]
    public void Controls_follow_the_theme_colour_adapted_for_readability()
    {
        var host = OpenSettings(s => s with { Ui = s.Ui with { Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#4682B4" } } });
        var steel = UiAccent.Derive(SteelBlue);
        Assert.Equal(SeekAndDecode.App.Theme.AccentPalette.ToColor(steel.Accent), AppBrush("SadAccentBrush"));
        Assert.Equal(SeekAndDecode.App.Theme.AccentPalette.ToColor(steel.Selected), AppBrush("SadSelectedBrush"));
        Assert.Equal(SeekAndDecode.App.Theme.AccentPalette.ToColor(steel.OnAccent), AppBrush("SadOnAccentBrush"));
        var tint = AppBrush("SadSubItemTintBrush"); // sidebar sub-items: a light veil of the theme colour
        Assert.Equal(SeekAndDecode.App.Theme.AccentPalette.SubItemTintAlpha, tint.A);
        Assert.Equal((steel.Accent.R, steel.Accent.G, steel.Accent.B), (tint.R, tint.G, tint.B));

        // A light colour: dark check marks; the change applies live
        host.Settings.Update(s => s with { Ui = s.Ui with { Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#FFFF00" } } });
        host.Settle();
        Assert.Equal(Avalonia.Media.Color.FromRgb(0xFF, 0xFF, 0x00), AppBrush("SadAccentBrush"));
        Assert.Equal(SeekAndDecode.App.Theme.AccentPalette.ToColor(UiAccent.NearBlack), AppBrush("SadOnAccentBrush"));
        Assert.Equal(Avalonia.Media.Color.FromRgb(0xFF, 0xFF, 0x00), host.Window.TryFindResource("SystemAccentColor", host.Window.ActualThemeVariant, out var fluentAccent) ? fluentAccent : null); // Fluent fills
        host.Window.Close();
    }
}
