using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.UI.Tests;

/// <summary>A click on a column title sorts the list (spec/30).</summary>
public class SortTests
{
    private static TestHost Sample()
    {
        var host = new TestHost();
        host.Window.Width = 1400;
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 300).File(@"D:\M\b.mp4", 100).File(@"D:\M\c.mp4", 200);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static string[] Names(FilesPageViewModel files) => [.. files.Rows.Where(r => r.IsFile).Select(r => r.Name)];

    private static ColumnHeaderPanel Header(TestHost host) => host.Window.GetVisualDescendants().OfType<ColumnHeaderPanel>().Single();

    private static TextBlock Title(TestHost host, string startsWith) =>
        Header(host).Children.OfType<TextBlock>().First(t => t.Text!.StartsWith(startsWith, StringComparison.Ordinal));

    private static void Click(TestHost host, Control target, MouseButton button = MouseButton.Left)
    {
        var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseMove(point);
        host.Window.MouseDown(point, button);
        host.Window.MouseUp(point, button);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Clicks_on_a_title_go_lowest_first_highest_first_then_the_original_order_with_an_arrow()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Assert.Equal(["a.mp4", "b.mp4", "c.mp4"], Names(files));

        Click(host, Title(host, "Size"));
        Assert.Equal(["b.mp4", "c.mp4", "a.mp4"], Names(files));
        Assert.Equal("Size \u2191", Title(host, "Size").Text);

        Click(host, Title(host, "Size"));
        Assert.Equal(["a.mp4", "c.mp4", "b.mp4"], Names(files));
        Assert.Equal("Size \u2193", Title(host, "Size").Text);

        Click(host, Title(host, "Size"));
        Assert.Equal(["a.mp4", "b.mp4", "c.mp4"], Names(files));
        Assert.Equal("Size", Title(host, "Size").Text);
    }

    [AvaloniaFact]
    public void The_order_is_saved_and_loaded()
    {
        var host = Sample();
        host.ViewModel.Files.SortByColumn(ListColumn.Size);
        Assert.Equal(new ListSort(ListColumn.Size), host.Settings.Current.Ui.Sort);

        var next = new TestHost(savedSettings: s => s with { Ui = s.Ui with { Sort = new ListSort(ListColumn.Size, true) } });
        next.Window.Show();
        next.Lister.File(@"D:\M\a.mp4", 300).File(@"D:\M\b.mp4", 100);
        next.Import(@"D:\M");

        Assert.Equal(["a.mp4", "b.mp4"], Names(next.ViewModel.Files));
        Assert.Equal("Size \u2193", Title(next, "Size").Text);
    }

    [AvaloniaFact]
    public void Turning_off_the_column_in_use_goes_back_to_the_original_order()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.SortByColumn(ListColumn.Size);

        files.ColumnChoices.Single(c => c.Column == ListColumn.Size).IsVisible = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Null(files.Sort);
        Assert.Null(host.Settings.Current.Ui.Sort);
        Assert.Equal(["a.mp4", "b.mp4", "c.mp4"], Names(files));
    }

    [AvaloniaFact]
    public void The_right_click_on_a_title_does_not_sort_and_a_drag_handle_does_not_either()
    {
        var host = Sample();
        var files = host.ViewModel.Files;

        Click(host, Title(host, "Size"), MouseButton.Right);
        host.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ColumnHeaderArea").ContextMenu!.Close();
        Assert.Null(files.Sort);

        var grip = Header(host).Children.OfType<Avalonia.Controls.Primitives.Thumb>().First();
        Click(host, grip);
        Assert.Null(files.Sort);
    }

    [AvaloniaFact]
    public void Rows_move_as_values_arrive_and_the_selected_row_stays_selected()
    {
        var host = new TestHost();
        host.Window.Width = 1400;
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4").File(@"D:\M\b.mp4");
        host.Prober.Results[@"D:\M\a.mp4"] = new MediaInfo { Kind = MediaKind.Video, FrameRate = 50 };
        host.Prober.Results[@"D:\M\b.mp4"] = new MediaInfo { Kind = MediaKind.Video, FrameRate = 25 };
        var files = host.ViewModel.Files;
        files.SortByColumn(ListColumn.FrameRate);
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Assert.Equal(["a.mp4", "b.mp4"], Names(files));
        files.SelectedRow = files.Rows.First(r => r.Name == "a.mp4");

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.Equal(["b.mp4", "a.mp4"], Names(files));
        Assert.Equal("a.mp4", files.SelectedRow?.Name);
    }

    [AvaloniaFact]
    public void A_change_of_order_during_the_analysis_does_not_scroll_the_list_to_the_selected_row()
    {
        var host = new TestHost();
        host.Window.Width = 1400;
        host.Window.Height = 700;
        host.Window.Show();
        for (var i = 0; i < 300; i++)
        {
            var path = $@"D:\M\f{i:000}.mp4";
            host.Lister.File(path);
            host.Prober.Results[path] = new MediaInfo { Kind = MediaKind.Video, FrameRate = 1000 - i };
        }

        var files = host.ViewModel.Files;
        files.SortByColumn(ListColumn.FrameRate);
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Dispatcher.UIThread.RunJobs();
        files.SelectedRow = files.Rows.First(r => r.Name == "f000.mp4");
        Dispatcher.UIThread.RunJobs();
        var scroller = host.Window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FileList").GetVisualDescendants().OfType<ScrollViewer>().First();
        scroller.Offset = new Vector(0, 2000);
        Dispatcher.UIThread.RunJobs();
        var before = scroller.Offset.Y;
        Assert.True(before > 1000);

        host.Prober.Hold = false;
        host.SettleAnalysis();
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("f000.mp4", files.SelectedRow?.Name);
        Assert.Equal("f299.mp4", files.Rows.First(r => r.IsFile).Name);
        Assert.InRange(scroller.Offset.Y, before - 1, before + 1);
    }

    [AvaloniaFact]
    public void Sorting_fifty_thousand_analysed_files_stays_short()
    {
        var host = new TestHost();
        host.Window.Show();
        for (var i = 0; i < 50_000; i++)
        {
            host.Lister.File($@"D:\Big\clip {i}.mp4", 1_000_000 + (i * 7 % 1000));
        }

        var files = host.ViewModel.Files;
        files.ListView = ListViewMode.FilesOnly;
        host.Import(@"D:\Big");
        host.SettleAnalysis();
        Assert.Equal(50_000, files.List.FileCount);

        var watch = System.Diagnostics.Stopwatch.StartNew();
        files.SortByColumn(ListColumn.Size);
        watch.Stop();

        Assert.Equal(50_000, files.Rows.Count);
        Assert.True(watch.ElapsedMilliseconds < 1500, $"sorting took {watch.ElapsedMilliseconds} ms");
    }
}
