using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>Settings > Highlight rules (spec/40) and Settings > Filename alerts (spec/45).</summary>
public class MediaSettingsTests
{
    private static void Pump() => Dispatcher.UIThread.RunJobs();

    private static TestHost Open(Func<AppSettings, AppSettings>? saved = null)
    {
        var host = new TestHost(savedSettings: saved);
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        host.Settle();
        return host;
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().FirstOrDefault(c => c.Name == name)
        ?? throw new InvalidOperationException($"{typeof(T).Name} '{name}' not found");

    // Colour picker

    [AvaloniaFact]
    public void Picker_numbers_sliders_and_hex_stay_in_step_and_report_changes()
    {
        var reported = new List<string>();
        var picker = new RgbPickerViewModel("#102030", reported.Add);
        Assert.Equal([16d, 32d, 48d], picker.Channels.Select(c => c.Value));
        Assert.Equal("#102030", picker.Hex);
        Assert.Empty(reported);

        picker.Channels[0].Value = 255;
        Assert.Equal("#FF2030", picker.Hex);
        Assert.Equal(255m, picker.Channels[0].BoxValue);
        Assert.Equal(["#FF2030"], reported);

        picker.Channels[1].BoxValue = 300; // clamped to 0-255
        Assert.Equal("#FFFF30", picker.Hex);

        picker.Hex = "#000080";
        Assert.Equal([0d, 0d, 128d], picker.Channels.Select(c => c.Value));
        Assert.Equal(Color.Parse("#000080"), ((ISolidColorBrush)picker.Preview).Color);
        Assert.Equal("#000080", reported[^1]);
    }

    [AvaloniaFact]
    public void Picker_bad_hex_shows_an_error_and_keeps_the_colour()
    {
        var reported = new List<string>();
        var picker = new RgbPickerViewModel("#102030", reported.Add);
        picker.Hex = "nope";
        Assert.NotEqual("", picker.HexError);
        Assert.Equal("#102030", picker.Color);
        Assert.Empty(reported);
        picker.Hex = "#102031";
        Assert.Equal("", picker.HexError);
    }

    [AvaloniaFact]
    public void Picker_empty_number_box_changes_nothing()
    {
        var picker = new RgbPickerViewModel("#102030", _ => { });
        picker.Channels[0].BoxValue = null;
        Assert.Equal("#102030", picker.Color);
    }

    [AvaloniaTheory]
    [InlineData("#FFB020", false)]
    [InlineData("#FFFFFF", false)]
    [InlineData("#4FC3F7", false)]
    [InlineData("#202020", true)]
    [InlineData("#000080", true)]
    public void Picker_warns_about_poor_contrast(string color, bool warns)
    {
        var picker = new RgbPickerViewModel(color, _ => { });
        Assert.Equal(warns, picker.ContrastWarning.Length > 0);
    }

    // Highlight rules

    [AvaloniaFact]
    public void Rule_added_in_settings_colours_the_list_at_once_and_is_saved()
    {
        var host = Open();
        var rules = host.ViewModel.Settings.HighlightRules;
        host.Lister.File(@"D:\M\a.mov", 10);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        Assert.True(Find<TextBlock>(host, "NoHighlightRules").IsVisible);

        rules.AddRuleCommand.Execute(null);
        var rule = rules.Rules[0];
        rule.Value = "HAP Q";
        rule.Colors.SelectCommand.Execute(rule.Colors.Choices.First(c => c.Name == "Magenta"));
        Pump();

        Assert.False(rules.Rules.Count == 0);
        var saved = Assert.Single(host.Settings.Current.Highlight.Rules);
        Assert.Equal(new HighlightRule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "", "#FF66CC"), saved);
        var row = host.ViewModel.Files.Rows.First(r => r.IsFile);
        Assert.Equal("#FF66CC", row.CellFor(ListColumn.VideoCodec).Color);

        rules.RemoveRuleCommand.Execute(rule);
        Pump();
        Assert.Empty(host.Settings.Current.Highlight.Rules);
        Assert.Null(row.CellFor(ListColumn.VideoCodec).Color);
    }

