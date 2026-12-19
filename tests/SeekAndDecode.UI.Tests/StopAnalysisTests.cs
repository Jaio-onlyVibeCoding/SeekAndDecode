using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Stop button of the analysis and the check that no file waits for an analysis nobody is running (spec/40).</summary>
public class StopAnalysisTests
{
    private static TestHost Holding()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 10).File(@"D:\M\b.mp4", 20).File(@"D:\M\c.mp4", 30);
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static Button StopButton(TestHost host) =>
        host.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "StopAnalysisButton");

    private static async Task Until(Func<bool> done)
    {
        for (var i = 0; i < 500 && !done(); i++)
        {
            await Task.Delay(10);
            Dispatcher.UIThread.RunJobs();
        }

        Assert.True(done());
    }

    [AvaloniaFact]
    public void The_button_shows_only_while_analysing_next_to_the_status()
    {
        var host = Holding();
        Assert.True(StopButton(host).IsEffectivelyVisible);
        var text = host.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "AnalysisText");
        Assert.True(StopButton(host).TranslatePoint(default, host.Window)!.Value.X > text.TranslatePoint(default, host.Window)!.Value.X);

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.False(StopButton(host).IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public async Task Stop_ends_the_wait_at_once_cancels_every_analysis_and_says_how_many()
    {
        var host = Holding();
        var files = host.ViewModel.Files;
        Assert.True(files.IsAnalysing);

        files.StopAnalysisCommand.Execute(null);

        Assert.False(files.IsAnalysing);
        Assert.Equal("3 files: analysis stopped", files.StoppedText);
        await host.Probes.WhenIdle.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(0, host.Probes.ActiveCount);
        Assert.Contains("Analysis stopped", files.Rows.First(r => r.Name == "a.mp4").RowTip);
        host.Prober.Release();
    }

    [AvaloniaFact]
    public void Values_already_read_stay_after_a_stop()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 10);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        var codec = files.Rows.First(r => r.Name == "a.mp4").CellFor(ListColumn.VideoCodec).Text;
        host.Lister.File(@"D:\M2\b.mp4", 20);
        host.Prober.Hold = true;
        host.Import(@"D:\M2");
        Dispatcher.UIThread.RunJobs();

        files.StopAnalysisCommand.Execute(null);

        Assert.Equal(codec, files.Rows.First(r => r.Name == "a.mp4").CellFor(ListColumn.VideoCodec).Text);
        Assert.Equal("1 file: analysis stopped", files.StoppedText);
        host.Prober.Release();
    }

    [AvaloniaFact]
    public void Analyse_again_after_a_stop_reads_the_file_and_the_note_goes()
    {
        var host = Holding();
        var files = host.ViewModel.Files;
        files.StopAnalysisCommand.Execute(null);
        host.Prober.Hold = false;

        files.SelectedRow = files.Rows.First(r => r.Name == "a.mp4");
        files.AnalyseRowAgainCommand.Execute(null);
        TestHost.RunUntil(() => files.WhenAnalysedAgainSent.IsCompleted);
        host.SettleAnalysis();

        Assert.Equal("2 files: analysis stopped", files.StoppedText);
        Assert.False(files.IsAnalysing);
        Assert.NotEqual("", files.Rows.First(r => r.Name == "a.mp4").CellFor(ListColumn.VideoCodec).Text);
    }

    [AvaloniaFact]
    public void A_size_read_running_when_stop_is_pressed_starts_no_analysis()
    {
        var host = Holding();
        var files = host.ViewModel.Files;
        files.StopAnalysisCommand.Execute(null);
        host.Prober.Hold = true;
        files.SelectedRow = files.Rows.First(r => r.Name == "a.mp4");

        files.AnalyseRowAgainCommand.Execute(null);
        files.StopAnalysisCommand.Execute(null);
        TestHost.RunUntil(() => files.WhenAnalysedAgainSent.IsCompleted);
        Dispatcher.UIThread.RunJobs();

        Assert.False(files.IsAnalysing);
        Assert.Equal(0, host.Probes.ActiveCount);
        Assert.Equal("3 files: analysis stopped", files.StoppedText);
        host.Prober.Release();
    }

    [AvaloniaFact]
    public void A_later_import_is_analysed_as_usual()
    {
        var host = Holding();
        var files = host.ViewModel.Files;
        files.StopAnalysisCommand.Execute(null);
        host.Prober.Hold = false;

        host.Lister.File(@"D:\N\new.mp4", 40);
        host.Import(@"D:\N");
        host.SettleAnalysis();

        Assert.NotEqual("", files.Rows.First(r => r.Name == "new.mp4").CellFor(ListColumn.VideoCodec).Text);
        Assert.Equal("3 files: analysis stopped", files.StoppedText);
    }

    [AvaloniaFact]
    public void Clearing_the_list_after_a_stop_clears_the_note()
    {
        var host = Holding();
        var files = host.ViewModel.Files;
        files.StopAnalysisCommand.Execute(null);

        files.RequestClearCommand.Execute(null);
        files.ConfirmClearCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("", files.StoppedText);
        host.Prober.Release();
    }

    [AvaloniaFact]
    public void A_stopped_file_is_not_decided_and_not_rejected()
    {
        var host = new TestHost(savedSettings: s => s with
        {
            Highlight = new SeekAndDecode.Core.Media.HighlightSettings
            {
                Groups = new([new("A", true, "#66E04C", new([new(SeekAndDecode.Core.Media.MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "")]))]),
            },
        });
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 10);
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Dispatcher.UIThread.RunJobs();
        var files = host.ViewModel.Files;

        files.StopAnalysisCommand.Execute(null);

        Assert.Equal(Avalonia.Media.Brushes.Transparent, files.Rows.First(r => r.Name == "a.mp4").RowBackground);
        host.Prober.Release();
    }

    [AvaloniaFact]
    public async Task A_file_waiting_for_an_analysis_nobody_runs_is_sent_again_after_two_checks()
    {
        var host = Holding();
        var files = host.ViewModel.Files;

        // What a lost analysis looks like: the list still waits, the analysis knows nothing about the file
        host.Probes.Cancel(@"D:\M\a.mp4");
        await Until(() => !host.Probes.IsActive(@"D:\M\a.mp4"));
        var started = host.Prober.FreshStarted.Count;

        files.CheckAnalysisIsRunning(); // seen once: a command may be between two steps
        Assert.False(host.Probes.IsActive(@"D:\M\a.mp4"));
        files.CheckAnalysisIsRunning();

        Assert.True(host.Probes.IsActive(@"D:\M\a.mp4"));
        await Until(() => host.Prober.FreshStarted.Count > started);
        Assert.Contains(host.Log.Entries, e => e.Message.Contains("nobody was running", StringComparison.Ordinal));
        host.Prober.Release();
        host.SettleAnalysis();
        Assert.False(files.IsAnalysing);
    }

    [AvaloniaFact]
    public void A_file_lost_twice_is_marked_as_failed_so_the_status_ends()
    {
        var host = Holding();
        var files = host.ViewModel.Files;
        host.Probes.Cancel(@"D:\M\a.mp4");
        files.CheckAnalysisIsRunning();
        files.CheckAnalysisIsRunning();
        host.Probes.Cancel(@"D:\M\a.mp4");
        files.CheckAnalysisIsRunning();
        files.CheckAnalysisIsRunning();

        Assert.Contains("was lost", files.Rows.First(r => r.Name == "a.mp4").ProbeErrorTip);
        Assert.Contains("1 file could not be read", files.AnalysisProblemText);
        host.Prober.Release();
    }

    [AvaloniaFact]
    public void The_check_leaves_alone_files_really_being_analysed()
    {
        var host = Holding();
        var files = host.ViewModel.Files;
        var active = host.Probes.ActiveCount;

        files.CheckAnalysisIsRunning();
        files.CheckAnalysisIsRunning();
        files.CheckAnalysisIsRunning();

        Assert.Equal(active, host.Probes.ActiveCount);
        Assert.DoesNotContain(host.Log.Entries, e => e.Message.Contains("nobody was running", StringComparison.Ordinal));
        host.Prober.Release();
    }

    [AvaloniaFact]
    public void Saved_servers_and_saved_paths_are_there_also_with_nothing_saved()
    {
        var host = new TestHost();
        host.Window.Show();
        var files = host.ViewModel.Files;

        files.ShowImportPathCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var servers = host.Window.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "SavedServersBox");
        var paths = host.Window.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "SavedPathsBox");
        Assert.True(servers.IsEffectivelyVisible);
        Assert.True(paths.IsEffectivelyVisible);
        Assert.StartsWith("No server saved", servers.PlaceholderText, StringComparison.Ordinal);
        Assert.StartsWith("No path saved", paths.PlaceholderText, StringComparison.Ordinal);
    }
}
