using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>spec/20: Settings sections open and close with an arrow; Storage and Reset are always open; the state is remembered.</summary>
public class SettingsSectionsTests
{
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

    private static ToggleButton Header(Expander section) =>
        section.GetVisualDescendants().OfType<ToggleButton>().Single(t => t.Name == "SectionHeader");

    [AvaloniaFact]
    public async Task Clicking_a_section_heading_collapses_it_and_the_state_is_saved()
    {
        var host = OpenSettings();
        var network = Find<Expander>(host, "NetworkSharesSection");
        Assert.True(network.IsExpanded);
        Assert.True(Find<TextBox>(host, "NetworkServerBox").IsEffectivelyVisible);

        Header(network).IsChecked = false;
        Dispatcher.UIThread.RunJobs();

        Assert.False(network.IsExpanded);
        Assert.False(Find<TextBox>(host, "NetworkServerBox").IsEffectivelyVisible);
        Assert.Equal(["network-shares"], host.Settings.Current.Ui.CollapsedSettingsSections);
        Assert.True(Find<Expander>(host, "AppearanceSection").IsExpanded);
        await host.Settings.FlushAsync();
        Assert.Contains("network-shares", host.FileSystem.Read(TestHost.Location.SettingsFile)!, StringComparison.Ordinal);

        Header(network).IsChecked = true;
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<TextBox>(host, "NetworkServerBox").IsEffectivelyVisible);
        Assert.Empty(host.Settings.Current.Ui.CollapsedSettingsSections);
    }

    [AvaloniaFact]
    public void Collapsed_sections_stay_collapsed_at_the_next_start_and_storage_and_reset_have_no_arrow()
    {
        var host = OpenSettings(s => s with { Ui = s.Ui with { CollapsedSettingsSections = new(["appearance"]) } });

        Assert.False(Find<Expander>(host, "AppearanceSection").IsExpanded);
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<RadioButton>(), r => r.Name == "ThemeAccentOption" && r.IsEffectivelyVisible);
        Assert.True(Find<Expander>(host, "NetworkSharesSection").IsExpanded);
        Assert.Equal(["AppearanceSection", "FilenameAlertsSection", "FilterFieldsSection", "HighlightRulesSection", "NetworkSharesSection", "NotificationsSection", "PlayersSection", "SlideshowSection", "VersioningSection"], host.Window.GetVisualDescendants().OfType<Expander>().Select(e => e.Name).Order(StringComparer.Ordinal));
        Assert.True(Find<Button>(host, "ResetButton").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Collapse_all_and_expand_all_with_one_button()
    {
        var host = OpenSettings();
        var button = Find<Button>(host, "ToggleAllSectionsButton");
        Assert.Equal("Collapse all", button.Content);

        button.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.False(Find<Expander>(host, "NetworkSharesSection").IsExpanded);
        Assert.False(Find<Expander>(host, "AppearanceSection").IsExpanded);
        Assert.Equal("Expand all", button.Content);
        Assert.True(Find<Border>(host, "StorageCard").IsEffectivelyVisible);
        Assert.True(Find<Button>(host, "ResetButton").IsEffectivelyVisible);

        Header(Find<Expander>(host, "AppearanceSection")).IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Collapse all", button.Content);

        button.Command.Execute(null);
        button.Command.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<Expander>(host, "NetworkSharesSection").IsExpanded);
        Assert.True(Find<Expander>(host, "AppearanceSection").IsExpanded);
        Assert.Empty(host.Settings.Current.Ui.CollapsedSettingsSections);
    }

    [AvaloniaFact]
    public void Storage_comes_first_then_network_shares_appearance_and_reset()
    {
        var host = OpenSettings();
        host.Window.UpdateLayout();
        double Top(Control c) => c.TranslatePoint(default(Avalonia.Point), host.Window)!.Value.Y;

        var storage = Top(Find<Border>(host, "StorageCard"));
        var network = Top(Find<Expander>(host, "NetworkSharesSection"));
        var appearance = Top(Find<Expander>(host, "AppearanceSection"));
        var reset = Top(Find<Button>(host, "ResetButton"));

        Assert.True(storage < network && network < appearance && appearance < reset, $"{storage} {network} {appearance} {reset}");
    }


    [AvaloniaFact]
    public void Storage_highlight_follows_the_theme_colour()
    {
        var host = OpenSettings();
        var card = Find<Border>(host, "StorageCard");
        static Color ColorOf(IBrush? brush) => Assert.IsType<SolidColorBrush>(brush).Color;

        Assert.Equal(Color.FromRgb(0xB7, 0x41, 0x0E), ColorOf(card.BorderBrush)); // TestHost fake Windows accent

        host.Accent.Set(new SeekAndDecode.Core.Theme.Rgb(0x00, 0x78, 0xD4));
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Color.FromRgb(0x00, 0x78, 0xD4), ColorOf(card.BorderBrush));

        host.ViewModel.Settings.IsCustomTheme = true;
        host.ViewModel.Settings.CustomHex = "#2E6B3F";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Color.FromRgb(0x2E, 0x6B, 0x3F), ColorOf(card.BorderBrush));
        Assert.Equal(Color.FromRgb(0x2E, 0x6B, 0x3F), ColorOf(Find<Avalonia.Controls.Shapes.Path>(host, "StorageIcon").Stroke));
    }
    [AvaloniaFact]
    public void Collapse_all_button_sits_on_the_left_edge_of_the_sections()
    {
        var host = OpenSettings();
        host.Window.UpdateLayout();
        double Left(Control c) => c.TranslatePoint(default(Avalonia.Point), host.Window)!.Value.X;

        Assert.Equal(Left(Find<Border>(host, "StorageCard")), Left(Find<Button>(host, "ToggleAllSectionsButton")), 1);
    }

    [AvaloniaFact]
    public void Network_share_boxes_explain_the_server_and_user_name_forms()
    {
        var host = OpenSettings();
        var server = Find<TextBox>(host, "NetworkServerBox");
        var user = Find<TextBox>(host, "NetworkUserBox");

        Assert.Contains("computer name", server.PlaceholderText, StringComparison.Ordinal);
        var serverTip = Assert.IsType<string>(ToolTip.GetTip(server));
        Assert.Contains("10.0.10.100 and OFFICE-PC count as two different servers", serverTip, StringComparison.Ordinal);

        Assert.Contains(@"OFFICE-PC\user", user.PlaceholderText, StringComparison.Ordinal);
        var userTip = Assert.IsType<string>(ToolTip.GetTip(user));
        Assert.Contains(@"COMPUTER\user", userTip, StringComparison.Ordinal);
        Assert.Contains("Microsoft account", userTip, StringComparison.Ordinal);
        Assert.Contains(@"DOMAIN\user", userTip, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Reset_to_defaults_opens_every_section()
    {
        var host = OpenSettings(s => s with { Ui = s.Ui with { CollapsedSettingsSections = new(["appearance", "network-shares"]) } });
        var settings = host.ViewModel.Settings;

        settings.AskResetCommand.Execute(null);
        settings.ConfirmResetCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(Find<Expander>(host, "AppearanceSection").IsExpanded);
        Assert.True(Find<Expander>(host, "NetworkSharesSection").IsExpanded);
    }

    [AvaloniaFact]
    public void The_menu_at_the_right_opens_a_collapsed_section_and_brings_it_to_the_top()
    {
        var host = OpenSettings(s => s with { Ui = s.Ui with { CollapsedSettingsSections = new(["filename-alerts"]) } });
        var scroller = Find<ScrollViewer>(host, "SettingsScroller");
        var section = Find<Expander>(host, "FilenameAlertsSection");
        Assert.False(section.IsExpanded);
        var jump = Find<StackPanel>(host, "SectionMenu").Children.OfType<Button>().Single(b => (string?)b.Content == "Filename alerts");

        jump.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        host.Settle();

        Assert.True(section.IsExpanded);
        Assert.DoesNotContain("filename-alerts", host.Settings.Current.Ui.CollapsedSettingsSections);
        Assert.True(scroller.Offset.Y > 0);
        var top = Find<Border>(host, "FilenameAlertsCard").TranslatePoint(default, scroller)!.Value.Y;
        Assert.InRange(top, 0, 40);
    }

    [AvaloniaFact]
    public void The_menu_at_the_right_lists_every_section_and_each_one_exists()
    {
        var host = OpenSettings();
        var buttons = Find<StackPanel>(host, "SectionMenu").Children.OfType<Button>().ToList();
        // Order chosen by the user (decision M6-7); the cards on the page follow the same order
        string[] order = ["Storage", "Highlight rules", "Filename alerts", "Filter fields", "Versioning", "Slideshow", "Network shares", "Players and MediaInfo", "Notifications", "Appearance", "Reset"];
        Assert.Equal(order, buttons.Select(b => (string?)b.Content));
        var cards = ((StackPanel)Find<Border>(host, "StorageCard").Parent!).Children.OfType<Border>().Where(c => c.Name?.EndsWith("Card", StringComparison.Ordinal) == true).Select(c => c.Name);
        Assert.Equal(buttons.Select(b => (string)b.Tag!), cards);
        Assert.All(buttons, b => Find<Border>(host, (string)b.Tag!));
    }

    [AvaloniaFact]
    public void Back_on_the_page_the_same_place_shows()
    {
        var host = OpenSettings();
        var scroller = Find<ScrollViewer>(host, "SettingsScroller");
        scroller.Offset = new Avalonia.Vector(0, 600);
        host.Settle();

        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Files);
        host.Settle();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        host.Settle();

        Assert.Equal(600, Find<ScrollViewer>(host, "SettingsScroller").Offset.Y, 1);
        Assert.Equal(600, host.ViewModel.Settings.ScrollOffset, 1);
    }
}