    [AvaloniaFact]
    public void Rule_operators_follow_the_field_and_the_value_boxes_too()
    {
        var host = Open();
        var rules = host.ViewModel.Settings.HighlightRules;
        rules.AddRuleCommand.Execute(null);
        var rule = rules.Rules[0];

        rule.SelectedField = HighlightRuleViewModel.FieldChoices.First(c => c.Value == MediaField.Width);
        Assert.Equal([FilterOperator.AtLeast, FilterOperator.AtMost, FilterOperator.Between, FilterOperator.Is, FilterOperator.IsNot], rule.OperatorChoices.Select(c => c.Value));
        rule.SelectedOperator = rule.OperatorChoices.First(c => c.Value == FilterOperator.Between);
        Assert.True(rule.ShowValue2);
        rule.Value = "wide";
        Assert.Contains("wide", rule.ValueError, StringComparison.Ordinal);
        rule.Value = "1920";
        Assert.Equal("", rule.ValueError);

        rule.SelectedField = HighlightRuleViewModel.FieldChoices.First(c => c.Value == MediaField.AlphaChannel);
        Assert.Equal([FilterOperator.Yes, FilterOperator.No], rule.OperatorChoices.Select(c => c.Value));
        Assert.False(rule.ShowValue);

        Assert.DoesNotContain(HighlightRuleViewModel.FieldChoices, c => c.Value is MediaField.HasAudio or MediaField.AudioChannels);
        Assert.Equal(16, HighlightRuleViewModel.FieldChoices.Count);
        Assert.Contains(HighlightRuleViewModel.FieldChoices, c => c.Value == MediaField.Type);
    }

    [AvaloniaFact]
    public void Rules_can_be_reordered_and_the_first_match_wins()
    {
        var host = Open();
        var rules = host.ViewModel.Settings.HighlightRules;
        host.Lister.File(@"D:\M\a.mov", 10);
        host.Import(@"D:\M");
        host.SettleAnalysis();

        rules.AddRuleCommand.Execute(null);
        rules.AddRuleCommand.Execute(null);
        rules.Rules[0].Value = "HAP Q";
        rules.Rules[0].Colors.SelectCommand.Execute(rules.Rules[0].Colors.Choices.First(c => c.Name == "Orange"));
        rules.Rules[1].SelectedOperator = rules.Rules[1].OperatorChoices.First(c => c.Value == FilterOperator.IsNot);
        rules.Rules[1].Value = "H.264";
        rules.Rules[1].Colors.SelectCommand.Execute(rules.Rules[1].Colors.Choices.First(c => c.Name == "Green"));
        Pump();

        var row = host.ViewModel.Files.Rows.First(r => r.IsFile);
        Assert.Equal("#FF9933", row.CellFor(ListColumn.VideoCodec).Color);
        Assert.False(rules.Rules[0].CanMoveUp);
        Assert.True(rules.Rules[0].CanMoveDown);
        Assert.True(rules.Rules[1].CanMoveUp);
        Assert.False(rules.Rules[1].CanMoveDown);

        rules.MoveRuleDownCommand.Execute(rules.Rules[0]);
        Pump();
        Assert.Equal("#66E04C", row.CellFor(ListColumn.VideoCodec).Color);
        Assert.Equal("#66E04C", host.Settings.Current.Highlight.Rules[0].Color);
        Assert.True(rules.Rules[1].CanMoveUp);
        Assert.False(rules.Rules[1].CanMoveDown);
    }

