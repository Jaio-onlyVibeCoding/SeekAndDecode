using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.UI.Tests;

/// <summary>Log panel (spec/70 "Log panel", user 2026-11-04): Log button, docked a quarter, detachable, level and search filters, live.</summary>
public class LogPanelTests
{
    private const string Tail =
        "2026-11-04 11:59:00.000 +01:00 [INFO ] 1 Seek and Decode starting.\n"
        + "2026-11-04 11:59:01.000 +01:00 [WARN ] 1 Import: 2 files skipped.\n"
        + "2026-11-04 11:59:02.000 +01:00 [ERROR] 1 Rename failed.\n"
        + "    System.IO.IOException: The process cannot access the file\n";

    private static TestHost Open()
    {
        var host = new TestHost();
        host.Log.Tail = Tail;
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static T Find<T>(Control root, string name)
        where T : Control =>
        root.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void Click(Button button)
    {
        button.Command!.Execute(button.CommandParameter);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_Log_button_opens_the_log_docked_on_a_quarter_of_the_main_area_and_closes_it()
    {
        var host = Open();
        var log = host.ViewModel.Log;
        var toggle = Find<ToggleButton>(host.Window, "LogToggle");
        var dock = Find<Border>(host.Window, "LogDock");
        Assert.False(dock.IsVisible);

        Click(toggle);

        Assert.True(log.IsOpen);
        Assert.True(toggle.IsChecked);
        Assert.True(dock.IsVisible);
        Assert.Equal(1, host.Log.Following);
        Assert.Equal(["Seek and Decode starting.", "Import: 2 files skipped.", "Rename failed.\nSystem.IO.IOException: The process cannot access the file"],
            log.Shown.Take(3).Select(e => e.Message)); // the app may add its own entries right after
        Assert.EndsWith(" entries", log.CountText, StringComparison.Ordinal);
        var page = Find<ContentControl>(host.Window, "PageHost");
        var total = dock.Bounds.Height + page.Bounds.Height;
        Assert.InRange(dock.Bounds.Height / total, 0.22, 0.28);

        Click(toggle);

        Assert.False(log.IsOpen);
        Assert.False(toggle.IsChecked);
        Assert.False(dock.IsVisible);
        Assert.Equal(0, host.Log.Following); // closed: the log is not followed
        Assert.Empty(log.Shown);
        host.Window.Close(); // closes a detached log window too and stops the panel
    }

    [AvaloniaFact]
    public void New_entries_appear_while_the_app_works()
    {
        var host = Open();
        var log = host.ViewModel.Log;
        log.ToggleCommand.Execute(null);

        host.Log.Error("ffmpeg failed", new InvalidOperationException("exit code 1"));
        host.Log.Info("Renamed: a.mp4 -> b.mp4");
        log.Pump(); // the panel takes new entries every 250 ms (a timer the headless tests do not wait for)
        Assert.Equal(5, log.Shown.Count);

        Assert.Equal("ffmpeg failed\nSystem.InvalidOperationException: exit code 1", log.Shown[3].Message);
        Assert.Equal("Renamed: a.mp4 -> b.mp4", log.Shown[4].Message);
        Assert.True(log.Shown[3].IsError);
        host.Window.Close(); // closes a detached log window too and stops the panel
    }

    [AvaloniaFact]
    public void Level_and_search_show_only_the_matching_entries()
    {
        var host = Open();
        var log = host.ViewModel.Log;
        log.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var level = Find<ComboBox>(host.Window, "LogLevelBox");
        Assert.Equal(["All", "Warnings and errors", "Errors only"], level.Items.Cast<string>());

        level.SelectedIndex = 1;
        Assert.Equal(["WARN", "ERROR"], log.Shown.Select(e => e.LevelText));
        Assert.StartsWith("2 of ", log.CountText, StringComparison.Ordinal);

        level.SelectedIndex = 2;
        Assert.Equal(["ERROR"], log.Shown.Select(e => e.LevelText));

        // A new warning stays hidden with "Errors only"; it shows with "All"
        host.Log.Warn("Slow network share");
        log.Pump();
        Assert.Equal(["ERROR"], log.Shown.Select(e => e.LevelText)); // the app may log other entries meanwhile (INFO)
        level.SelectedIndex = 0;
        Assert.Contains(log.Shown, e => e.Message == "Slow network share");

        Find<TextBox>(host.Window, "LogSearchBox").Text = "skipped import";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["Import: 2 files skipped."], log.Shown.Select(e => e.Message));

        log.SearchText = "nothing like this";
        Assert.Empty(log.Shown);
        Assert.Equal("No entries match. Change the level or the search.", log.EmptyText);
        Assert.True(Find<TextBlock>(host.Window, "LogEmptyText").IsVisible);
        host.Window.Close(); // closes a detached log window too and stops the panel
    }

    [AvaloniaFact]
    public void Detach_moves_the_log_to_its_own_window_attach_puts_it_back_and_the_window_X_closes_it()
    {
        var host = Open();
        var log = host.ViewModel.Log;
        log.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Click(Find<Button>(Find<Border>(host.Window, "LogDock"), "LogDetachButton"));

        Assert.True(log.IsDetached);
        Assert.False(Find<Border>(host.Window, "LogDock").IsVisible);
        var window = host.Window.LogWindow;
        Assert.NotNull(window);
        Assert.True(window.IsVisible);
        Assert.Equal("Seek and Decode - Log", window.Title);
        Assert.True(log.Shown.Count >= 3);
        Assert.Equal("Attach", Find<Button>(window, "LogDetachButton").Content);
        Assert.True(host.Settings.Current.Ui.LogPanel.Detached);

        // Attach
        Click(Find<Button>(window, "LogDetachButton"));
        Assert.False(log.IsDetached);
        Assert.Null(host.Window.LogWindow);
        Assert.False(window.IsVisible);
        Assert.True(Find<Border>(host.Window, "LogDock").IsVisible);
        Assert.True(log.IsOpen);

        // Detach again, then the Log button closes the window
        log.ToggleDetachCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var second = host.Window.LogWindow!;
        Click(Find<ToggleButton>(host.Window, "LogToggle"));
        Assert.False(second.IsVisible);
        Assert.False(log.IsOpen);

        // Opening again remembers "detached"; the window X closes the log
        log.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        var third = host.Window.LogWindow!;
        third.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.False(log.IsOpen);
        Assert.Null(host.Window.LogWindow);
        Assert.False(Find<ToggleButton>(host.Window, "LogToggle").IsChecked);
        Assert.Equal(0, host.Log.Following);
        host.Window.Close(); // closes a detached log window too and stops the panel
    }

    [AvaloniaFact]
    public void A_page_dialog_takes_the_whole_main_area_over_the_docked_log()
    {
        var host = Open();
        var log = host.ViewModel.Log;
        log.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        host.ViewModel.Files.ShowImportPathCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(host.ViewModel.IsPageDialogOpen);
        Assert.False(Find<Border>(host.Window, "LogDock").IsVisible);

        host.ViewModel.Files.CancelImportPathCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Border>(host.Window, "LogDock").IsVisible);
        Assert.True(log.IsOpen);
        host.Window.Close(); // closes a detached log window too and stops the panel
    }

