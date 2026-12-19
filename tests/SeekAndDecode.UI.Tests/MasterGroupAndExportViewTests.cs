using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Master group in the settings and the "Export rejected" button (spec/40).</summary>
public class MasterGroupAndExportViewTests
{
    private const string Green = "#66E04C";

    private static AcceptedRule Codec(string value) => new(MediaField.VideoCodec, FilterOperator.Is, value, "");

    private static TestHost Open(params AcceptedGroup[] groups)
    {
        var host = new TestHost(savedSettings: s => s with
        {
            Highlight = new HighlightSettings { Groups = new(groups) },
        });
        host.Window.Show();
        host.Lister.File(@"D:\M\hap.mov", 10).File(@"D:\M\avc.mp4", 20).File(@"D:\M\third.mp4", 30);
        host.Prober.Results[@"D:\M\hap.mov"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "HAP Q", FrameRate = 25 };
        host.Prober.Results[@"D:\M\avc.mp4"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "H.264", FrameRate = 50 };
        host.Prober.Results[@"D:\M\third.mp4"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "H.264", FrameRate = 25 };
        host.Import(@"D:\M");
        host.SettleAnalysis();
        return host;
    }

    private static AcceptedGroup Final() => new("Final", true, Green, new([Codec("HAP Q")]));

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static async Task Settle(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(done());
    }

    [AvaloniaFact]
    public void The_master_rules_change_the_rows_at_once_and_are_saved()
    {
        var host = Open(Final());
        var files = host.ViewModel.Files;
        var rules = host.ViewModel.Settings.HighlightRules;
        Assert.Equal(Green, host.Settings.Current.Highlight.Groups[0].Color);
        host.ViewModel.CurrentPage = host.ViewModel.Settings;

        rules.Master.AddRuleCommand.Execute(null);
        rules.Master.Rules[0].SelectedField = MediaRuleViewModel.FieldChoices.First(c => c.Value == MediaField.FrameRate);
        rules.Master.Rules[0].SelectedOperator = rules.Master.Rules[0].OperatorChoices.First(c => c.Value == FilterOperator.AtLeast);
        rules.Master.Rules[0].Value = "50";
        Dispatcher.UIThread.RunJobs();
        host.ViewModel.CurrentPage = files;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(new AcceptedRule(MediaField.FrameRate, FilterOperator.AtLeast, "50", ""), Assert.Single(host.Settings.Current.Highlight.MasterRules));
        Assert.Equal(FileRowViewModel.RejectedBrush, files.Rows.First(r => r.Name == "hap.mov").RowBackground);
    }

    [AvaloniaFact]
    public void The_master_card_comes_before_the_groups_and_has_no_switch_colour_or_arrows()
    {
        var host = Open(Final());
        host.ViewModel.CurrentPage = host.ViewModel.Settings;
        host.ViewModel.Settings.IsHighlightRulesExpanded = true;
        Dispatcher.UIThread.RunJobs();

        var card = Find<Border>(host, "MasterGroupCard");
        var groups = Find<ItemsControl>(host, "AcceptedGroupList");

        Assert.True(card.TranslatePoint(default, host.Window)!.Value.Y < groups.TranslatePoint(default, host.Window)!.Value.Y);
        Assert.Empty(card.GetVisualDescendants().OfType<CheckBox>());
        Assert.Empty(card.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>());
        Assert.DoesNotContain(card.GetVisualDescendants().OfType<Button>(), b => b.Content is "Up" or "Down" or "Remove group");
    }

    [AvaloniaFact]
    public void The_button_is_enabled_only_with_files_and_an_active_group()
    {
        Assert.False(Open().ViewModel.Files.CanExportRejected);

        var empty = new TestHost(savedSettings: s => s with { Highlight = new HighlightSettings { Groups = new([Final()]) } });
        empty.Window.Show();
        Assert.False(empty.ViewModel.Files.CanExportRejected);

        var host = Open(Final());
        Assert.True(host.ViewModel.Files.CanExportRejected);
        Assert.True(Find<Button>(host, "ExportListButton").IsEffectivelyEnabled);
    }

    [AvaloniaFact]
    public void Nothing_rejected_says_so_and_opens_no_dialog()
    {
        var host = Open(new AcceptedGroup("All", true, Green, new([new AcceptedRule(MediaField.FrameRate, FilterOperator.AtLeast, "1", "")])));
        var files = host.ViewModel.Files;

        files.RequestExportRejectedCommand.Execute(null);

        Assert.False(files.IsExportRejectedVisible);
        Assert.Equal("No rejected files in the list.", files.Notice.Text);
    }

    [AvaloniaFact]
    public async Task The_dialog_counts_the_files_and_saves_the_csv_where_chosen()
    {
        var host = Open(Final());
        var files = host.ViewModel.Files;
        host.RejectedExport.Picked = @"D:\out\list";

        files.RequestExportRejectedCommand.Execute(null);
        Assert.True(files.IsExportRejectedVisible);
        Assert.True(files.IsAnyDialogOpen);
        Assert.StartsWith("2 rejected files.", files.ExportRejectedText);

        files.SaveRejectedCsvCommand.Execute(null);
        await Settle(() => !files.IsExportRejectedVisible);

        var csv = host.RejectedExport.Written[@"D:\out\list.csv"];
        Assert.Contains("avc.mp4", csv);
        Assert.Contains("third.mp4", csv);
        Assert.DoesNotContain("hap.mov", csv);
        Assert.Contains(@"saved to D:\out\list.csv", files.Notice.Text);
    }

