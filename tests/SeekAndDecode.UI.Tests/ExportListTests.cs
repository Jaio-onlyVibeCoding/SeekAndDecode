using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Export list button of the Toolbar (requests 7): Export selected, Export group, Export rejected.</summary>
public class ExportListTests
{
    private const string Green = "#66E04C";
    private const string Blue = "#4C8CE0";

    private static TestHost Open(params AcceptedGroup[] groups) => Open(false, groups);

    /// <summary>With <paramref name="wav"/>: also an audio file, which has no video codec and so is Not decided for a rule on it.</summary>
    private static TestHost Open(bool wav, params AcceptedGroup[] groups)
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
        if (wav)
        {
            host.Lister.File(@"D:\M\voice.wav", 40);
            host.Prober.Results[@"D:\M\voice.wav"] = new MediaInfo { Kind = MediaKind.Audio, AudioCodec = "PCM" };
        }

        host.Import(@"D:\M");
        host.SettleAnalysis();
        return host;
    }

    private static AcceptedGroup Final() => new("Final", true, Green, new([new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "")]));

    private static AcceptedGroup Fifty() => new("Fifty", true, Blue, new([new AcceptedRule(MediaField.FrameRate, FilterOperator.AtLeast, "50", "")]));

    private static void Check(FilesPageViewModel files, params string[] names)
    {
        foreach (var name in names)
        {
            files.List.SetChecked(files.List.FindFile(@"D:\M\" + name)!, true);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static string[] Lines(string? text) => (text ?? "").Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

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
    public void Name_alerts_Analyse_selected_and_Export_list_are_in_the_Toolbar_and_the_menu_has_the_three_exports()
    {
        var host = Open(Final());
        var bar = host.Window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "FunctionsToolbar");
        var names = bar.GetVisualDescendants().OfType<Control>().Select(c => c.Name).ToHashSet();
        Assert.Contains("NameAlertsToggle", names);
        Assert.Contains("AnalyseSelectedButton", names);
        Assert.Contains("ExportListButton", names);

        var button = bar.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ExportListButton");
        Assert.True(button.IsEffectivelyEnabled);
        var menu = Assert.IsType<MenuFlyout>(button.Flyout);
        var items = menu.Items.OfType<MenuItem>().ToList();
        Assert.Equal(["Export selected...", "Export group...", "Export rejected..."], items.Select(i => i.Header as string));
    }

    [AvaloniaFact]
    public async Task Export_selected_writes_the_visible_columns_in_their_order_and_the_files_in_the_order_of_the_list()
    {
        var host = Open();
        var files = host.ViewModel.Files;
        Check(files, "hap.mov", "third.mp4");
        // Size before Name, Extension hidden; newest order: by size, largest first
        files.MoveColumn(ListColumn.Size, 0);
        files.ColumnChoices.First(c => c.Column == ListColumn.Extension).IsVisible = false;
        files.SortByColumn(ListColumn.Size);
        files.SortByColumn(ListColumn.Size);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(new ListSort(ListColumn.Size, Descending: true), files.Sort);

        files.RequestExportSelectedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(files.IsExportRejectedVisible);
        Assert.Equal("Export selected", files.ExportTitle);
        Assert.StartsWith("2 checked files.", files.ExportRejectedText);
        var lines = Lines(await files.BuildRejectedTextAsync());
        Assert.Equal(3, lines.Length);
        Assert.Equal("Size // Name // Video codec // Resolution // Frame rate", lines[0]);
        Assert.StartsWith("30 bytes // third.mp4 // H.264", lines[1]);
        Assert.StartsWith("10 bytes // hap.mov // HAP Q", lines[2]);
    }

    [AvaloniaFact]
    public async Task Export_selected_saves_a_csv_with_a_title_row_and_says_how_many_checked_files_the_filter_hides()
    {
        var host = Open();
        var files = host.ViewModel.Files;
        Check(files, "hap.mov", "avc.mp4");
        files.QuickSearchText = "hap";
        Dispatcher.UIThread.RunJobs();
        host.RejectedExport.Picked = @"D:\out\checked";

        files.RequestExportSelectedCommand.Execute(null);
        Assert.Equal("1 checked file. 1 checked file is hidden by the search or the filter and not exported.", files.ExportRejectedText);
        files.SaveRejectedCsvCommand.Execute(null);
        await Settle(() => !files.IsExportRejectedVisible);

        var csv = Lines(host.RejectedExport.Written[@"D:\out\checked.csv"]);
        Assert.Equal(2, csv.Length);
        Assert.StartsWith("Name", csv[0]);
        Assert.StartsWith("hap.mov", csv[1]);
        Assert.Contains(@"1 file saved to D:\out\checked.csv", files.Notice.Text);
        Assert.True(files.Notice.IsCountingDown);
        var noticeButton = host.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "RenameNoticeActionButton");
        Assert.True(noticeButton.IsEffectivelyVisible);
        Assert.Equal("Open folder", noticeButton.Content);
        noticeButton.Command!.Execute(null);
        TestHost.RunUntil(() => files.WhenLaunchDone.IsCompleted);
        Assert.Equal([@"select D:\out\checked.csv"], host.Shell.Launches);
        files.Notice.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.False(files.Notice.HasAction);
        Assert.False(noticeButton.IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Export_selected_with_nothing_checked_says_so()
    {
        var host = Open();
        var files = host.ViewModel.Files;

        files.RequestExportSelectedCommand.Execute(null);

        Assert.False(files.IsExportRejectedVisible);
        Assert.Equal("Check the files to export first.", files.Notice.Text);
    }

    [AvaloniaFact]
    public async Task Export_group_puts_the_group_first_follows_the_order_of_the_groups_and_leaves_the_rejected_and_not_decided_out()
    {
        var host = Open(true, Final(), Fifty());
        var files = host.ViewModel.Files;

        files.RequestExportGroupCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(files.IsExportRejectedVisible);
        Assert.Equal("Export group", files.ExportTitle);
        Assert.StartsWith("2 files in 2 groups, rejected and not decided files left out.", files.ExportRejectedText);
        var lines = Lines(await files.BuildRejectedTextAsync());
        Assert.Equal(3, lines.Length);
        Assert.StartsWith("Group // Name // Extension", lines[0]);
        Assert.StartsWith("Final // hap.mov // mov", lines[1]);
        Assert.StartsWith("Fifty // avc.mp4 // mp4", lines[2]);
        Assert.DoesNotContain(lines, l => l.Contains("third.mp4", StringComparison.Ordinal));
        Assert.Equal(AcceptedMatcher.NotDecided, files.AcceptedFiles.SectionOf(files.List.FindFile(@"D:\M\voice.wav")!.Media));
        Assert.DoesNotContain(lines, l => l.Contains("voice.wav", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void Export_group_without_files_in_the_groups_says_so()
    {
        var host = Open(new AcceptedGroup("None", true, Green, new([new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, "AV1", "")])));
        var files = host.ViewModel.Files;

        files.RequestExportGroupCommand.Execute(null);

        Assert.False(files.IsExportRejectedVisible);
        Assert.Equal("No files in the groups: every file shown is rejected or not decided.", files.Notice.Text);
    }

    [AvaloniaFact]
    public async Task Export_rejected_from_the_same_dialog_keeps_its_own_format()
    {
        var host = Open(Final());
        var files = host.ViewModel.Files;
        files.RequestExportGroupCommand.Execute(null);
        files.CancelExportRejectedCommand.Execute(null);

        files.RequestExportRejectedCommand.Execute(null);

        Assert.Equal("Export rejected", files.ExportTitle);
        var text = await files.BuildRejectedTextAsync();
        Assert.Contains("avc.mp4 // Video codec is HAP Q: this file has H.264", text);
        Assert.DoesNotContain("Group", text);
    }
}
