using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Threading;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.UI.Tests;

/// <summary>The rows follow the analysis in every view, and nothing holds them when a name is being typed or a disk does not answer.</summary>
public class ListRefreshTests
{
    private static MediaInfo Video(string codec, int width = 1920) => new() { Kind = MediaKind.Video, VideoCodec = codec, Width = width, Height = 1080 };

    private static FileRowViewModel Row(FilesPageViewModel files, string name) => files.Rows.First(r => r.Name == name);

    [AvaloniaFact]
    public void A_file_moved_to_another_depth_by_a_change_of_view_still_follows_its_analysis()
    {
        var host = new TestHost(savedSettings: s => s with
        {
            Highlight = new HighlightSettings { Groups = new([new AcceptedGroup("HAP files", true, "#66E04C", new([new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, "HAP", "")]))]) },
        });
        host.Window.Show();
        host.Prober.Hold = true;
        host.Lister.File(@"D:\M\x.mov", 10);
        host.Lister.File(@"D:\M\Sub\y.mov", 10);
        host.Prober.Results[@"D:\M\x.mov"] = Video("HAP");
        host.Prober.Results[@"D:\M\Sub\y.mov"] = Video("HAP");
        var files = host.ViewModel.Files;
        files.ListView = ListViewMode.FileFolders;
        host.Import(@"D:\M");
        host.Settle();

