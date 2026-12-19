using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// Watch folder changes of requests batch 2 (spec/30, decisions R2-1, R2-5, R2-6): IDs and the eye in the check box column, network folders
/// with change events and a 60 s safety reading, the "Log WF&lt;id&gt;" history, the "WF updates" view, the new-files sound.
/// </summary>
public class WatchFolderChangesUiTests
{
    private const string Folder = @"D:\Delivery";
    private const string Share = @"\\nas\ingest";

    private static (TestHost Host, FilesPageViewModel Files) Sample(params string[] files)
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        host.Lister.Dir(Folder).Dir(Share);
        foreach (var file in files)
        {
            host.Lister.File(file.Contains('\\', StringComparison.Ordinal) ? file : Folder + "\\" + file);
        }

        return (host, host.ViewModel.Files);
    }

    private static WatchFolderViewModel AddFolder(TestHost host, FilesPageViewModel files, string path = Folder)
    {
        host.Picker.WatchFolder = path;
        files.AddWatchFolderCommand.Execute(null);
        host.WaitForWatch();
        files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        return files.WatchFolders.Single(r => r.Path == path);
    }

    private static void Changed(TestHost host, string folder = Folder)
    {
        host.FolderChanges.Signal(folder);
        host.WatchTick(TimeSpan.FromMilliseconds(100));
        host.WatchTick(TimeSpan.FromSeconds(3));
        host.WaitForWatch();
        host.ViewModel.Files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static FileRowViewModel FolderRow(FilesPageViewModel files, string path) => files.Rows.Single(r => r.IsFolder && r.Node.Path == path);

    [AvaloniaFact]
    public void Folders_get_IDs_from_1_shown_in_the_panel_on_the_eye_and_on_their_Log_button_and_a_freed_ID_is_given_again()
    {
        var (host, files) = Sample("a.mp4", Share + @"\b.mov");
        var first = AddFolder(host, files);
        var second = AddFolder(host, files, Share);

        Assert.Equal([1, 2], files.WatchFolders.Select(r => r.Id));
        Assert.Equal([1, 2], host.Settings.Current.Watch.Folders.Select(f => f.Id));
        Assert.Equal("WF1", first.Tag);
        Assert.Contains(host.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "WatchTagText" && t.Text == "WF2");

        // The folder's open/close arrow sits under the Open/Close all folders icon and the eye takes the arrow's place, with the ID in its
        // corner, in the colour of the state (decision R5-2)
        var row = FolderRow(files, Folder);
        Assert.Equal("1", row.WatchIdText);
        Assert.Contains("WF1", row.WatchTip, StringComparison.Ordinal);
        var eye = host.Window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "WatchEyeIcon" && b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, row));
        var arrow = host.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "WatchFolderExpander" && b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, row));
        var expand = Find<Button>(host, "ExpandAllButton");
        var arrowCentre = arrow.TranslatePoint(new Avalonia.Point(arrow.Bounds.Width / 2, 0), host.Window)!.Value.X;
        var expandCentre = expand.TranslatePoint(new Avalonia.Point(expand.Bounds.Width / 2, 0), host.Window)!.Value.X;
        Assert.InRange(arrowCentre - expandCentre, -2, 2);
        Assert.True(eye.TranslatePoint(default, host.Window)!.Value.X > arrowCentre + 6);
        Assert.True(row.IsExpanded);
        arrow.Command!.Execute(arrow.CommandParameter);
        Dispatcher.UIThread.RunJobs();
        Assert.False(FolderRow(files, Folder).IsExpanded);
        arrow.Command!.Execute(FolderRow(files, Folder));
        Dispatcher.UIThread.RunJobs();
        row = FolderRow(files, Folder);
        eye = host.Window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "WatchEyeIcon" && b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, row));
        var badge = eye.GetVisualDescendants().OfType<TextBlock>().Single(b => b.Name == "WatchIdBadge");
        Assert.DoesNotContain("stopped", badge.Classes);
        Assert.True(host.Window.TryFindResource("SadOkBrush", out var green));
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)green!).Color, ((Avalonia.Media.ISolidColorBrush)badge.Foreground!).Color);
        first.Watching = false;
        host.WaitForWatch();
        Dispatcher.UIThread.RunJobs();
        Assert.Contains("stopped", badge.Classes);
        Assert.True(host.Window.TryFindResource("SadErrorBrush", out var red));
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)red!).Color, ((Avalonia.Media.ISolidColorBrush)badge.Foreground!).Color);
        Assert.Null(badge.Background); // no square behind the number (user 2026-11-15)

        // One "Log WF<id>" button per folder in the menu bar, left of Log, in the colour of the state
        var buttons = Find<ItemsControl>(host, "WatchLogButtons").GetVisualDescendants().OfType<Button>().ToList();
        Assert.Equal(["Log WF1", "Log WF2"], buttons.Select(b => b.Content as string));
        Assert.Contains("stopped", buttons[0].Classes);
        Assert.Contains("watching", buttons[1].Classes);
        var log = Find<ToggleButton>(host, "LogToggle");
        Assert.True(buttons[1].TranslatePoint(default, host.Window)!.Value.X < log.TranslatePoint(default, host.Window)!.Value.X);

        // Remove WF1: a new folder takes 1 again
        first.RemoveCommand.Execute(null);
        files.KeepWatchInListCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        host.Lister.Dir(@"D:\Other");
        var third = AddFolder(host, files, @"D:\Other");
        Assert.Equal(1, third.Id);
    }

    [AvaloniaFact]
    public void Watched_folders_go_down_the_list_panel_and_menu_bar_by_ID_WF1_first()
    {
        var (host, files) = Sample("a.mp4", Share + @"\b.mov");
        host.Lister.Dir(@"C:\Early").File(@"C:\Early\c.mp4");
        AddFolder(host, files, Share);          // WF1, although its name sorts after the others
        var delivery = AddFolder(host, files);  // WF2
        AddFolder(host, files, @"C:\Early");    // WF3

        Assert.Equal([Share, Folder, @"C:\Early"], files.Rows.Where(r => r.IsFolder).Select(r => r.Node.Path));

        // WF2 removed: the next folder takes 2 and goes back between WF1 and WF3, in the panel, the menu bar and the list
        delivery.RemoveCommand.Execute(null);
        files.KeepWatchInListCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        host.Lister.Dir(@"D:\Other").File(@"D:\Other\d.mp4");
        AddFolder(host, files, @"D:\Other");

        Assert.Equal([1, 2, 3], files.WatchFolders.Select(r => r.Id));
        Assert.Equal([1, 2, 3], host.Settings.Current.Watch.Folders.Select(f => f.Id));
        Assert.Equal(["Log WF1", "Log WF2", "Log WF3"],
            Find<ItemsControl>(host, "WatchLogButtons").GetVisualDescendants().OfType<Button>().Select(b => b.Content as string));
        Assert.Equal([Share, @"D:\Other", @"C:\Early", Folder], files.Rows.Where(r => r.IsFolder && r.Row.Depth == 0).Select(r => r.Node.Path));
    }

    [AvaloniaFact]
    public void A_network_folder_follows_change_events_is_read_every_60_seconds_and_is_watched_again_after_an_error()
    {
        var (host, files) = Sample(Share + @"\a.mov");
        var folder = AddFolder(host, files, Share);
        Assert.Contains(Share, host.FolderChanges.Watched);
        Assert.Equal("live + every 60 s", folder.ModeText);

        // A change event is enough, no need to wait for the 60 s
        host.Lister.File(Share + @"\b.mov");
        Changed(host, Share);
        Assert.Contains(files.Rows, r => r.Name == "b.mov");

        // Without events: read again after 60 s
        host.Lister.File(Share + @"\c.mov");
        host.WatchTick(TimeSpan.FromSeconds(30));
        host.WaitForWatch();
        Assert.DoesNotContain(files.Rows, r => r.Name == "c.mov");
        host.WatchTick(TimeSpan.FromSeconds(31));
        host.WaitForWatch();
        files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(files.Rows, r => r.Name == "c.mov");

        // The events fail (lost connection): read at the next tick and watched again with a new watcher
        host.Lister.File(Share + @"\d.mov");
        host.FolderChanges.Fail(Share);
        host.WatchTick(TimeSpan.FromSeconds(1));
        host.WaitForWatch();
        files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(files.Rows, r => r.Name == "d.mov");
        Assert.Contains(Share, host.FolderChanges.Watched);
        Assert.Contains(host.Log.Entries, e => e.Message.Contains("change events of " + Share + " failed", StringComparison.Ordinal));
    }

    [AvaloniaFact]
    public void A_share_that_refuses_change_events_is_read_every_60_seconds_and_says_so()
    {
        var (host, files) = Sample(Share + @"\a.mov");
        host.FolderChanges.Refused.Add(Share);

        var folder = AddFolder(host, files, Share);

        Assert.True(folder.EventsUnavailable);
        Assert.Equal("every 60 s", folder.ModeText);
        Assert.Contains("does not report its changes", folder.ModeTip, StringComparison.Ordinal);
        Assert.Equal("Watching", folder.StateText);
        host.Lister.File(Share + @"\b.mov");
        host.WatchTick(TimeSpan.FromSeconds(61));
        host.WaitForWatch();
        files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(files.Rows, r => r.Name == "b.mov");
    }

    [AvaloniaFact]
    public void Log_WF1_shows_the_history_of_the_folder_newest_first_kept_between_sessions_and_Clear_empties_it()
    {
        var (host, files) = Sample("a.mp4", "old.mp4");
        var folder = AddFolder(host, files);

        host.Lister.File(Folder + @"\new.mp4").Delete(Folder + @"\old.mp4");
        Changed(host);
        host.Lister.Delete(Folder + @"\a.mp4").File(Folder + @"\a.mp4", size: 5000);
        Changed(host);

        // The button in the menu bar opens it over the Files page, also from another page
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        Dispatcher.UIThread.RunJobs();
        Find<ItemsControl>(host, "WatchLogButtons").GetVisualDescendants().OfType<Button>().Single().Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(files, host.ViewModel.CurrentPage);
        Assert.True(files.IsWatchLogVisible);
        Assert.True(Find<Border>(host, "WatchLogDialog").IsVisible);
        Assert.Equal("WF1 Delivery: history", files.WatchLogTitle);
        Assert.Equal(
            [("Changed", "a.mp4"), ("Added", "new.mp4"), ("Gone", "old.mp4")],
            files.WatchLogRows.Select(r => (r.What, r.Name)));
        Assert.All(files.WatchLogRows, r => Assert.Equal(Folder, r.Folder));
        Assert.Matches(@"^\d{4}-\d\d-\d\d \d\d:\d\d:\d\d$", files.WatchLogRows[0].When);
        Assert.Contains("3 events", files.WatchLogCountText, StringComparison.Ordinal);
        Assert.True(host.ViewModel.IsPageDialogOpen);

        // Saved a little after the change; a new session shows it again
        files.FlushWatchLog();
        var saved = host.WatchLogs.Saved;
        Assert.Equal(3, Assert.Single(saved).Entries.Count);
        var next = new TestHost(
            savedSettings: _ => host.Settings.Current,
            listing: l => l.File(Folder + @"\a.mp4").File(Folder + @"\new.mp4"),
            savedWatchLog: saved);
        next.Window.Show();
        next.WaitForWatch();
        TestHost.RunUntil(() =>
        {
            next.ViewModel.Files.WatchFolders[0].ShowLogCommand.Execute(null);
            return next.ViewModel.Files.WatchLogRows.Count == 3;
        });

        // Clear empties it (and is saved), Close hides it
        files.ClearWatchLogCommand.Execute(null);
        Assert.Empty(files.WatchLogRows);
        Assert.False(files.ClearWatchLogCommand.CanExecute(null));
        Assert.Contains("No file was added", files.WatchLogCountText, StringComparison.Ordinal);
        files.FlushWatchLog();
        Assert.Empty(Assert.Single(host.WatchLogs.Saved).Entries);
        files.CloseWatchLogCommand.Execute(null);
        Assert.False(files.IsWatchLogVisible);

        // Removing the folder deletes its history
        folder.RemoveCommand.Execute(null);
        files.RemoveWatchFromListCommand.Execute(null);
        files.FlushWatchLog();
        Assert.Empty(host.WatchLogs.Saved);
    }

    [AvaloniaFact]
    public void The_history_is_updated_while_it_is_open_and_the_first_reading_is_not_logged()
    {
        var (host, files) = Sample("a.mp4");
        var folder = AddFolder(host, files);
        folder.ShowLogCommand.Execute(null);
        Assert.Empty(files.WatchLogRows);

        host.Lister.File(Folder + @"\b.mp4");
        Changed(host);

        Assert.Equal(("Added", "b.mp4"), (files.WatchLogRows.Single().What, files.WatchLogRows.Single().Name));
    }

    [AvaloniaFact]
    public void The_WF_updates_view_shows_only_new_files_keeps_a_seen_one_until_the_view_changes_and_says_when_there_are_none()
    {
        var (host, files) = Sample("a.mp4", Share + @"\x.mov");
        AddFolder(host, files);
        AddFolder(host, files, Share);
        Assert.Contains(FilesPageViewModel.ListViewChoices, c => c.Value == ListViewMode.WatchUpdates && c.Label == "WF updates");

        files.ListView = ListViewMode.WatchUpdates;
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(files.Rows);
        Assert.True(files.HasNoWatchUpdates);
        Assert.False(files.HasNoMatches);
        Assert.True(Find<StackPanel>(host, "NoWatchUpdatesHint").IsVisible);

        host.Lister.File(Folder + @"\n1.mp4").File(Folder + @"\Day2\n2.mp4");
        Changed(host);
        host.Lister.File(Share + @"\n3.mov");
        Changed(host, Share);

        Assert.Equal(["n1.mp4", "n2.mp4", "n3.mov"], files.Rows.Select(r => r.Name).Order(StringComparer.Ordinal));
        Assert.All(files.Rows, r => Assert.False(r.IsFolder));
        Assert.False(files.HasNoWatchUpdates);
        Assert.Equal(Share + @"\n3.mov", files.Rows.Single(r => r.Name == "n3.mov").Node.Path);

        // Selected in the view: seen, but it stays until the view changes
        files.SelectedRow = files.Rows.Single(r => r.Name == "n1.mp4");
        Dispatcher.UIThread.RunJobs();
        Assert.False(files.Rows.Single(r => r.Name == "n1.mp4").IsNewFile);
        Assert.Equal(3, files.Rows.Count);
        Assert.Equal("2", files.WatchBadgeText);
        files.ListView = ListViewMode.FilesOnly;
        files.ListView = ListViewMode.WatchUpdates;
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["n2.mp4", "n3.mov"], files.Rows.Select(r => r.Name).Order(StringComparer.Ordinal));

        // Check all reaches only the files shown
        files.CheckAllCommand.Execute(null);
        Assert.Equal(2, host.ViewModel.Files.Rows.Count(r => r.IsChecked == true));

        files.MarkAllWatchSeenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Empty(files.Rows);
        Assert.True(files.HasNoWatchUpdates);
    }

    [AvaloniaFact]
    public void New_files_play_their_own_sound_with_the_Windows_Foreground_default_and_Settings_can_change_it()
    {
        var (host, files) = Sample("a.mp4");
        AddFolder(host, files);
        host.Settings.Update(s => s with { Notifications = s.Notifications with { PlayForWatchedNewFiles = true, SuccessSound = @"D:\S\done.wav" } });

        host.Lister.File(Folder + @"\n1.mp4");
        Changed(host);
        TestHost.RunUntil(() => !host.Sounds.Played.IsEmpty);
        Assert.Equal(new SoundRequest(SoundKind.WatchNewFiles, null), Assert.Single(host.Sounds.Played));

        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        Dispatcher.UIThread.RunJobs();
        var notifications = host.ViewModel.Settings.Notifications;
        Assert.Equal("Windows sound (Windows Foreground)", notifications.WatchSoundText);
        Assert.Equal("Windows sound (Windows Foreground)", Find<TextBlock>(host, "WatchSoundText").Text);
        Assert.False(Find<Button>(host, "WatchSoundDefaultButton").IsEffectivelyEnabled);

        host.Picker.Sound = @"D:\S\arrived.wav";
        notifications.BrowseWatchCommand.Execute(null);
        TestHost.RunUntil(() => host.Settings.Current.Notifications.WatchSound is not null);
        Assert.Equal(@"D:\S\arrived.wav", notifications.WatchSoundText);
        Assert.True(notifications.HasCustomWatch);
        Assert.Equal(@"D:\S\done.wav", host.Settings.Current.Notifications.SuccessSound);

        notifications.TestWatchCommand.Execute(null);
        TestHost.RunUntil(() => host.Sounds.Played.Count == 2);
        Assert.Contains(new SoundRequest(SoundKind.WatchNewFiles, @"D:\S\arrived.wav"), host.Sounds.Played);

        notifications.UseDefaultWatchCommand.Execute(null);
        Assert.Null(host.Settings.Current.Notifications.WatchSound);
    }

    [AvaloniaFact]
    public void Add_folder_takes_several_folders_from_the_import_folder_window_at_once()
    {
        var (host, files) = Sample("a.mp4", Share + @"\b.mov");
        host.Picker.WatchFolders = [Folder, Share];

        files.AddWatchFolderCommand.Execute(null);
        host.WaitForWatch();

        Assert.Equal([Folder, Share], files.WatchFolders.Select(r => r.Path));
        Assert.Equal([1, 2], files.WatchFolders.Select(r => r.Id));
    }

    [AvaloniaFact]
    public void Requests_6_the_subfolders_of_a_watched_folder_get_a_grey_eye_crossed_out_while_it_is_stopped()
    {
        var (host, files) = Sample("a.mp4", Folder + @"\Sub\b.mov", Folder + @"\Sub\Deep\c.mov");
        host.Lister.Dir(Folder + @"\Sub").Dir(Folder + @"\Sub\Deep");
        var watched = AddFolder(host, files);

        var top = FolderRow(files, Folder);
        var sub = FolderRow(files, Folder + @"\Sub");
        var deep = FolderRow(files, Folder + @"\Sub\Deep");
        Assert.False(top.IsInsideWatched); // the watched folder has its own coloured eye
        Assert.True(sub.IsInsideWatching);
        Assert.True(deep.IsInsideWatching);
        Assert.Contains("WF1", deep.InsideWatchTip, StringComparison.Ordinal);
        var eye = host.Window.GetVisualDescendants().OfType<Border>().First(b => b.Name == "WatchSubfolderEye" && b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, sub));
        var icon = eye.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().First(p => p.IsEffectivelyVisible);
        Assert.True(host.Window.TryFindResource("SadMutedTextBrush", out var grey));
        Assert.Equal(((Avalonia.Media.ISolidColorBrush)grey!).Color, ((Avalonia.Media.ISolidColorBrush)icon.Stroke!).Color);
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<Border>(), b => b.Name == "WatchSubfolderEye" && b.IsEffectivelyVisible && ReferenceEquals(b.DataContext, top));

        watched.Watching = false;
        host.WaitForWatch();
        Dispatcher.UIThread.RunJobs();
        Assert.True(FolderRow(files, Folder + @"\Sub").IsInsideStopped);

        // Without its subfolders watched, no grey eye
        watched.Subfolders = false;
        host.WaitForWatch();
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(files.Rows, r => r.IsFolder && r.IsInsideWatched);
    }
}
