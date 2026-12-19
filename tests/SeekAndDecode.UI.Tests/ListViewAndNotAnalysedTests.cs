using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>The views of the list; files without values are always listed (spec/30).</summary>
public class ListViewAndNotAnalysedTests
{
    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static TestHost Sample(bool hold = false, Func<AppSettings, AppSettings>? settings = null)
    {
        var host = new TestHost(savedSettings: settings);
        host.Window.Show();
        host.Lister.File(@"D:\M\Sub\good.mp4", 1000).File(@"D:\M\corrupt.mp4", 2000);
        host.Prober.Results[@"D:\M\Sub\good.mp4"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "H.264" };
        host.Prober.Hold = hold;
        host.Import(@"D:\M");
        host.SettleAnalysis();
        return host;
    }

    [AvaloniaFact]
    public void Files_only_shows_no_folder_and_the_choice_is_saved_and_loaded()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Assert.Equal("Full Path", Find<ComboBox>(host, "ListViewCombo").SelectedItem?.ToString());
        Assert.Contains(files.Rows, r => r.IsFolder);

        Find<ComboBox>(host, "ListViewCombo").SelectedItem = FilesPageViewModel.ListViewChoices[2];
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(files.Rows, r => r.IsFolder);
        Assert.Equal(2, files.Rows.Count);
        Assert.Equal(ListViewMode.FilesOnly, host.Settings.Current.Ui.ListView);
        Assert.Equal("Files only", Find<ComboBox>(host, "ListViewCombo").SelectedItem?.ToString());

        var next = new TestHost(savedSettings: s => s with { Ui = s.Ui with { ListView = ListViewMode.FilesOnly } });
        next.Window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("Files only", Find<ComboBox>(next, "ListViewCombo").SelectedItem?.ToString());
    }

    [AvaloniaFact]
    public void Files_without_values_are_always_listed_and_the_problem_is_reported()
    {
        // The "Not analysed" switch left the app (decision M6-4): nothing hides a file because it has no values
        var host = Sample();
        var files = host.ViewModel.Files;

        Assert.Contains(files.Rows, r => r.Name == "corrupt.mp4");
        Assert.Contains(files.Rows, r => r.Name == "good.mp4");
        Assert.Equal("1 file could not be read", files.AnalysisProblemText);
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Text == "No files with values yet");
    }

    [AvaloniaFact]
    public void Selected_shows_the_checked_files_first_and_a_check_moves_the_row_at_once()
    {
        var host = new TestHost();
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 100).File(@"D:\M\b.mp4", 300).File(@"D:\M\Sub\c.mp4", 200);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        Find<ComboBox>(host, "ListViewCombo").SelectedItem = FilesPageViewModel.ListViewChoices.Single(c => c.Value == ListViewMode.Selected);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ListViewMode.Selected, host.Settings.Current.Ui.ListView);
        Assert.DoesNotContain(files.Rows, r => r.IsFolder);
        var start = files.Rows.Select(r => r.Name).ToList(); // the list's own order (no column sort chosen)
        string[] Expected(params string[] checkedNames) => [.. start.Where(checkedNames.Contains), .. start.Where(n => !checkedNames.Contains(n))];

        files.Rows.Single(r => r.Name == "c.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Expected("c.mp4"), files.Rows.Select(r => r.Name));
        Assert.Equal("c.mp4", files.Rows[0].Name);

        files.Rows.Single(r => r.Name == "b.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Expected("c.mp4", "b.mp4"), files.Rows.Select(r => r.Name));

        files.Rows.Single(r => r.Name == "c.mp4").CheckBoxValue = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(Expected("b.mp4"), files.Rows.Select(r => r.Name));
        Assert.Equal(1, files.List.CheckedCount);
    }

    [AvaloniaFact]
    public void In_selected_a_check_keeps_the_row_models_and_shift_click_takes_the_range_as_it_was_seen()
    {
        var host = new TestHost();
        host.Window.Show();
        foreach (var name in new[] { "a", "b", "c", "d", "e", "f" })
        {
            host.Lister.File($@"D:\M\{name}.mp4", 100);
        }

        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        files.Sort = new ListSort(ListColumn.Name);
        files.ListView = ListViewMode.Selected;
        Dispatcher.UIThread.RunJobs();
        var models = files.Rows.ToList();
        Assert.Equal(["a.mp4", "b.mp4", "c.mp4", "d.mp4", "e.mp4", "f.mp4"], models.Select(r => r.Name));

        // A check moves the row: the same row objects, the moved one at the top
        files.Rows.Single(r => r.Name == "c.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["c.mp4", "a.mp4", "b.mp4", "d.mp4", "e.mp4", "f.mp4"], files.Rows.Select(r => r.Name));
        Assert.All(files.Rows, r => Assert.Contains(r, models));

        // Shift + click on e: c to e as the list was at the first click, so a and b stay unchecked
        files.ExtendCheckRange = true;
        files.Rows.Single(r => r.Name == "e.mp4").CheckBoxValue = true;
        files.ExtendCheckRange = false;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["c.mp4", "d.mp4", "e.mp4"], files.List.Files.Where(f => f.IsChecked).Select(f => f.Name).Order(StringComparer.Ordinal));
        Assert.Equal(["c.mp4", "d.mp4", "e.mp4", "a.mp4", "b.mp4", "f.mp4"], files.Rows.Select(r => r.Name));
    }
}