    [AvaloniaFact]
    public void The_newest_entries_are_in_view_when_the_log_opens_docked_or_detached()
    {
        var host = Open();
        var log = host.ViewModel.Log;
        host.Log.Tail = string.Concat(Enumerable.Range(0, 300).Select(i => $"2026-11-04 11:00:00.000 +01:00 [INFO ] 1 entry {i}\n"));
        log.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        AssertAtBottom(Find<ListBox>(Find<Border>(host.Window, "LogDock"), "LogList"));

        log.ToggleDetachCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        AssertAtBottom(Find<ListBox>(host.Window.LogWindow!, "LogList"));
        log.ToggleCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        host.Window.Close(); // closes a detached log window too and stops the panel
    }

    private static void AssertAtBottom(ListBox list)
    {
        var scroller = (ScrollViewer)list.Scroll!;
        Assert.True(scroller.Extent.Height > scroller.Viewport.Height, "the list must be long enough to scroll");
        Assert.True(scroller.Offset.Y + scroller.Viewport.Height >= scroller.Extent.Height - 2,
            $"not at the bottom: offset {scroller.Offset.Y}, viewport {scroller.Viewport.Height}, extent {scroller.Extent.Height}");
    }

    [AvaloniaFact]
    public void Only_the_newest_entries_are_kept_in_memory()
    {
        var host = Open();
        var log = host.ViewModel.Log;
        log.ToggleCommand.Execute(null);

        for (var i = 0; i < LogPanelViewModel.MaxEntries + 20; i++)
        {
            host.Log.Write(LogLevel.Info, $"entry {i}");
        }

        log.Pump();
        Assert.Equal(LogPanelViewModel.MaxEntries, log.Shown.Count);
        Assert.Contains(log.Shown, e => e.Message == $"entry {LogPanelViewModel.MaxEntries + 19}");
        Assert.DoesNotContain(log.Shown, e => e.Message == "entry 0"); // the oldest went (the app may log its own entries meanwhile)
        host.Window.Close(); // closes a detached log window too and stops the panel
    }
}
