using Avalonia;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.UI.Tests;

/// <summary>Analyse again (spec/40): a file replaced on disk shows its new values and size.</summary>
public class AnalyseAgainTests
{
    private static TestHost Sample()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\Sub\a.mp4", 1000);
        host.Lister.File(@"D:\M\Sub\b.mp4", 2000);
        host.Lister.File(@"D:\M\c.mp4", 4000);
        foreach (var name in new[] { @"D:\M\Sub\a.mp4", @"D:\M\Sub\b.mp4", @"D:\M\c.mp4" })
        {
            host.Prober.Results[name] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "H.264", Width = 1280, Height = 720 };
        }

        host.Import(@"D:\M");
        host.SettleAnalysis();
        return host;
    }

    private static FileRowViewModel Row(FilesPageViewModel files, string name) => files.Rows.First(r => r.Name == name);

    private static void Finish(TestHost host)
    {
        TestHost.RunUntil(() => host.ViewModel.Files.WhenAnalysedAgainSent.IsCompleted);
        host.SettleAnalysis();
    }

    [AvaloniaFact]
    public void A_replaced_file_shows_its_new_values_and_size_and_the_totals_follow()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Assert.Equal("H.264", Row(files, "a.mp4").CellFor(ListColumn.VideoCodec).Text);
        var started = host.Prober.Started.Count;

        host.Prober.Results[@"D:\M\Sub\a.mp4"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "HAP", Width = 3840, Height = 2160 };
        host.Lister.File(@"D:\M\Sub\a.mp4", 9000);
        files.SelectedRow = Row(files, "a.mp4");
        files.AnalyseRowAgainCommand.Execute(null);
        Finish(host);

        Assert.Equal(started + 1, host.Prober.Started.Count);
        Assert.Equal("HAP", Row(files, "a.mp4").CellFor(ListColumn.VideoCodec).Text);
        Assert.Equal("3840x2160", Row(files, "a.mp4").CellFor(ListColumn.Resolution).Text);
        Assert.Equal(9000, files.List.FindFile(@"D:\M\Sub\a.mp4")!.Size);
        Assert.Equal(15000, files.List.TotalBytes);
        Assert.Equal(11000, ((FolderNode)Row(files, "Sub").Node).TotalBytes);
    }

    [AvaloniaFact]
    public void While_it_runs_the_cells_are_empty_and_the_status_bar_says_analysing()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Prober.Hold = true;

        files.SelectedRow = Row(files, "c.mp4");
        files.AnalyseRowAgainCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("", Row(files, "c.mp4").CellFor(ListColumn.VideoCodec).Text);
        Assert.True(files.IsAnalysing);
        Assert.Contains("Analysing", files.AnalysisText, StringComparison.Ordinal);

        host.Prober.Hold = false;
        Finish(host);
        Assert.False(files.IsAnalysing);
        Assert.Equal("H.264", Row(files, "c.mp4").CellFor(ListColumn.VideoCodec).Text);
    }

    [AvaloniaFact]
    public void A_folder_row_analyses_all_its_files_again()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var started = host.Prober.Started.Count;

        files.SelectedRow = Row(files, "Sub");
        files.AnalyseRowAgainCommand.Execute(null);
        Finish(host);

        Assert.Equal(started + 2, host.Prober.Started.Count);
    }

    [AvaloniaFact]
    public void The_edit_menu_analyses_only_the_checked_files_and_asks_to_check_when_none_is()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var started = host.Prober.Started.Count;

        files.AnalyseCheckedAgainCommand.Execute(null);
        Assert.Equal("Check the files to analyse first.", files.RenameNotice);
        Assert.Equal(started, host.Prober.Started.Count);

        Row(files, "b.mp4").CheckBoxValue = true;
        files.AnalyseCheckedAgainCommand.Execute(null);
        Finish(host);

        Assert.Equal(started + 1, host.Prober.Started.Count);
    }

    [AvaloniaFact]
    public void A_file_that_is_gone_keeps_its_row_with_the_reason()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Lister.Missing(@"D:\M\c.mp4", SkipReason.NotFound);

        files.SelectedRow = Row(files, "c.mp4");
        files.AnalyseRowAgainCommand.Execute(null);
        Finish(host);

        var row = Row(files, "c.mp4");
        Assert.True(row.HasProbeError);
        Assert.Contains("fake NotFound", row.ProbeErrorTip, StringComparison.Ordinal);
        Assert.Equal("1 file could not be read", files.AnalysisProblemText);
    }

    private static Avalonia.Controls.Button SelectedButton(TestHost host) =>
        host.Window.GetVisualDescendants().OfType<Avalonia.Controls.Button>().First(b => b.Name == "AnalyseSelectedButton");

    private static void Click(TestHost host, Avalonia.Controls.Control control)
    {
        var centre = control.TranslatePoint(new Avalonia.Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(centre, Avalonia.Input.MouseButton.Left);
        host.Window.MouseUp(centre, Avalonia.Input.MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ClickCheckBox(TestHost host, FilesPageViewModel files, string name)
    {
        host.Window.UpdateLayout();
        var list = host.Window.GetVisualDescendants().OfType<Avalonia.Controls.ListBox>().First(l => l.Name == "FileList");
        var container = list.ContainerFromIndex(files.Rows.IndexOf(Row(files, name))) ?? throw new InvalidOperationException("row not realised");
        Click(host, container.GetVisualDescendants().OfType<Avalonia.Controls.CheckBox>().First());
    }

    /// <summary>A list in order, a file in timeout, the others still waiting, a real click on the check box, then on the button.</summary>
    [AvaloniaFact]
    public void A_check_mark_on_a_timed_out_row_then_a_click_on_the_button_reads_it_with_a_sorted_list_during_an_analysis()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 10).File(@"D:\M\slow.mov", 20);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        files.SortByColumn(ListColumn.Resolution);
        Dispatcher.UIThread.RunJobs();
        host.Lister.File(@"D:\N\b.mp4", 30).File(@"D:\N\c.mp4", 40);
        host.Prober.Hold = true;
        host.Import(@"D:\N");
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.IsAnalysing);

        ClickCheckBox(host, files, "slow.mov");
        Assert.True(SelectedButton(host).IsEnabled);
        Click(host, SelectedButton(host));
        TestHost.RunUntil(() => files.WhenAnalysedAgainSent.IsCompleted);

        TestHost.RunUntil(() => host.Prober.FreshStarted.Contains(@"D:\M\slow.mov"));
        Assert.Contains(host.Log.Entries, e => e.Message == @"Analyse again: D:\M\slow.mov");
        host.Prober.Release();
        host.SettleAnalysis();
    }

    [AvaloniaFact]
    public void The_button_reads_the_checked_files_already_analysed_and_not_the_highlighted_row()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Row(files, "a.mp4").CheckBoxValue = true;
        Row(files, "b.mp4").CheckBoxValue = true;
        files.SelectedRow = Row(files, "c.mp4");
        Dispatcher.UIThread.RunJobs();

        SelectedButton(host).Command!.Execute(null);
        Finish(host);

        Assert.Equal([@"D:\M\Sub\a.mp4", @"D:\M\Sub\b.mp4"], host.Prober.FreshStarted.Order());
    }

    [AvaloniaFact]
    public void A_folder_check_box_reads_all_its_files()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Row(files, "Sub").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();

        SelectedButton(host).Command!.Execute(null);
        Finish(host);

        Assert.Equal([@"D:\M\Sub\a.mp4", @"D:\M\Sub\b.mp4"], host.Prober.FreshStarted.Order());
    }

    [AvaloniaFact]
    public void Right_click_analyse_again_still_reads_the_row_under_the_pointer_without_any_check_mark()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.SelectedRow = Row(files, "c.mp4");

        files.AnalyseRowAgainCommand.Execute(null);
        Finish(host);

        Assert.Equal([@"D:\M\c.mp4"], host.Prober.FreshStarted);
    }

    [AvaloniaFact]
    public void Only_the_selected_row_has_the_outline_and_nothing_in_the_row_moves()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        host.Window.UpdateLayout();
        var list = host.Window.GetVisualDescendants().OfType<Avalonia.Controls.ListBox>().First(l => l.Name == "FileList");
        Avalonia.Controls.Control Container(string name) => list.ContainerFromIndex(files.Rows.IndexOf(Row(files, name)))!;
        Avalonia.Controls.Border Outline(string name) => Container(name).GetVisualDescendants().OfType<Avalonia.Controls.Border>().First(b => b.Classes.Contains("rowOutline"));
        Point BoxAt(string name)
        {
            var box = Container(name).GetVisualDescendants().OfType<Avalonia.Controls.CheckBox>().First();
            return box.TranslatePoint(default, Container(name))!.Value;
        }

        var before = BoxAt("a.mp4");
        Assert.Equal(default, Outline("a.mp4").BorderThickness);

        files.SelectedRow = Row(files, "a.mp4");
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        Assert.Equal(new Thickness(2), Outline("a.mp4").BorderThickness);
        Assert.Equal(default, Outline("c.mp4").BorderThickness);
        Assert.Equal(before, BoxAt("a.mp4"));
        Assert.Equal(Container("a.mp4").Bounds.Width, Outline("a.mp4").Bounds.Width);
    }

    [Fact]
    public void The_outline_stands_out_on_every_group_colour_and_on_a_rejected_row()
    {
        var list = Avalonia.Media.Color.Parse("#1E1F22"); // SadWindowBrush
        var outline = new Rgb(0xEC, 0xED, 0xEF); // SadTextBrush
        var rows = SeekAndDecode.Core.Media.HighlightSettings.Colors
            .Select(c => (Avalonia.Media.ISolidColorBrush)FileRowViewModel.GroupBrush(c.Hex))
            .Append((Avalonia.Media.ISolidColorBrush)FileRowViewModel.RejectedBrush);

        foreach (var brush in rows)
        {
            var c = brush.Color;
            var row = new Rgb(Mix(c.R, list.R, c.A), Mix(c.G, list.G, c.A), Mix(c.B, list.B, c.A));
            Assert.True(ColorMath.ContrastRatio(outline, row) >= 3, c.ToString());
        }

        static byte Mix(byte top, byte under, byte alpha) => (byte)(((top * alpha) + (under * (255 - alpha))) / 255);
    }
    [AvaloniaFact]
    public void The_Analyse_selected_button_needs_a_check_mark_and_reads_that_file_skipping_the_saved_results()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.SelectedRow = Row(files, "c.mp4"); // a highlighted row is not enough
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Assert.False(SelectedButton(host).IsEnabled);
        Assert.Empty(host.Prober.FreshStarted);

        Row(files, "a.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(SelectedButton(host).IsEnabled);

        SelectedButton(host).Command!.Execute(null);
        Finish(host);

        Assert.Equal([@"D:\M\Sub\a.mp4"], host.Prober.FreshStarted);
    }

    [AvaloniaFact]
    public void A_row_hidden_while_it_waits_comes_back_selected()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.FilterOnVideoCodec("H.264");
        files.SelectedRow = Row(files, "a.mp4");

        host.Prober.Hold = true;
        files.AnalyseRowAgainCommand.Execute(null);
        TestHost.RunUntil(() => files.WhenAnalysedAgainSent.IsCompleted);
        Assert.DoesNotContain(files.Rows, r => r.Name == "a.mp4");

        host.Prober.Hold = false;
        Finish(host);

        Assert.Same(Row(files, "a.mp4"), files.SelectedRow);
    }

    [AvaloniaFact]
    public void Another_row_selected_meanwhile_keeps_the_selection()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.FilterOnVideoCodec("H.264");
        files.SelectedRow = Row(files, "a.mp4");

        host.Prober.Hold = true;
        files.AnalyseRowAgainCommand.Execute(null);
        TestHost.RunUntil(() => files.WhenAnalysedAgainSent.IsCompleted);
        var other = Row(files, "c.mp4");
        files.SelectedRow = other;

        host.Prober.Hold = false;
        Finish(host);

        Assert.Same(other, files.SelectedRow);
    }

    [AvaloniaFact]
    public void Analyse_again_on_a_folder_reads_all_its_files_skipping_the_saved_results()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.SelectedRow = files.Rows.First(r => r.Name == "Sub");

        files.AnalyseRowAgainCommand.Execute(null);
        Finish(host);

        Assert.Equal([@"D:\M\Sub\a.mp4", @"D:\M\Sub\b.mp4"], host.Prober.FreshStarted.Order());
    }

    [AvaloniaFact]
    public void Analyse_again_without_a_row_says_what_to_do()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.SelectedRow = null;

        files.AnalyseRowAgainCommand.Execute(null);

        Assert.Equal("Select a file or a folder to analyse first.", files.RenameNotice);
        Assert.Empty(host.Prober.FreshStarted);
    }

    [AvaloniaFact]
    public void Analyse_checked_files_again_also_skips_the_saved_results()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Assert.Empty(host.Prober.FreshStarted); // an import may use them

        Row(files, "b.mp4").CheckBoxValue = true;
        files.AnalyseCheckedAgainCommand.Execute(null);
        Finish(host);

        Assert.Equal([@"D:\M\Sub\b.mp4"], host.Prober.FreshStarted);
    }
}