    [AvaloniaFact]
    public void Colour_picker_of_a_rule_opens_inside_the_rule()
    {
        var host = Open();
        var rules = host.ViewModel.Settings.HighlightRules;
        rules.AddRuleCommand.Execute(null);
        Pump();
        host.Window.UpdateLayout();
        var rule = rules.Rules[0];
        var swatches = host.Window.GetVisualDescendants().OfType<ItemsControl>().First(c => ReferenceEquals(c.ItemsSource, rule.Colors.Choices));
        Assert.False(swatches.IsVisible);
        Assert.Equal(HighlightSettings.DefaultColor, rule.Colors.Selected?.Hex);
        rule.Colors.IsOpen = true;
        Pump();
        host.Window.UpdateLayout();
        Assert.True(swatches.IsVisible);
        Assert.Equal(HighlightSettings.Colors.Count, swatches.GetVisualDescendants().OfType<Button>().Count());

        // There is no custom colour: a choice closes the swatches and is the colour of the rule
        rule.Colors.SelectCommand.Execute(rule.Colors.Choices.First(c => c.Name == "Yellow"));
        Pump();
        Assert.False(swatches.IsVisible);
        Assert.Equal("#FFEB3B", host.Settings.Current.Highlight.Rules[0].Color);
        Assert.True(rule.Colors.Choices.First(c => c.Name == "Yellow").IsSelected);
        Assert.Single(rule.Colors.Choices, c => c.IsSelected);
    }

    [AvaloniaFact]
    public void Saved_rules_load_at_start_and_reset_to_defaults_clears_them()
    {
        var saved = new HighlightRule(MediaField.FrameRate, FilterOperator.Is, "25", "", "#FF9933");
        var host = Open(s => s with { Highlight = new HighlightSettings { Rules = new([saved]) } });
        var rules = host.ViewModel.Settings.HighlightRules;
        Assert.Equal(saved, Assert.Single(rules.Rules).ToRule());

        host.ViewModel.Settings.AskResetCommand.Execute(null);
        host.ViewModel.Settings.ConfirmResetCommand.Execute(null);
        Pump();
        Assert.Empty(rules.Rules);
        Assert.Empty(host.Settings.Current.Highlight.Rules);
    }

    // Filename alerts

    [AvaloniaFact]
    public void Switching_a_criterion_updates_the_rows_live_and_is_saved()
    {
        var host = Open();
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        host.Lister.File(@"D:\M\my clip.mp4", 10);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        Assert.True(files.Rows.First(r => r.IsFile).HasAlerts);
        Assert.Equal("1 file with name alerts", files.AlertCounterText);

        alerts.CheckSpaces = false;
        Pump();

        Assert.False(host.Settings.Current.FilenameAlerts.CheckSpaces);
        Assert.False(files.Rows.First(r => r.IsFile).HasAlerts);
        Assert.Equal("", files.AlertCounterText);
        Assert.Equal("", files.Rows.First(r => r.IsFile).CellFor(ListColumn.NameAlerts).Text);

        alerts.CheckSpaces = true;
        Pump();
        Assert.True(files.Rows.First(r => r.IsFile).HasAlerts);
        Assert.Equal("space", files.Rows.First(r => r.IsFile).CellFor(ListColumn.NameAlerts).Text);
    }

    [AvaloniaFact]
    public void Allowed_symbols_change_what_is_flagged_and_reset_brings_them_back()
    {
        var host = Open();
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        host.Lister.File(@"D:\M\a&b.mp4", 10);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        Assert.True(files.Rows.First(r => r.IsFile).HasAlerts);

        alerts.AllowedSymbols = ". - _ &";
        Pump();
        Assert.Equal(".-_&", host.Settings.Current.FilenameAlerts.AllowedSymbols);
        Assert.False(files.Rows.First(r => r.IsFile).HasAlerts);

        alerts.ResetAllowedSymbolsCommand.Execute(null);
        Pump();
        Assert.Equal(FilenameAlertRules.DefaultAllowedSymbols, host.Settings.Current.FilenameAlerts.AllowedSymbols);
        Assert.True(files.Rows.First(r => r.IsFile).HasAlerts);
    }