    [AvaloniaFact]
    public async Task Rules_changed_while_the_dialog_is_open_do_not_change_what_the_file_explains()
    {
        var host = Open(Final());
        var files = host.ViewModel.Files;
        host.RejectedExport.Picked = @"D:\out\list.csv";
        files.RequestExportRejectedCommand.Execute(null);

        // The dialog does not cover the sidebar: the rules can change in Settings meanwhile
        host.Settings.Update(s => s with { Highlight = new HighlightSettings { Groups = new([new AcceptedGroup("Final", true, Green, new([Codec("H.264")]))]) } });
        Dispatcher.UIThread.RunJobs();
        files.SaveRejectedCsvCommand.Execute(null);
        await Settle(() => !files.IsExportRejectedVisible);

        var csv = host.RejectedExport.Written[@"D:\out\list.csv"];
        var line = csv.Split('\n').First(l => l.Contains("avc.mp4", StringComparison.Ordinal));
        Assert.Contains("HAP Q", line);
    }

    [AvaloniaFact]
    public async Task A_save_over_a_file_replaces_it_whole_and_leaves_nothing_else()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sad-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var path = Path.Combine(folder, "list.csv");
            await File.WriteAllTextAsync(path, "old");

            await new SeekAndDecode.App.Services.FileRejectedExportTarget().WriteAsync(path, "new");

            Assert.Equal("new", await File.ReadAllTextAsync(path));
            Assert.Equal([path], Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task A_save_that_fails_keeps_the_old_file_and_leaves_nothing_else()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sad-export-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        var path = Path.Combine(folder, "list.csv");
        try
        {
            await File.WriteAllTextAsync(path, "old");
            File.SetAttributes(path, FileAttributes.ReadOnly);

            await Assert.ThrowsAnyAsync<Exception>(() => new SeekAndDecode.App.Services.FileRejectedExportTarget().WriteAsync(path, "new"));

            Assert.Equal("old", await File.ReadAllTextAsync(path));
            Assert.Equal([path], Directory.GetFiles(folder));
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public async Task A_long_list_is_prepared_with_the_dialog_open_and_counts_the_same()
    {
        var host = new TestHost(savedSettings: s => s with { Highlight = new HighlightSettings { Groups = new([Final()]) } });
        host.Window.Show();
        for (var i = 0; i < 5100; i++)
        {
            host.Lister.File($@"D:\Long\clip {i}.mp4", 1000);
        }

        host.Import(@"D:\Long");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;

        files.RequestExportRejectedCommand.Execute(null);
        Assert.True(files.IsExportRejectedVisible);
        await Settle(() => !files.IsExportingRejected);

        Assert.StartsWith("5,100 rejected files.", files.ExportRejectedText);
    }

    [AvaloniaFact]
    public async Task Cancelling_the_save_dialog_keeps_the_choice_open_and_writes_nothing()
    {
        var host = Open(Final());
        var files = host.ViewModel.Files;
        host.RejectedExport.Picked = null;

        files.RequestExportRejectedCommand.Execute(null);
        files.SaveRejectedCsvCommand.Execute(null);
        await Settle(() => !files.IsExportingRejected);

        Assert.True(files.IsExportRejectedVisible);
        Assert.Empty(host.RejectedExport.Written);
    }

    [AvaloniaFact]
    public async Task A_file_that_cannot_be_written_gives_a_message_and_no_crash()
    {
        var host = Open(Final());
        var files = host.ViewModel.Files;
        host.RejectedExport.Picked = @"D:\out\list.csv";
        host.RejectedExport.WriteError = new IOException("Disk full");

        files.RequestExportRejectedCommand.Execute(null);
        files.SaveRejectedCsvCommand.Execute(null);
        await Settle(() => !files.IsExportRejectedVisible);

        Assert.Contains("Disk full", files.Notice.Text);
        Assert.False(files.IsExportingRejected);
    }

    [AvaloniaFact]
    public async Task The_copied_text_has_only_the_rejected_files()
    {
        var host = Open(Final());
        var files = host.ViewModel.Files;

        files.RequestExportRejectedCommand.Execute(null);
        var text = await files.BuildRejectedTextAsync();

        Assert.Contains("avc.mp4", text);
        Assert.Contains("avc.mp4 // Video codec is HAP Q: this file has H.264", text);
        Assert.DoesNotContain("hap.mov", text);
    }

    [AvaloniaFact]
    public void A_filter_hides_a_rejected_file_from_the_export()
    {
        var host = Open(Final());
        var files = host.ViewModel.Files;
        files.QuickSearchText = "third";
        Dispatcher.UIThread.RunJobs();

        files.RequestExportRejectedCommand.Execute(null);

        Assert.StartsWith("1 rejected file.", files.ExportRejectedText);
    }
}
