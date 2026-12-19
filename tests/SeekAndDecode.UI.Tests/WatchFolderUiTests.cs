using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>Watch folders (spec/30, decisions R1-7, R1-7b): panel, readings, new and gone files, copies in progress, messages, Remove, Clear list.</summary>
public class WatchFolderUiTests
{
    private const string Folder = @"D:\Delivery";

    private static (TestHost Host, FilesPageViewModel Files) Sample(params string[] files)
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        host.Lister.Dir(Folder);
        foreach (var file in files)
        {
            host.Lister.File(Folder + "\\" + file);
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

    private static FileRowViewModel Row(FilesPageViewModel files, string name) => files.Rows.Single(r => r.Name == name);

    private static FileRowViewModel FolderRow(FilesPageViewModel files) => files.Rows.Single(r => r.IsFolder && r.Node.Path == Folder);

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    /// <summary>A change event, then the 2 s of quiet: the folder is read again.</summary>
    private static void Changed(TestHost host, string folder = Folder)
    {
        host.FolderChanges.Signal(folder);
        host.WatchTick(TimeSpan.FromMilliseconds(100));
        host.WatchTick(TimeSpan.FromSeconds(3));
        host.ViewModel.Files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Adding_a_folder_lists_its_files_as_not_new_saves_it_and_watches_it_live()
    {
        var (host, files) = Sample("a.mp4", "b.mov");

        var row = AddFolder(host, files);

        Assert.True(files.ShowWatchPanel);
        Assert.True(Find<Border>(host, "WatchPanel").IsVisible);
        Assert.Equal("Watching", row.StateText);
        Assert.Equal("live", row.ModeText);
        Assert.Equal("2 files", row.FileCountText);
        Assert.False(Row(files, "a.mp4").IsNewFile);
        Assert.Equal(FolderWatchState.Watching, FolderRow(files).WatchState);
        Assert.Contains(Folder, host.FolderChanges.Watched);
        var saved = Assert.Single(host.Settings.Current.Watch.Folders);
        Assert.Equal(Folder, saved.Path);
        Assert.True(saved.Subfolders);
        Assert.True(saved.Notify);
        Assert.True(saved.Watching);
    }

    [AvaloniaFact]
    public void A_folder_inside_a_watched_one_is_refused_with_a_message()
    {
        var (host, files) = Sample("a.mp4");
        host.Lister.Dir(Folder + @"\Day1");
        AddFolder(host, files);

        host.Picker.WatchFolder = Folder + @"\Day1";
        files.AddWatchFolderCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Single(files.WatchFolders);
        Assert.True(files.Notice.IsVisible);
        Assert.Contains("inside the watched folder", files.Notice.Text, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void A_new_file_waits_while_it_is_copied_then_is_analysed_marked_new_counted_and_notified()
    {
        var (host, files) = Sample("a.mp4");
        AddFolder(host, files);
        host.Prober.Started.Clear();

        host.Lister.File(Folder + @"\c.mp4");
        host.FileStates.States[Folder + @"\c.mp4"] = (new FileStamp(1000, default), false); // still being copied
        Changed(host);

        var row = Row(files, "c.mp4");
        Assert.True(row.IsNewFile);
        Assert.True(row.IsSettling);
        Assert.DoesNotContain(host.Prober.Started, p => p.EndsWith("c.mp4", StringComparison.Ordinal));
        Assert.Equal("1", files.WatchBadgeText);
        Assert.True(files.IsWatchNoticeVisible);
        Assert.False(files.IsWatchNoticeWarning);
        Assert.Contains("Delivery 1 new", files.WatchNoticeText, StringComparison.Ordinal);
        Assert.Equal(("Seek and Decode", "1 new file in Delivery"), Assert.Single(host.Notifier.Shown));

        // The copy ends: same size for 2 s and the file opens for reading
        host.FileStates.States[Folder + @"\c.mp4"] = (new FileStamp(1000, default), true);
        host.WatchTick(TimeSpan.FromSeconds(1));
        host.WatchTick(TimeSpan.FromSeconds(3));
        TestHost.RunUntil(() => !Row(files, "c.mp4").IsSettling);
        TestHost.RunUntil(() => host.Prober.Started.Any(p => p.EndsWith("c.mp4", StringComparison.Ordinal)));

        // Selecting it: seen, the badge goes
        files.SelectedRow = Row(files, "c.mp4");
        Dispatcher.UIThread.RunJobs();
        Assert.False(Row(files, "c.mp4").IsNewFile);
        Assert.Equal("", files.WatchBadgeText);
    }

    [AvaloniaFact]
    public void A_deleted_file_leaves_the_list_and_the_warning_message_stays_until_Close()
    {
        var (host, files) = Sample("a.mp4", "b.mp4");
        AddFolder(host, files);

        host.Lister.Delete(Folder + @"\b.mp4");
        Changed(host);

        Assert.DoesNotContain(files.Rows, r => r.Name == "b.mp4");
        Assert.True(files.IsWatchNoticeVisible);
        Assert.True(files.IsWatchNoticeWarning);
        Assert.Contains("1 gone", files.WatchNoticeText, StringComparison.Ordinal);
        Assert.True(Find<Border>(host, "WatchNoticeBar").IsVisible);

        // No countdown: still there much later
        for (var i = 0; i < 20; i++)
        {
            files.Notice.Tick();
            host.WatchTick(TimeSpan.FromSeconds(1));
        }

        Assert.True(files.IsWatchNoticeVisible);
        files.ShowWatchDetailsCommand.Execute(null);
        Assert.True(files.IsWatchDetailsVisible);
        Assert.Contains(files.WatchDetails, d => d.Name == "b.mp4" && d.What == "gone" && d.Folder == Folder && d.When.Length == 8);
        host.Window.UpdateLayout();
        Assert.True(Find<FileDetailsTable>(host, "WatchDetailsList").HasWhen);
        files.CloseWatchDetailsCommand.Execute(null);

        files.CloseWatchNoticeCommand.Execute(null);
        Assert.False(files.IsWatchNoticeVisible);
    }

    [AvaloniaFact]
    public void Stopped_crosses_out_the_eye_stops_the_events_and_Refresh_still_reads_the_folder()
    {
        var (host, files) = Sample("a.mp4");
        var folder = AddFolder(host, files);

        folder.Watching = false;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Stopped", folder.StateText);
        Assert.True(folder.IsStoppedState);
        Assert.Equal(FolderWatchState.Stopped, FolderRow(files).WatchState);
        Assert.True(FolderRow(files).IsStoppedEye);
        Assert.DoesNotContain(Folder, host.FolderChanges.Watched);
        Assert.True(host.Settings.Current.Watch.Folders[0].Stopped);

        host.Lister.File(Folder + @"\d.mp4");
        host.WatchTick(TimeSpan.FromMinutes(5));
        Assert.DoesNotContain(files.Rows, r => r.Name == "d.mp4");

        folder.RefreshCommand.Execute(null);
        host.WaitForWatch();
        files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(files.Rows, r => r.Name == "d.mp4");

        folder.Watching = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(FolderRow(files).IsWatchingEye);
        Assert.Contains(Folder, host.FolderChanges.Watched);
    }

    [AvaloniaFact]
    public void Removing_a_folder_asks_and_Keep_in_list_keeps_its_files_as_ordinary_files()
    {
        var (host, files) = Sample("a.mp4");
        var folder = AddFolder(host, files);

        folder.RemoveCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.IsRemoveWatchVisible);
        Assert.True(Find<Border>(host, "RemoveWatchDialog").IsVisible);

        files.KeepWatchInListCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(files.WatchFolders);
        Assert.Empty(host.Settings.Current.Watch.Folders);
        Assert.Contains(files.Rows, r => r.Name == "a.mp4");
        Assert.Equal(FolderWatchState.None, FolderRow(files).WatchState);
        Assert.DoesNotContain(Folder, host.FolderChanges.Watched);
    }

    [AvaloniaFact]
    public void Removing_a_folder_with_Remove_from_list_takes_its_files_out()
    {
        var (host, files) = Sample("a.mp4");
        var folder = AddFolder(host, files);

        folder.RemoveCommand.Execute(null);
        files.RemoveWatchFromListCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(files.WatchFolders);
        Assert.DoesNotContain(files.Rows, r => r.Name == "a.mp4");
    }

    [AvaloniaFact]
    public void Clear_list_keeps_the_files_of_watched_folders()
    {
        var (host, files) = Sample("a.mp4");
        host.Lister.File(@"E:\Other\x.mp4");
        AddFolder(host, files);
        host.Import(@"E:\Other");
        files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Contains(files.Rows, r => r.Name == "x.mp4");

        files.RequestClearCommand.Execute(null);
        files.ConfirmClearCommand.Execute(null);
        files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.DoesNotContain(files.Rows, r => r.Name == "x.mp4");
        Assert.Contains(files.Rows, r => r.Name == "a.mp4");
    }

    [AvaloniaFact]
    public void Watched_folders_of_the_settings_are_read_again_at_start_without_marking_files_new()
    {
        // A new session: the saved folder already holds a file
        var host = new TestHost(
            savedSettings: s => s with { Watch = s.Watch with { Folders = new([new WatchedFolder { Path = Folder, Subfolders = true, Stopped = true }]) } },
            listing: l => l.File(Folder + @"\a.mp4"));
        host.Window.Show();
        var files = host.ViewModel.Files;
        host.WaitForWatch();
        files.ExpandAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        var folder = Assert.Single(files.WatchFolders);
        Assert.Equal("Stopped", folder.StateText); // read once at start also when Stopped
        Assert.DoesNotContain(Folder, host.FolderChanges.Watched);
        Assert.False(Row(files, "a.mp4").IsNewFile);
        Assert.Equal("", files.WatchBadgeText);
        Assert.False(files.IsWatchNoticeVisible);
    }

    [AvaloniaFact]
    public void The_watch_folders_button_opens_the_panel_and_shows_the_count_of_new_files()
    {
        var (host, files) = Sample("a.mp4");
        AddFolder(host, files);
        files.ShowWatchPanel = false;
        Dispatcher.UIThread.RunJobs();

        // Requests 7: the button is right of Toolbar in the Files window (it was in the sidebar)
        var toggle = host.Window.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(t => t.Name == "WatchPanelToggle");
        toggle.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.ShowWatchPanel);
        Assert.True(host.Settings.Current.Ui.ShowWatchPanel);
        Assert.True(toggle.IsChecked);

        host.Lister.File(Folder + @"\n1.mp4").File(Folder + @"\n2.mp4");
        Changed(host);
        var badge = toggle.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "WatchBadge");
        Assert.True(badge.IsVisible);
        Assert.Equal("2", files.WatchBadgeText);

        files.MarkAllWatchSeenCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(badge.IsVisible);
    }

    [AvaloniaFact]
    public void No_notification_while_the_app_is_active_or_when_Notify_is_off()
    {
        var (host, files) = Sample("a.mp4");
        var folder = AddFolder(host, files);

        host.AppIsActive = true;
        host.Lister.File(Folder + @"\n1.mp4");
        Changed(host);
        Assert.Empty(host.Notifier.Shown);

        host.AppIsActive = false;
        folder.Notify = false;
        host.Lister.File(Folder + @"\n2.mp4");
        Changed(host);
        Assert.Empty(host.Notifier.Shown);
        Assert.False(host.Settings.Current.Watch.Folders[0].Notify);
    }

    [AvaloniaFact]
    public void Settings_keep_the_watch_cache_apart_from_the_analysis_cache_and_the_new_files_sound_is_off_by_default()
    {
        var host = new TestHost();
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        Dispatcher.UIThread.RunJobs();
        var settings = host.ViewModel.Settings;

        Assert.True(settings.KeepWatchAnalysis);
        Assert.True(Find<CheckBox>(host, "KeepWatchAnalysisBox").IsChecked);
        Assert.False(Find<Button>(host, "DeleteWatchCacheButton").IsEffectivelyEnabled);

        settings.SaveAnalysisCache = false;
        Assert.True(host.Settings.Current.Watch.KeepAnalysis); // separate options
        settings.KeepWatchAnalysis = false;
        Assert.False(host.Settings.Current.Watch.KeepAnalysis);
        Assert.True(host.Settings.Current.Watch.ForgetAnalysis);

        Assert.False(settings.Notifications.PlayForWatchedNewFiles);
        settings.Notifications.PlayForWatchedNewFiles = true;
        Assert.True(host.Settings.Current.Notifications.PlayForWatchedNewFiles);
    }

    [AvaloniaFact]
    public void The_new_files_sound_plays_only_when_chosen()
    {
        var (host, files) = Sample("a.mp4");
        AddFolder(host, files);
        host.Lister.File(Folder + @"\n1.mp4");
        Changed(host);
        Assert.Empty(host.Sounds.Played);

        host.Settings.Update(s => s with { Notifications = s.Notifications with { PlayForWatchedNewFiles = true } });
        host.Lister.File(Folder + @"\n2.mp4");
        Changed(host);
        TestHost.RunUntil(() => !host.Sounds.Played.IsEmpty);
    }

    [AvaloniaFact]
    public void A_folder_that_cannot_be_read_shows_Not_reachable_and_keeps_its_files()
    {
        var (host, files) = Sample("a.mp4");
        var folder = AddFolder(host, files);

        host.Lister.Missing(Folder, SkipReason.NotFound);
        folder.RefreshCommand.Execute(null);
        host.WaitForWatch();

        Assert.Equal("Not reachable", folder.StateText);
        Assert.True(folder.IsUnreachableState);
        Assert.Contains(files.Rows, r => r.Name == "a.mp4");
        Assert.False(files.IsWatchNoticeVisible);
    }

    [AvaloniaFact]
    public void A_watched_share_that_asks_for_a_login_opens_the_Windows_prompt_and_reads_the_folder_after_it()
    {
        // Requests 9: the share wanted a login and the folder stayed "Not reachable" until a folder of it was opened in Explorer
        const string share = @"\\nas\private";
        const string folder = share + @"\Delivery";
        var (host, files) = Sample();
        host.Lister.Dir(folder).File(folder + @"\a.mp4").Missing(folder, SkipReason.LoginRequired);
        host.Connector.OnPrompt = _ =>
        {
            host.Lister.Unlock(folder);
            return Infrastructure.Network.ConnectResult.Ok("Connected.");
        };

        var row = AddFolder(host, files, folder);

        Assert.Equal([share], host.Connector.Prompts);
        Assert.False(row.IsUnreachable);
        Assert.Contains(files.Rows, r => r.Name == "a.mp4");
    }

    [AvaloniaFact]
    public void A_cancelled_login_prompt_does_not_come_back_at_every_reading_and_Refresh_asks_again()
    {
        const string folder = @"\\nas\private\Delivery";
        var (host, files) = Sample();
        host.Lister.Dir(folder).File(folder + @"\a.mp4").Missing(folder, SkipReason.AccessDenied);
        host.Connector.OnPrompt = _ => Infrastructure.Network.ConnectResult.UserCancelled();

        var row = AddFolder(host, files, folder);
        Assert.Single(host.Connector.Prompts);
        Assert.Equal("Not reachable", row.StateText);

        for (var i = 0; i < 3; i++)
        {
            host.WatchTick(TimeSpan.FromMinutes(5));
        }

        Assert.Single(host.Connector.Prompts);

        row.RefreshCommand.Execute(null);
        host.WaitForWatch();
        Assert.Equal(2, host.Connector.Prompts.Count);

        // A failed login says why in the panel
        host.Connector.OnPrompt = _ => Infrastructure.Network.ConnectResult.Fail("Wrong password (error 1326).");
        row.RefreshCommand.Execute(null);
        host.WaitForWatch();
        Assert.Equal(3, host.Connector.Prompts.Count);
        Assert.Equal(@"The login to \\nas\private failed: Wrong password (error 1326).", row.Problem);
        Assert.DoesNotContain(files.Rows, r => r.Name == "a.mp4");
    }

    [AvaloniaFact]
    public void A_local_folder_that_refuses_a_permission_opens_no_login_prompt()
    {
        var (host, files) = Sample("a.mp4");
        host.Lister.Missing(Folder, SkipReason.AccessDenied);

        var row = AddFolder(host, files);

        Assert.Equal("Not reachable", row.StateText);
        Assert.Empty(host.Connector.Prompts);
    }

    /// <summary>
    /// User report 2026-11-16 (a test server): with a watched folder on a server that is off, the process started and the window never opened.
    /// Asking Windows to report the changes of a share can wait for the network: it runs in the background.
    /// </summary>
    [AvaloniaFact]
    public void A_watched_network_folder_whose_server_does_not_answer_does_not_hold_the_start()
    {
        const string share = @"\\server-off\Projects\objects";
        using var gate = new ManualResetEventSlim(false);
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var host = new TestHost(
            savedSettings: s => s with { Watch = s.Watch with { Folders = new([new WatchedFolder { Id = 1, Path = share, Subfolders = true, Notify = true }]) } },
            networkWatchGate: gate);
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        watch.Stop();

        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(10), $"start took {watch.ElapsedMilliseconds} ms");
        Assert.True(host.Window.IsVisible);
        var row = Assert.Single(host.ViewModel.Files.WatchFolders);
        Assert.Empty(host.FolderChanges.Watched);

        // The server answers: the folder is watched
        gate.Set();
        var until = DateTime.UtcNow.AddSeconds(10);
        while (host.FolderChanges.Watched.Count == 0 && DateTime.UtcNow < until)
        {
            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(10);
        }

        Dispatcher.UIThread.RunJobs();
        Assert.Equal([share], host.FolderChanges.Watched);
        Assert.Equal("", row.Problem);
    }
}