    [AvaloniaFact]
    public void Extra_criteria_are_saved_and_applied()
    {
        var host = Open();
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        alerts.CheckMaxNameLength = true;
        alerts.MaxNameLength = 8;
        alerts.CheckMaxPathLength = true;
        alerts.MaxPathLength = 100;
        alerts.ExtraForbiddenCharacters = "x";
        alerts.CheckFolderNames = true;
        Pump();
        var rules = host.Settings.Current.FilenameAlerts;
        Assert.True(rules.CheckMaxNameLength);
        Assert.Equal(8, rules.MaxNameLength);
        Assert.True(rules.CheckMaxPathLength);
        Assert.Equal(100, rules.MaxPathLength);
        Assert.Equal("x", rules.ExtraForbiddenCharacters);
        Assert.True(rules.CheckFolderNames);

        alerts.TestName = "longer_than_eight.mp4";
        Assert.True(alerts.TestHasAlerts);
        alerts.MaxNameLength = null; // an empty box keeps the last number
        Assert.Equal(8, host.Settings.Current.FilenameAlerts.MaxNameLength);
    }

    [AvaloniaFact]
    public void Invalid_pattern_shows_an_error_and_is_not_applied()
    {
        var host = Open();
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        alerts.CustomPattern = "take[0-9]+";
        Pump();
        Assert.Equal("take[0-9]+", host.Settings.Current.FilenameAlerts.CustomPattern);
        Assert.Equal("", alerts.CustomPatternError);

        alerts.CustomPattern = "take[0-9";
        Pump();
        Assert.NotEqual("", alerts.CustomPatternError);
        Assert.Equal("take[0-9]+", host.Settings.Current.FilenameAlerts.CustomPattern);
        Assert.True(Find<TextBlock>(host, "CustomPatternErrorText").IsVisible);

        alerts.TestName = "take12.mp4";
        Assert.True(alerts.TestHasAlerts);
    }

    [AvaloniaTheory]
    [InlineData("clean_name.mp4", false, "No alerts")]
    [InlineData("my clip.mp4", true, "space")]
    [InlineData("caf\u00e9.mp4", true, "accent")]
    [InlineData("a&b.mp4", true, "&")]
    public void Test_a_name_answers_at_once(string name, bool flagged, string expected)
    {
        var host = Open();
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        alerts.TestName = name;
        Pump();
        Assert.Equal(flagged, alerts.TestHasAlerts);
        Assert.Contains(expected, alerts.TestResult, StringComparison.OrdinalIgnoreCase);
        Assert.True(Find<TextBlock>(host, "TestResultText").IsVisible);
    }

    [AvaloniaFact]
    public void Test_a_name_follows_the_criteria()
    {
        var alerts = Open().ViewModel.Settings.FilenameAlerts;
        alerts.TestName = "my clip.mp4";
        Assert.True(alerts.TestHasAlerts);
        alerts.CheckSpaces = false;
        Assert.False(alerts.TestHasAlerts);
    }

    [AvaloniaFact]
    public void Alert_colour_goes_to_the_list()
    {
        var host = Open();
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        alerts.AlertColorPicker.Hex = "#00FFAA";
        Pump();
        Assert.Equal("#00FFAA", host.Settings.Current.FilenameAlerts.AlertColor);
        Assert.Equal(Color.Parse("#00FFAA"), ((ISolidColorBrush)host.ViewModel.Files.AlertBrush).Color);
    }

    [AvaloniaFact]
    public void Master_switch_is_shared_with_the_toolbar()
    {
        var host = Open();
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        host.ViewModel.Files.AlertsEnabled = false;
        Pump();
        Assert.False(alerts.Enabled);

        alerts.Enabled = true;
        Pump();
        Assert.True(host.ViewModel.Files.AlertsEnabled);
    }

    [AvaloniaFact]
    public void Reset_of_the_section_restores_only_this_section()
    {
        var saved = new HighlightRule(MediaField.FrameRate, FilterOperator.Is, "25", "", "#FF9933");
        var host = Open(s => s with { Highlight = new HighlightSettings { Rules = new([saved]) } });
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        alerts.CheckSpaces = false;
        alerts.AllowedSymbols = "&";
        alerts.AlertColorPicker.Hex = "#00FFAA";
        Pump();

        alerts.ResetSectionCommand.Execute(null);
        Pump();

        Assert.Equal(FilenameAlertRules.Defaults, host.Settings.Current.FilenameAlerts);
        Assert.True(alerts.CheckSpaces);
        Assert.Equal(FilenameAlertRules.DefaultAllowedSymbols, alerts.AllowedSymbols);
        Assert.Equal(FilenameAlertRules.DefaultAlertColor, alerts.AlertColorPicker.Hex);
        Assert.Single(host.Settings.Current.Highlight.Rules);
    }