        files.ListView = ListViewMode.Tree;
        Dispatcher.UIThread.RunJobs();
        var row = Row(files, "y.mov");
        Assert.Equal(Brushes.Transparent, row.RowBackground); // read while waiting, as the row on screen does

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.Same(row, Row(files, "y.mov"));
        Assert.Equal(FileRowViewModel.GroupBrush("#66E04C"), row.RowBackground);
    }

    private static (TestHost Host, FilesPageViewModel Files) SortedWhileAnalysing()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Prober.Hold = true;
        host.Lister.File(@"D:\M\a.mov", 10);
        host.Lister.File(@"D:\M\b.mov", 10);
        host.Prober.Results[@"D:\M\a.mov"] = Video("HAP", 3840);
        host.Prober.Results[@"D:\M\b.mov"] = Video("HAP", 1280);
        var files = host.ViewModel.Files;
        files.ListView = ListViewMode.FilesOnly;
        host.Import(@"D:\M");
        host.Settle();
        files.SortByColumn(ListColumn.Width);
        Dispatcher.UIThread.RunJobs();
        return (host, files);
    }

    private static string[] Names(FilesPageViewModel files) => [.. files.Rows.Select(r => r.Name)];

    [AvaloniaFact]
    public void Nothing_joins_a_sorted_list_with_files_waiting_for_analysis_hidden_while_a_name_is_typed()
    {
        var (host, files) = SortedWhileAnalysing();
        host.Prober.Hold = false;
        host.SettleAnalysis();
        files.FilterOnVideoCodec("HAP");

        // b waits for its analysis again, so it is hidden; it sorts before a
        host.Prober.Hold = true;
        files.SelectedRow = Row(files, "b.mov");
        files.AnalyseRowAgainCommand.Execute(null);
        TestHost.RunUntil(() => files.WhenAnalysedAgainSent.IsCompleted);
        Assert.Equal(["a.mov"], Names(files));

        var row = Row(files, "a.mov");
        files.SelectedRow = row;
        files.BeginEditSelected();
        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.Equal(["a.mov"], Names(files));
        files.CancelEdit(row);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["b.mov", "a.mov"], Names(files));
    }

    [AvaloniaFact]
    public void Nothing_moves_while_a_name_is_typed_and_the_order_follows_when_the_edit_ends()
    {
        var (host, files) = SortedWhileAnalysing();
        var row = Row(files, "a.mov");
        files.SelectedRow = row;
        files.BeginEditSelected();
        row.EditName = "typed.mov";

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.True(row.IsEditing);
        Assert.Same(row, Row(files, "a.mov"));
        Assert.Equal("typed.mov", row.EditName);
        Assert.Equal(["a.mov", "b.mov"], Names(files));

        files.CancelEdit(row);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["b.mov", "a.mov"], Names(files));
    }

    [AvaloniaFact]
    public void A_commit_without_a_change_also_lets_the_order_follow()
    {
        var (host, files) = SortedWhileAnalysing();
        var row = Row(files, "a.mov");
        files.SelectedRow = row;
        files.BeginEditSelected();

        host.Prober.Hold = false;
        host.SettleAnalysis();
        Assert.Equal(["a.mov", "b.mov"], Names(files));

        var commit = files.CommitEditAsync(row);
        TestHost.RunUntil(() => commit.IsCompleted);

        Assert.Equal(["b.mov", "a.mov"], Names(files));
    }

    [AvaloniaFact]
    public void A_share_that_does_not_answer_does_not_hold_the_files_of_other_disks_and_its_files_still_go_to_the_analysis()
    {
        var host = new TestHost();
        host.Window.Show();
        using var gate = new ManualResetEventSlim(false);
        host.Lister.File(@"\\dead\share\s.mov", 10);
        host.Lister.File(@"D:\M\l.mov", 10);
        var files = host.ViewModel.Files;
        files.AnalyseAgainStallLimit = TimeSpan.FromSeconds(3);
        host.Import(@"\\dead\share", @"D:\M");
        host.SettleAnalysis();
        files.AllChecked = true;
        Dispatcher.UIThread.RunJobs();
        host.Lister.BeforeGetEntry = path =>
        {
            if (path.StartsWith(@"\\", StringComparison.Ordinal))
            {
                gate.Wait();
            }
        };
        try
        {
            host.Prober.Results[@"D:\M\l.mov"] = Video("HAP");
            host.Prober.Results[@"\\dead\share\s.mov"] = Video("AV1");
            host.Lister.File(@"D:\M\l.mov", 500);
            files.AnalyseCheckedAgainCommand.Execute(null);

            // The local file has its new size and values long before the share gives up
            TestHost.RunUntil(() =>
            {
                files.ApplyProbeResults(); // headless: no timer does it
                return Row(files, "l.mov").CellFor(ListColumn.VideoCodec).Text == "HAP";
            });
            Assert.Equal(500, files.List.FindFile(@"D:\M\l.mov")!.Size);
            Assert.False(files.WhenAnalysedAgainSent.IsCompleted);

            // The size of the share's file is not known: it goes on with the one it had
            TestHost.RunUntil(() =>
            {
                files.ApplyProbeResults();
                return files.WhenAnalysedAgainSent.IsCompleted && Row(files, "s.mov").CellFor(ListColumn.VideoCodec).Text == "AV1";
            });
            Assert.Equal(10, files.List.FindFile(@"\\dead\share\s.mov")!.Size);
        }
        finally
        {
            gate.Set();
        }
    }

    [AvaloniaFact]
    public void A_result_already_waiting_does_not_take_the_place_of_the_new_analysis()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Prober.Hold = true;
        host.Lister.File(@"D:\M\a.mov", 10);
        host.Prober.Results[@"D:\M\a.mov"] = Video("OLD");
        var files = host.ViewModel.Files;
        host.Import(@"D:\M");
        host.Settle();

        // The analysis ends but the list has not taken the result yet
        host.Prober.Hold = false;
        Assert.True(host.Probes.WhenIdle.Wait(TimeSpan.FromSeconds(10)));
        host.Prober.Results[@"D:\M\a.mov"] = Video("NEW");
        var row = Row(files, "a.mov");
        files.SelectedRow = row;
        using var gate = new ManualResetEventSlim(false);
        host.Lister.BeforeGetEntry = _ => gate.Wait();
        files.AnalyseRowAgainCommand.Execute(null);

        // While the size is being read, the regular round takes whatever is waiting
        files.ApplyProbeResults();
        gate.Set();
        TestHost.RunUntil(() => files.WhenAnalysedAgainSent.IsCompleted);
        host.SettleAnalysis();

        Assert.Equal("NEW", Row(files, "a.mov").CellFor(ListColumn.VideoCodec).Text);
    }

    [AvaloniaFact]
    public void Sorting_fifty_thousand_files_by_a_text_column_stays_short()
    {
        var host = new TestHost();
        host.Window.Show();
        for (var i = 0; i < 50_000; i++)
        {
            host.Lister.File($@"D:\Big\clip {i}.mov", 1_000_000);
        }

        var files = host.ViewModel.Files;
        files.ListView = ListViewMode.FilesOnly;
        host.Import(@"D:\Big");
        host.SettleAnalysis();

        var watch = System.Diagnostics.Stopwatch.StartNew();
        files.SortByColumn(ListColumn.VideoCodec); // all equal: every comparison goes on to the names
        watch.Stop();

        Assert.Equal(50_000, files.Rows.Count);
        Assert.True(watch.ElapsedMilliseconds < 1500, $"sorting took {watch.ElapsedMilliseconds} ms");
    }
}
