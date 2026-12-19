using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.UI.Tests;

/// <summary>Settings > Highlight rules > Accepted files, the colour of the rows (spec/40) and the "By group" view (spec/30).</summary>
public class AcceptedFilesViewTests
{
    private const string Sky = "#4DD8FF";
    private const string Green = "#66E04C";

    private static void Pump() => Dispatcher.UIThread.RunJobs();

    private static TestHost OpenWithFiles()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\hap.mov", 10);
        host.Lister.File(@"D:\M\other.mov", 10);
        host.Prober.Results[@"D:\M\hap.mov"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "HAP Q", Width = 1920, Height = 1080 };
        host.Prober.Results[@"D:\M\other.mov"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "H.264", Width = 1920, Height = 1080 };
        host.Import(@"D:\M");
        host.SettleAnalysis();
        return host;
    }

    private static FileRowViewModel Row(TestHost host, string name) => host.ViewModel.Files.Rows.First(r => r.Name == name);

    /// <summary>A new group with its first rule on the video codec.</summary>
    private static AcceptedGroupViewModel AddGroup(HighlightRulesViewModel rules, string codec)
    {
        rules.AddGroupCommand.Execute(null);
        var group = rules.Groups[^1];
        group.Rules[0].Value = codec;
        Pump();
        return group;
    }

    private static AcceptedGroup Saved(string name, string codec, string color = Green) =>
        new(name, true, color, new([new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, codec, "")]));

    [AvaloniaFact]
    public void Without_groups_no_row_has_a_colour_and_the_tip_is_the_path()
    {
        var host = OpenWithFiles();

        Assert.Equal(Brushes.Transparent, Row(host, "hap.mov").RowBackground);
        Assert.Equal(@"D:\M\hap.mov", Row(host, "hap.mov").RowTip);
    }

    [AvaloniaFact]
    public void A_group_colours_the_rows_at_once_with_the_reason_and_removing_it_clears_them()
    {
        var host = OpenWithFiles();
        var rules = host.ViewModel.Settings.HighlightRules;

        var group = AddGroup(rules, "HAP Q");

        Assert.Equal(FileRowViewModel.GroupBrush(Sky), Row(host, "hap.mov").RowBackground);
        Assert.Equal(FileRowViewModel.RejectedBrush, Row(host, "other.mov").RowBackground);
        Assert.StartsWith(@"D:\M\other.mov", Row(host, "other.mov").RowTip, StringComparison.Ordinal);
        Assert.Contains("Video codec is HAP Q: this file has H.264", Row(host, "other.mov").RowTip, StringComparison.Ordinal);
        var saved = Assert.Single(host.Settings.Current.Highlight.Groups);
        Assert.Equal(new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q", ""), Assert.Single(saved.Rules));
        Assert.Equal("Group 1", saved.Name);

        rules.RemoveGroupCommand.Execute(group);
        Pump();

        Assert.Empty(host.Settings.Current.Highlight.Groups);
        Assert.Equal(Brushes.Transparent, Row(host, "other.mov").RowBackground);
        Assert.Equal(@"D:\M\other.mov", Row(host, "other.mov").RowTip);
    }

    [AvaloniaFact]
    public void The_colour_is_chosen_in_the_group_and_a_new_group_takes_a_colour_no_other_uses()
    {
        var host = OpenWithFiles();
        var rules = host.ViewModel.Settings.HighlightRules;
        var first = AddGroup(rules, "HAP Q");
        var second = AddGroup(rules, "H.264");
        Assert.Equal("Group 2", second.Name);
        Assert.NotEqual(first.Colors.Selected.Hex, second.Colors.Selected.Hex);

        first.Colors.SelectCommand.Execute(first.Colors.Choices.First(c => c.Name == "Green"));
        Pump();

        Assert.Equal(FileRowViewModel.GroupBrush(Green), Row(host, "hap.mov").RowBackground);
        Assert.Equal(FileRowViewModel.GroupBrush(second.Colors.Selected.Hex), Row(host, "other.mov").RowBackground);
        Assert.Equal(Green, host.Settings.Current.Highlight.Groups[0].Color);
    }

    [AvaloniaFact]
    public void A_file_in_no_group_is_red_only_while_a_group_is_active()
    {
        var host = OpenWithFiles();
        var rules = host.ViewModel.Settings.HighlightRules;
        var group = AddGroup(rules, "ProRes");
        Assert.Equal(FileRowViewModel.RejectedBrush, Row(host, "hap.mov").RowBackground);
        Assert.Equal("", group.StatusText);

        group.IsEnabled = false;
        Pump();
        Assert.Equal(Brushes.Transparent, Row(host, "hap.mov").RowBackground);
        Assert.Contains("Off", group.StatusText, StringComparison.Ordinal);
        Assert.False(host.Settings.Current.Highlight.Groups[0].IsEnabled); // it stays in the list

        group.IsEnabled = true;
        group.Rules[0].Value = "";
        Pump();
        Assert.Equal(Brushes.Transparent, Row(host, "hap.mov").RowBackground);
        Assert.Contains("Not active", group.StatusText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Groups_can_be_reordered_and_the_first_that_matches_wins()
    {
        var host = OpenWithFiles();
        var rules = host.ViewModel.Settings.HighlightRules;
        var exact = AddGroup(rules, "HAP Q");
        var any = AddGroup(rules, "HAP");
        any.Rules[0].SelectedOperator = any.Rules[0].OperatorChoices.First(c => c.Value == FilterOperator.IsNot);
        any.Rules[0].Value = "H.264";
        Pump();
        Assert.Equal(FileRowViewModel.GroupBrush(exact.Colors.Selected.Hex), Row(host, "hap.mov").RowBackground);
        Assert.False(exact.CanMoveUp);
        Assert.True(any.CanMoveUp);

        rules.MoveGroupUpCommand.Execute(any);
        Pump();

        Assert.Equal(FileRowViewModel.GroupBrush(any.Colors.Selected.Hex), Row(host, "hap.mov").RowBackground);
        Assert.Equal(any.Name, host.Settings.Current.Highlight.Groups[0].Name);
        Assert.True(exact.CanMoveUp);
        Assert.False(any.CanMoveUp);
    }

    [AvaloniaFact]
    public void A_group_holds_several_rules_and_a_file_needs_them_all()
    {
        var host = OpenWithFiles();
        var rules = host.ViewModel.Settings.HighlightRules;
        var group = AddGroup(rules, "HAP Q");

        group.AddRuleCommand.Execute(null);
        var second = group.Rules[1];
        second.SelectedField = MediaRuleViewModel.FieldChoices.First(c => c.Value == MediaField.Width);
        second.Value = "3840";
        Pump();
        Assert.Equal(FileRowViewModel.RejectedBrush, Row(host, "hap.mov").RowBackground);

        group.RemoveRuleCommand.Execute(second);
        Pump();
        Assert.Equal(FileRowViewModel.GroupBrush(group.Colors.Selected.Hex), Row(host, "hap.mov").RowBackground);
    }

    [AvaloniaFact]
    public void Folder_rows_and_files_still_waiting_stay_neutral_until_the_analysis_arrives()
    {
        var host = new TestHost(savedSettings: s => s with { Highlight = new HighlightSettings { Groups = new([Saved("Hap", "HAP Q")]) } });
        host.Window.Show();
        host.Prober.Hold = true;
        host.Lister.File(@"D:\M\sub\hap.mov", 10);
        host.Prober.Results[@"D:\M\sub\hap.mov"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "HAP Q" };
        host.Import(@"D:\M");
        host.Settle();

        Assert.All(host.ViewModel.Files.Rows, r => Assert.Equal(Brushes.Transparent, r.RowBackground));

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.Equal(FileRowViewModel.GroupBrush(Green), Row(host, "hap.mov").RowBackground);
        Assert.All(host.ViewModel.Files.Rows.Where(r => r.IsFolder), r => Assert.Equal(Brushes.Transparent, r.RowBackground));
    }

    [AvaloniaFact]
    public void Editing_a_group_keeps_the_field_rules_and_a_bad_number_shows_an_error()
    {
        var host = OpenWithFiles();
        var rules = host.ViewModel.Settings.HighlightRules;
        rules.AddRuleCommand.Execute(null);
        rules.Rules[0].Value = "HAP Q";
        var group = AddGroup(rules, "HAP Q");

        Assert.Single(host.Settings.Current.Highlight.Rules);
        Assert.Single(host.Settings.Current.Highlight.Groups);

        var rule = group.Rules[0];
        rule.SelectedField = MediaRuleViewModel.FieldChoices.First(c => c.Value == MediaField.Width);
        rule.Value = "abc";
        Pump();

        Assert.NotEqual("", rule.ValueError);
        Assert.Equal(Brushes.Transparent, Row(host, "hap.mov").RowBackground);
        Assert.Single(host.Settings.Current.Highlight.Rules);
    }

    [AvaloniaFact]
    public void Saved_groups_load_at_start_and_reset_to_defaults_clears_them()
    {
        var saved = new AcceptedGroup("Final", false, Sky, new([new AcceptedRule(MediaField.FrameRate, FilterOperator.Between, "24", "30")]));
        var host = new TestHost(savedSettings: s => s with { Highlight = new HighlightSettings { Groups = new([saved]) } });
        host.Window.Show();
        var rules = host.ViewModel.Settings.HighlightRules;
        Assert.Equal(saved, Assert.Single(rules.Groups).ToGroup());
        Assert.True(rules.HasGroups);

        host.ViewModel.Settings.AskResetCommand.Execute(null);
        host.ViewModel.Settings.ConfirmResetCommand.Execute(null);
        Pump();

        Assert.Empty(rules.Groups);
        Assert.False(rules.HasGroups);
        Assert.Empty(host.Settings.Current.Highlight.Groups);
    }

    [AvaloniaFact]
    public void The_colours_of_a_group_open_inside_the_group_and_a_choice_closes_them()
    {
        var host = OpenWithFiles();
        var rules = host.ViewModel.Settings.HighlightRules;
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        host.ViewModel.Settings.IsHighlightRulesExpanded = true;
        var group = AddGroup(rules, "HAP Q");
        Pump();
        host.Window.UpdateLayout();
        var swatches = host.Window.GetVisualDescendants().OfType<ItemsControl>().First(c => ReferenceEquals(c.ItemsSource, group.Colors.Choices));
        Assert.False(swatches.IsVisible);

        group.Colors.IsOpen = true;
        Pump();
        host.Window.UpdateLayout();
        Assert.True(swatches.IsVisible);
        Assert.Equal(HighlightSettings.Colors.Count, swatches.GetVisualDescendants().OfType<Button>().Count());

        group.Colors.SelectCommand.Execute(group.Colors.Choices[0]);
        Pump();
        Assert.False(group.Colors.IsOpen);
    }

    [AvaloniaFact]
    public void A_coloured_cell_says_which_rule_coloured_it()
    {
        var host = OpenWithFiles();
        var rules = host.ViewModel.Settings.HighlightRules;
        rules.AddRuleCommand.Execute(null);
        rules.Rules[0].Value = "HAP Q";
        Pump();

        Assert.Contains("Video codec is HAP Q", Row(host, "hap.mov").CellFor(ListColumn.VideoCodec).Tip, StringComparison.Ordinal);
        Assert.DoesNotContain("rule", Row(host, "other.mov").CellFor(ListColumn.VideoCodec).Tip, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void The_colour_spans_the_row_from_the_left_edge_to_the_right_edge_of_the_list()
    {
        var host = OpenWithFiles();
        var group = AddGroup(host.ViewModel.Settings.HighlightRules, "HAP Q");
        host.Window.UpdateLayout();

        var list = host.Window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FileList");
        var coloured = list.GetVisualDescendants().OfType<Border>().First(b => b.Background == FileRowViewModel.GroupBrush(group.Colors.Selected.Hex));

        Assert.True(coloured.Bounds.Width >= list.Bounds.Width - 30, $"row {coloured.Bounds.Width}, list {list.Bounds.Width}");
    }

    // The "By group" view

    private static TestHost ByGroup()
    {
        var host = OpenWithFiles();
        host.Settings.Update(s => s with { Highlight = s.Highlight with { Groups = new([Saved("Hap", "HAP Q")]) } });
        host.ViewModel.Files.ListView = ListViewMode.ByGroup;
        Pump();
        return host;
    }

    [AvaloniaFact]
    public void The_drop_down_has_the_five_views_and_By_group_divides_the_files_and_is_saved()
    {
        var host = OpenWithFiles();
        host.Settings.Update(s => s with { Highlight = s.Highlight with { Groups = new([Saved("Hap", "HAP Q")]) } });
        var combo = host.Window.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "ListViewCombo");
        Assert.Equal(["Full Path", "File folders", "Files only", "Selected", "By group", "WF updates"], FilesPageViewModel.ListViewChoices.Select(c => c.Label));

        combo.SelectedItem = FilesPageViewModel.ListViewChoices.Single(c => c.Value == ListViewMode.ByGroup);
        Pump();

        var files = host.ViewModel.Files;
        Assert.Equal(["Hap", "hap.mov", "Rejected", "other.mov"], files.Rows.Select(r => r.Name));
        Assert.Equal(ListViewMode.ByGroup, host.Settings.Current.Ui.ListView);
        Assert.DoesNotContain(files.Rows, r => r.IsFolder);
    }

    [AvaloniaFact]
    public void A_section_shows_colour_size_and_count_and_says_what_it_holds()
    {
        var host = ByGroup();
        var section = Row(host, "Hap");

        Assert.True(section.IsGroup);
        Assert.True(section.IsExpandable);
        Assert.Equal(Color.Parse(Green), ((ISolidColorBrush)section.GroupSwatch).Color);
        Assert.Equal("Hap - 1 file - 10 bytes", section.NameRuns[0].Text);
        Assert.Equal("10 bytes", section.CellFor(ListColumn.Size).Text);
        Assert.Equal("", section.CellFor(ListColumn.VideoCodec).Text);
        Assert.Contains("Video codec is HAP Q", section.RowTip, StringComparison.Ordinal);
        Assert.Equal(Brushes.Transparent, section.RowBackground);

        var rejected = Row(host, "Rejected");
        Assert.Equal(Color.Parse(HighlightSettings.RejectedColor), ((ISolidColorBrush)rejected.GroupSwatch).Color);
        Assert.Equal(FileRowViewModel.RejectedBrush, Row(host, "other.mov").RowBackground);
    }

    [AvaloniaFact]
    public void A_section_closes_with_its_arrow_and_with_the_keys()
    {
        var host = ByGroup();
        var files = host.ViewModel.Files;
        var section = Row(host, "Hap");

        files.ToggleExpandedCommand.Execute(section);
        Pump();
        Assert.Equal(["Hap", "Rejected", "other.mov"], files.Rows.Select(r => r.Name));
        Assert.Equal("Expand group", section.ExpandTip);

        files.SelectedRow = section;
        files.SetSelectedExpanded(true);
        Pump();
        Assert.Equal(["Hap", "hap.mov", "Rejected", "other.mov"], files.Rows.Select(r => r.Name));
    }

    [AvaloniaFact]
    public void The_check_box_of_a_section_checks_its_files_and_shows_the_mixed_state()
    {
        var host = ByGroup();
        var files = host.ViewModel.Files;

        Row(host, "Hap").CheckBoxValue = true;
        Pump();
        Assert.Equal(["hap.mov"], files.List.CheckedFiles.Select(f => f.Name));
        Assert.Equal(true, Row(host, "Hap").IsChecked);

        Row(host, "other.mov").CheckBoxValue = true;
        Row(host, "Hap").CheckBoxValue = false;
        Pump();
        Assert.Equal(false, Row(host, "Hap").IsChecked);
        Assert.Equal(["other.mov"], files.List.CheckedFiles.Select(f => f.Name));
    }

    [AvaloniaFact]
    public void Changing_the_groups_in_settings_moves_the_rows_at_once()
    {
        var host = ByGroup();
        var files = host.ViewModel.Files;

        host.Settings.Update(s => s with { Highlight = s.Highlight with { Groups = new([Saved("Avc", "H.264")]) } });
        Pump();
        Assert.Equal(["Avc", "other.mov", "Rejected", "hap.mov"], files.Rows.Select(r => r.Name));

        host.Settings.Update(s => s with { Highlight = s.Highlight with { Groups = default } });
        Pump();
        Assert.Equal(["hap.mov", "other.mov"], files.Rows.Select(r => r.Name));
    }

    [AvaloniaFact]
    public void Files_analysed_while_the_view_is_on_move_from_Not_decided_to_their_group()
    {
        var host = new TestHost(savedSettings: s => s with
        {
            Highlight = new HighlightSettings { Groups = new([Saved("Hap", "HAP Q")]) },
            Ui = s.Ui with { ListView = ListViewMode.ByGroup },
        });
        host.Window.Show();
        host.Prober.Hold = true;
        host.Lister.File(@"D:\M\hap.mov", 10);
        host.Prober.Results[@"D:\M\hap.mov"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "HAP Q" };
        host.Import(@"D:\M");
        host.Settle();
        var files = host.ViewModel.Files;
        Assert.Equal(["Not decided", "hap.mov"], files.Rows.Select(r => r.Name));

        host.Prober.Hold = false;
        host.SettleAnalysis();
        files.ApplyProbeResults();
        Pump();

        Assert.Equal(["Hap", "hap.mov"], files.Rows.Select(r => r.Name));
    }

    [AvaloniaFact]
    public void Analyse_selected_on_a_section_reads_all_its_files()
    {
        var host = ByGroup();
        var files = host.ViewModel.Files;
        files.SelectedRow = Row(host, "Hap");

        files.AnalyseRowAgainCommand.Execute(null);
        TestHost.RunUntil(() => files.WhenAnalysedAgainSent.IsCompleted);
        host.SettleAnalysis();

        Assert.Equal([@"D:\M\hap.mov"], host.Prober.FreshStarted);
    }

    [AvaloniaFact]
    public void Remove_checked_and_a_rename_work_in_the_view()
    {
        var host = ByGroup();
        var files = host.ViewModel.Files;

        files.SelectedRow = Row(host, "Hap");
        Assert.False(files.CanRenameSelected);
        files.SelectedRow = Row(host, "hap.mov");
        Assert.True(files.CanRenameSelected);

        Row(host, "Rejected").CheckBoxValue = true;
        files.RequestRemoveCheckedCommand.Execute(null);
        files.ConfirmRemoveCheckedCommand.Execute(null);
        Pump();

        Assert.Equal(["Hap", "hap.mov"], files.Rows.Select(r => r.Name));
    }
}