    [AvaloniaFact]
    public void Alert_settings_survive_a_restart_through_the_settings_file()
    {
        var custom = new FilenameAlertRules { CheckSpaces = false, AllowedSymbols = "&", CheckMaxNameLength = true, MaxNameLength = 50, CustomPattern = "x+", AlertColor = "#00FFAA", CheckFolderNames = true };
        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(AppSettings.Defaults with { FilenameAlerts = custom })).Settings!;
        Assert.Equal(custom, decoded.FilenameAlerts);

        var host = Open(s => s with { FilenameAlerts = custom });
        var alerts = host.ViewModel.Settings.FilenameAlerts;
        Assert.False(alerts.CheckSpaces);
        Assert.Equal("&", alerts.AllowedSymbols);
        Assert.Equal(50m, alerts.MaxNameLength);
        Assert.Equal("x+", alerts.CustomPattern);
        Assert.Equal("#00FFAA", alerts.AlertColorPicker.Hex);
        Assert.True(alerts.CheckFolderNames);
    }

    [AvaloniaFact]
    public void Collapse_all_includes_the_new_sections()
    {
        var host = Open();
        var settings = host.ViewModel.Settings;
        settings.ToggleAllSectionsCommand.Execute(null);
        Pump();
        Assert.False(settings.IsHighlightRulesExpanded);
        Assert.False(settings.IsFilenameAlertsExpanded);
        Assert.Contains("highlight-rules", host.Settings.Current.Ui.CollapsedSettingsSections);
        Assert.Contains("filename-alerts", host.Settings.Current.Ui.CollapsedSettingsSections);
    }

    [AvaloniaFact]
    public void A_long_list_is_checked_off_the_ui_thread_and_ends_up_updated()
    {
        var host = new TestHost();
        host.Window.Show();
        Pump();
        for (var i = 0; i < 6000; i++)
        {
            host.Lister.File($@"D:\Big\clip {i:D5}.mp4", 1000);
        }

        host.Import(@"D:\Big");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        Assert.Equal(6000, files.List.AlertFileCount);

        var done = false;
        files.RulesCheckCompleted += (_, _) => done = true;
        var watch = System.Diagnostics.Stopwatch.StartNew();
        host.Settings.Update(s => s with { FilenameAlerts = s.FilenameAlerts with { CheckSpaces = false } });
        watch.Stop();
        TestHost.RunUntil(() => done);

        Assert.Equal(0, files.List.AlertFileCount);
        Assert.False(files.Rows.First(r => r.IsFile).HasAlerts);
        Assert.True(watch.ElapsedMilliseconds < 2000, $"{watch.ElapsedMilliseconds} ms");
    }

    [AvaloniaFact]
    public void Changing_only_the_alert_colour_on_a_long_list_checks_no_name_again()
    {
        var host = new TestHost();
        host.Window.Show();
        for (var i = 0; i < 6000; i++)
        {
            host.Lister.File($@"D:\Big\clip {i:D5}.mp4", 1000);
        }

        host.Import(@"D:\Big");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        var started = false;
        files.RulesCheckCompleted += (_, _) => started = true;

        host.Settings.Update(s => s with { FilenameAlerts = s.FilenameAlerts with { AlertColor = "#12AB34" } });
        var end = DateTime.UtcNow.AddMilliseconds(400);
        while (DateTime.UtcNow < end)
        {
            Avalonia.Threading.Dispatcher.UIThread.RunJobs();
        }

        Assert.False(started);
        Assert.Equal("#12AB34", files.List.Rules.AlertColor);
        Assert.Equal(6000, files.List.AlertFileCount);
        Assert.Equal(Avalonia.Media.Color.Parse("#12AB34"), ((Avalonia.Media.ISolidColorBrush)files.AlertBrush).Color);
    }
}
