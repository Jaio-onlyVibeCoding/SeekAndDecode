using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>Watch folders (spec/30, decisions R1-7, R1-7b): the pure parts.</summary>
public class WatchFoldersTests
{
    private static readonly DateTime T0 = new(2026, 11, 14, 10, 0, 0, DateTimeKind.Utc);

    private static FoundFile F(string path, long size = 100, int minute = 0) => new(path, size, MediaKind.Video, T0.AddMinutes(minute));

    private static WatchedFolder W(string path, bool subfolders = true) => new() { Path = path, Subfolders = subfolders, Notify = true };

    [Theory]
    [InlineData(@"D:\In\a.mov", true, true)]
    [InlineData(@"D:\In\Sub\a.mov", true, true)]
    [InlineData(@"D:\In\Sub\a.mov", false, false)]
    [InlineData(@"D:\in\A.MOV", false, true)]
    [InlineData(@"D:\Inbox\a.mov", true, false)]
    [InlineData(@"D:\In", true, false)]
    public void A_folder_covers_its_own_files_and_those_of_subfolders_only_with_Subfolders(string path, bool subfolders, bool covered) =>
        Assert.Equal(covered, WatchRules.Covers(W(@"D:\In", subfolders), path));

    [Fact]
    public void A_share_root_covers_its_files()
    {
        Assert.True(WatchRules.Covers(W(@"\\nas\ingest", subfolders: false), @"\\nas\ingest\a.mov"));
        Assert.True(WatchRules.Covers(W(@"D:\", subfolders: false), @"D:\a.mov"));
        Assert.False(WatchRules.Covers(W(@"D:\", subfolders: false), @"D:\x\a.mov"));
    }

    [Theory]
    [InlineData(@"D:\In", "already watched")]
    [InlineData(@"d:\in\", "already watched")]
    [InlineData(@"D:\In\Sub", "is inside the watched folder")]
    [InlineData(@"D:\", "contains the watched folder")]
    public void Nested_or_repeated_folders_are_refused(string path, string reason) =>
        Assert.Contains(reason, WatchRules.AddConflict([W(@"D:\In")], path), StringComparison.Ordinal);

    [Fact]
    public void A_sibling_folder_can_be_added() =>
        Assert.Null(WatchRules.AddConflict([W(@"D:\In")], @"D:\Inbox"));

    [Fact]
    public void Settings_drop_empty_repeated_and_nested_folders_keeping_the_first()
    {
        var settings = new WatchSettings
        {
            Folders = [W(@" D:\In "), W(""), W(@"D:\IN"), W(@"D:\In\Sub"), W(@"\\nas\x")],
        }.Normalized();

        Assert.Equal([@"D:\In", @"\\nas\x"], settings.Folders.Select(f => f.Path));
        Assert.True(settings.KeepAnalysis);
        Assert.NotNull(settings.Find(@"d:\in\"));
    }

    [Fact]
    public void Watch_settings_survive_a_save_and_a_missing_watching_key_means_watching()
    {
        var saved = AppSettings.Defaults with
        {
            Watch = new WatchSettings { Folders = [W(@"D:\In") with { Id = 1, Stopped = true }, W(@"\\nas\x", subfolders: false) with { Id = 2 }], ForgetAnalysis = true },
            Ui = AppSettings.Defaults.Ui with { ShowWatchPanel = true },
            Notifications = AppSettings.Defaults.Notifications with { PlayForWatchedNewFiles = true },
        };

        var back = SettingsCodec.Decode(SettingsCodec.Encode(saved)).Settings!;
        Assert.Equal(saved.Watch, back.Watch);
        Assert.True(back.Ui.ShowWatchPanel);
        Assert.True(back.Notifications.PlayForWatchedNewFiles);

        var old = SettingsCodec.Decode("""{"version":1,"watch":{"folders":[{"path":"D:\\In","subfolders":true}]}}""").Settings!;
        Assert.True(old.Watch.Folders[0].Watching);
        Assert.Equal(1, old.Watch.Folders[0].Id);
        Assert.True(old.Watch.KeepAnalysis);
        Assert.True(SettingsCodec.Decode("""{"version":1}""").Settings!.Watch.KeepAnalysis);
    }

    [Fact]
    public void A_reading_reports_new_gone_and_changed_files()
    {
        var reading = new FolderReading();
        var first = reading.Update([F(@"D:\In\a.mov"), F(@"D:\In\b.mov")]);
        Assert.Equal(2, first.Added.Count);

        var next = reading.Update([F(@"D:\In\A.MOV"), F(@"D:\In\b.mov", size: 200), F(@"D:\In\c.mov")]);
        Assert.Equal([@"D:\In\c.mov"], next.Added.Select(f => f.Path));
        Assert.Equal([@"D:\In\b.mov"], next.Changed.Select(f => f.Path));
        Assert.Empty(next.Gone);

        var dateOnly = reading.Update([F(@"D:\In\a.mov", minute: 1), F(@"D:\In\b.mov", size: 200)]);
        Assert.Equal([@"D:\In\a.mov"], dateOnly.Changed.Select(f => f.Path));
        Assert.Equal([@"D:\In\c.mov"], dateOnly.Gone);
        Assert.True(reading.Update([F(@"D:\In\a.mov", minute: 1), F(@"D:\In\b.mov", size: 200)]).IsEmpty);
    }

    [Fact]
    public void Files_under_a_folder_that_could_not_be_read_are_not_gone()
    {
        var reading = new FolderReading();
        reading.Update([F(@"D:\In\a.mov"), F(@"D:\In\Sub\b.mov"), F(@"D:\In\c.mov")]);

        var diff = reading.Update([F(@"D:\In\a.mov")], p => p.StartsWith(@"D:\In\Sub\", StringComparison.OrdinalIgnoreCase));

        Assert.Equal([@"D:\In\c.mov"], diff.Gone);
        Assert.True(reading.Contains(@"D:\In\Sub\b.mov"));
        Assert.Equal([@"D:\In\Sub\b.mov"], reading.Update([F(@"D:\In\a.mov")]).Gone);
    }

    [Fact]
    public void Dropped_files_are_not_reported_as_gone()
    {
        var reading = new FolderReading();
        reading.Update([F(@"D:\In\a.mov"), F(@"D:\In\Sub\b.mov")]);

        var dropped = reading.Drop(p => p.Contains(@"\Sub\", StringComparison.OrdinalIgnoreCase));

        Assert.Equal([@"D:\In\Sub\b.mov"], dropped);
        Assert.True(reading.Update([F(@"D:\In\a.mov")]).IsEmpty);
    }

    [Fact]
    public void A_file_is_stable_after_two_quiet_seconds_and_once_it_opens_for_reading()
    {
        var tracker = new SettleTracker();
        var stamp = new FileStamp(10, T0);
        tracker.Track("a", stamp, T0);

        Assert.Equal(SettleResult.Waiting, tracker.Observe("a", stamp, opensForReading: true, T0.AddSeconds(1)));
        Assert.Equal(SettleResult.Waiting, tracker.Observe("a", new FileStamp(20, T0.AddSeconds(1)), true, T0.AddSeconds(1.5)));
        Assert.Equal(SettleResult.Waiting, tracker.Observe("a", new FileStamp(20, T0.AddSeconds(1)), true, T0.AddSeconds(3)));
        Assert.Equal(SettleResult.Waiting, tracker.Observe("a", new FileStamp(20, T0.AddSeconds(1)), false, T0.AddSeconds(4)));
        Assert.Equal(SettleResult.Stable, tracker.Observe("a", new FileStamp(20, T0.AddSeconds(1)), true, T0.AddSeconds(4)));
        Assert.False(tracker.IsTracked("a"));
    }

    [Fact]
    public void A_file_held_open_but_unchanged_is_taken_after_a_minute_and_a_vanished_one_is_gone()
    {
        var tracker = new SettleTracker();
        var stamp = new FileStamp(10, T0);
        tracker.Track("a", stamp, T0);
        tracker.Track("b", stamp, T0);

        Assert.Equal(SettleResult.Waiting, tracker.Observe("a", stamp, false, T0.AddSeconds(59)));
        Assert.Equal(SettleResult.Stable, tracker.Observe("a", stamp, false, T0.AddSeconds(60)));
        Assert.Equal(SettleResult.Gone, tracker.Observe("b", null, true, T0.AddSeconds(1)));
        Assert.Equal(0, tracker.Count);
    }

    [Fact]
    public void Activity_sums_new_and_gone_files_per_folder_until_cleared()
    {
        var activity = new WatchActivity();
        Assert.Equal("", activity.Text);

        activity.Record(@"D:\Delivery", [@"D:\Delivery\a.mov", @"D:\Delivery\b.mov"], [], T0);
        activity.Record(@"\\nas\Out", [@"\\nas\Out\x.wav"], [], T0);
        activity.Record(@"d:\delivery", [], [@"D:\Delivery\old.mov"], T0.AddSeconds(5));
        activity.Record(@"D:\Delivery", [], [], T0);

        Assert.Equal("Watched folders: Delivery 2 new, 1 gone; Out 1 new", activity.Text);
        Assert.Equal(3, activity.NewCount);
        Assert.True(activity.HasGone);
        Assert.Equal(4, activity.Details.Count);
        // Newest first, the name apart from its folder (decision R3-1)
        Assert.Equal(new FileDetailRow("10:00:05", "gone", "old.mov", @"D:\Delivery"), activity.Details[0]);
        Assert.Equal(new FileDetailRow("10:00:00", "new", "x.wav", @"\\nas\Out"), activity.Details[1]);

        activity.Clear();
        Assert.True(activity.IsEmpty);
        Assert.Empty(activity.Details);
    }

    [Fact]
    public void Details_keep_the_newest_500_lines()
    {
        var activity = new WatchActivity();
        activity.Record(@"D:\In", [.. Enumerable.Range(0, 600).Select(i => $@"D:\In\{i}.mov")], [], T0);

        Assert.Equal(WatchActivity.MaxDetails, activity.Details.Count);
        Assert.Equal("599.mov", activity.Details[0].Name);
        Assert.Equal(600, activity.NewCount);
    }

    [Fact]
    public void Notification_text_names_the_folder()
    {
        Assert.Equal("1 new file in Delivery", WatchActivity.NotificationText(@"D:\Work\Delivery", 1));
        Assert.Equal("1,200 new files in Delivery", WatchActivity.NotificationText(@"D:\Work\Delivery\", 1200));
    }

    [Fact]
    public void At_most_one_notification_per_folder_every_ten_seconds_and_none_while_the_app_is_active()
    {
        var gate = new WatchNotificationGate();

        Assert.False(gate.ShouldNotify(@"D:\In", T0, appIsActive: true));
        Assert.True(gate.ShouldNotify(@"D:\In", T0, appIsActive: false));
        Assert.False(gate.ShouldNotify(@"d:\in", T0.AddSeconds(9), appIsActive: false));
        Assert.True(gate.ShouldNotify(@"D:\Other", T0.AddSeconds(9), appIsActive: false));
        Assert.True(gate.ShouldNotify(@"D:\In", T0.AddSeconds(10), appIsActive: false));
    }

    [Fact]
    public void A_burst_is_read_after_two_quiet_seconds_or_ten_seconds_after_its_first_change()
    {
        var schedule = new WatchSchedule();
        schedule.Read(T0, reachable: true);
        Assert.False(schedule.IsDue(T0.AddMinutes(5), WatchMode.Live, watching: true));

        schedule.Changed(T0.AddSeconds(1));
        Assert.False(schedule.IsDue(T0.AddSeconds(2.5), WatchMode.Live, true));
        Assert.True(schedule.IsDue(T0.AddSeconds(3), WatchMode.Live, true));
        Assert.False(schedule.IsDue(T0.AddSeconds(3), WatchMode.Live, watching: false));

        // Events every second: read anyway 10 s after the first
        for (var s = 2; s <= 10; s++)
        {
            schedule.Changed(T0.AddSeconds(s));
            Assert.False(schedule.IsDue(T0.AddSeconds(s + 0.5), WatchMode.Live, true));
        }

        schedule.Changed(T0.AddSeconds(11));
        Assert.True(schedule.IsDue(T0.AddSeconds(11), WatchMode.Live, true));

        schedule.Started();
        schedule.Read(T0.AddSeconds(12), reachable: true);
        Assert.False(schedule.IsDue(T0.AddSeconds(30), WatchMode.Live, true));
    }

    [Fact]
    public void A_network_folder_follows_change_events_and_is_read_again_every_60_seconds_and_an_unreachable_one_every_minute()
    {
        var schedule = new WatchSchedule();
        schedule.Read(T0, reachable: true);
        Assert.False(schedule.IsDue(T0.AddSeconds(30), WatchMode.Network, true));
        Assert.False(schedule.IsDue(T0.AddSeconds(59), WatchMode.Network, true));
        Assert.False(schedule.IsDue(T0.AddSeconds(60), WatchMode.Live, true));
        Assert.True(schedule.IsDue(T0.AddSeconds(60), WatchMode.Network, true));

        // Change events count on the network too (decision R2-1)
        schedule.Changed(T0.AddSeconds(10));
        Assert.True(schedule.IsDue(T0.AddSeconds(12), WatchMode.Network, true));
        schedule.Started();
        schedule.Read(T0.AddSeconds(12), reachable: true);
        Assert.False(schedule.IsDue(T0.AddSeconds(71), WatchMode.Network, true));
        Assert.True(schedule.IsDue(T0.AddSeconds(72), WatchMode.Network, true));

        schedule.Read(T0.AddSeconds(72), reachable: false);
        Assert.False(schedule.IsDue(T0.AddSeconds(131), WatchMode.Network, true));
        Assert.False(schedule.IsDue(T0.AddSeconds(131), WatchMode.Live, true));
        Assert.True(schedule.IsDue(T0.AddSeconds(132), WatchMode.Live, true));
    }

    [Fact]
    public void An_error_of_the_change_events_reads_the_folder_at_once()
    {
        var schedule = new WatchSchedule();
        schedule.Read(T0, reachable: true);
        schedule.Errored();
        Assert.False(schedule.IsDue(T0.AddSeconds(1), WatchMode.Live, watching: false));
        Assert.True(schedule.IsDue(T0.AddSeconds(1), WatchMode.Live, true));
        Assert.True(schedule.IsDue(T0.AddSeconds(1), WatchMode.Network, true));

        schedule.Started();
        schedule.Read(T0.AddSeconds(2), reachable: true);
        Assert.False(schedule.IsDue(T0.AddSeconds(3), WatchMode.Network, true));
    }

    [Fact]
    public void Folders_get_the_lowest_free_ID_and_repeated_IDs_are_given_again()
    {
        Assert.Equal(1, WatchRules.NextId([]));
        Assert.Equal(2, WatchRules.NextId([1, 3]));
        Assert.Equal(4, WatchRules.NextId([3, 1, 2]));
        Assert.Equal("WF12", WatchRules.Tag(12));

        var settings = new WatchSettings
        {
            Folders = [W(@"D:\A"), W(@"D:\B") with { Id = 2 }, W(@"D:\C") with { Id = 2 }, W(@"D:\D") with { Id = -4 }, W(@"D:\E") with { Id = 7 }],
        }.Normalized();

        Assert.Equal([1, 2, 3, 4, 7], settings.Folders.Select(f => f.Id));
    }

    [Fact]
    public void The_WF_updates_view_shows_new_files_and_keeps_those_seen_in_it_until_the_view_changes()
    {
        var list = new MediaList();
        list.Add(@"D:\In", [F(@"D:\In\old.mov")]);
        var added = list.AddWatched(@"D:\In", [F(@"D:\In\Sub\a.mov"), F(@"D:\In\b.mov")], markNew: true, settling: false);

        list.View = ListViewMode.WatchUpdates;
        Assert.True(list.HasScope);
        Assert.Equal([@"D:\In\b.mov", @"D:\In\Sub\a.mov"], list.Flatten().Select(r => r.Node.Path).Order(StringComparer.OrdinalIgnoreCase));
        Assert.All(list.Flatten(), r => Assert.Equal(0, r.Depth));
        Assert.Equal(2, list.ScopeFileCount);

        // Seen inside the view: it stays shown until the view changes
        Assert.True(list.MarkSeen(added[0]));
        Assert.Equal(2, list.Flatten().Count);
        list.View = ListViewMode.FilesOnly;
        list.View = ListViewMode.WatchUpdates;
        Assert.Equal([@"D:\In\b.mov"], list.Flatten().Select(r => r.Node.Path));

        list.MarkSeen(added[1]);
        list.MarkAllSeen();
        Assert.Empty(list.Flatten());

        // Seen in another view: it is no longer an update
        var more = list.AddWatched(@"D:\In", [F(@"D:\In\c.mov")], markNew: true, settling: false);
        list.View = ListViewMode.Tree;
        list.MarkSeen(more[0]);
        Assert.False(list.HasScope);
        list.View = ListViewMode.WatchUpdates;
        Assert.Empty(list.Flatten());
    }

    [Fact]
    public void The_history_keeps_the_last_1000_events_per_folder_newest_first_and_survives_a_save()
    {
        var log = new WatchLog();
        var changes = 0;
        log.Changed += (_, _) => changes++;
        var t = new DateTime(2026, 11, 15, 14, 3, 22, DateTimeKind.Local);

        log.Record(1, @"D:\In", [@"D:\In\a.mov"], [@"D:\In\old.mov"], [@"D:\In\c.mov"], t);
        log.Record(1, @"D:\In", [], [], [], t);
        Assert.Equal(1, changes);
        Assert.Equal([WatchLogKind.Added, WatchLogKind.Changed, WatchLogKind.Gone], log.Entries(1).Select(e => e.Kind));
        Assert.Equal(new FileDetailRow("2026-11-15 14:03:22", "Added", "a.mov", @"D:\In"), log.Entries(1)[0].ToRow());
        Assert.Empty(log.Entries(2));

        log.Record(1, @"D:\In", [.. Enumerable.Range(0, 1200).Select(i => $@"D:\In\{i}.mov")], [], [], t.AddMinutes(1));
        Assert.Equal(WatchLog.MaxEntries, log.Count(1));
        Assert.Equal(@"D:\In\1199.mov", log.Entries(1)[0].Path);

        log.Record(2, @"\\nas\x", [@"\\nas\x\n.mov"], [], [], t);
        var json = WatchLogCodec.Encode(log.Snapshot());

        // Loaded back for the folders that still have the same ID and path
        var back = new WatchLog();
        back.Record(1, @"D:\In", [@"D:\In\meanwhile.mov"], [], [], t.AddMinutes(2));
        back.Load(WatchLogCodec.Decode(json), [(1, @"d:\in\"), (2, @"\\nas\other")]);
        Assert.Equal(WatchLog.MaxEntries, back.Count(1));
        Assert.Equal(@"D:\In\meanwhile.mov", back.Entries(1)[0].Path);
        Assert.Equal(@"D:\In\1199.mov", back.Entries(1)[1].Path);
        Assert.Equal(t.AddMinutes(1), back.Entries(1)[1].Time);
        Assert.Equal(0, back.Count(2));

        back.Clear(1);
        Assert.Equal(0, back.Count(1));
        log.Remove(2);
        Assert.Equal(0, log.Count(2));

        // A new folder that takes a reused ID starts empty
        log.Record(1, @"E:\New", [@"E:\New\z.mov"], [], [], t);
        Assert.Equal(1, log.Count(1));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("""{"version":99,"folders":[{"id":1,"path":"D:\\In","entries":[]}]}""")]
    [InlineData("""{"version":1,"folders":[{"id":1,"path":"D:\\In","entries":[{"time":"x","path":"a","kind":"Added"}]}]}""")]
    public void A_missing_damaged_or_newer_history_file_gives_no_history(string? json) =>
        Assert.Empty(WatchLogCodec.Decode(json));

    [Fact]
    public void Watched_files_are_marked_new_wait_while_settling_and_are_counted_until_seen()
    {
        var list = new MediaList();
        list.Add(@"D:\In", [F(@"D:\In\old.mov")]);
        list.TakeNewFiles();

        var added = list.AddWatched(@"D:\In", [F(@"D:\In\old.mov"), F(@"D:\In\new.mov"), F(@"D:\In\b.mov")], markNew: true, settling: true);

        Assert.Equal([@"D:\In\new.mov", @"D:\In\b.mov"], added.Select(f => f.Path));
        Assert.All(added, f => Assert.True(f.IsNew && f.IsSettling));
        Assert.Equal(2, list.NewFileCount);
        Assert.Empty(list.TakeNewFiles());
        Assert.Equal(MediaProbeState.Pending, added[0].ProbeState);

        list.ReleaseSettled(added[0], 500);
        Assert.False(added[0].IsSettling);
        Assert.Equal(500, added[0].Size);
        Assert.Equal([added[0]], list.TakeNewFiles());

        Assert.True(list.MarkSeen(added[0]));
        Assert.False(list.MarkSeen(added[0]));
        Assert.Equal(1, list.NewFileCount);

        list.Remove([added[1]]);
        Assert.Equal(0, list.NewFileCount);
    }

    [Fact]
    public void Mark_all_seen_clear_and_rename_keep_the_count_right()
    {
        var list = new MediaList();
        var added = list.AddWatched(@"D:\In", [F(@"D:\In\a.mov"), F(@"D:\In\b.mov")], markNew: true, settling: false);
        Assert.Equal(added, list.TakeNewFiles());

        var renamed = list.RenameFile(@"D:\In\a.mov", @"D:\In\c.mov")!;
        Assert.True(renamed.IsNew);
        Assert.True(list.MarkSeen(renamed));

        list.MarkAllSeen();
        Assert.Equal(0, list.NewFileCount);
        Assert.False(added[1].IsNew);

        list.AddWatched(@"D:\In", [F(@"D:\In\d.mov")], markNew: true, settling: false);
        list.Clear();
        Assert.Equal(0, list.NewFileCount);
    }

    [Fact]
    public void A_changed_file_waits_without_values_and_is_analysed_again_once_stable()
    {
        var list = new MediaList();
        list.Add(@"D:\In", [F(@"D:\In\a.mov")]);
        var file = list.TakeNewFiles()[0];
        list.SetProbeResult(file.Path, new SeekAndDecode.Core.Media.MediaParseResult(new SeekAndDecode.Core.Media.MediaInfo { Kind = MediaKind.Video }, null));

        list.BeginSettling(file, 900);

        Assert.True(file.IsSettling);
        Assert.Null(file.Media);
        Assert.Equal(MediaProbeState.Pending, file.ProbeState);
        Assert.Equal(900, list.TotalBytes);
        Assert.Empty(list.TakeNewFiles());

        list.ReleaseSettled(file, 1000);
        Assert.Equal([file], list.TakeNewFiles());
        Assert.Equal(1000, list.TotalBytes);
    }

    [Fact]
    public void A_file_whose_analysis_was_stopped_while_settling_is_not_sent()
    {
        var list = new MediaList();
        var file = list.AddWatched(@"D:\In", [F(@"D:\In\a.mov")], markNew: true, settling: true)[0];
        list.StopWaitingFiles();

        list.ReleaseSettled(file, 100);

        Assert.Empty(list.TakeNewFiles());
        Assert.Equal(MediaProbeState.Stopped, file.ProbeState);
    }

    [Fact]
    public void Folder_rows_get_the_eye_of_their_watched_folder()
    {
        var list = new MediaList();
        list.Add(@"D:\In", [F(@"D:\In\Sub\a.mov")]);
        list.Add(@"E:\Other", [F(@"E:\Other\b.mov")]);

        list.SetWatchStates(p => p.Equals(@"D:\In", StringComparison.OrdinalIgnoreCase) ? new FolderWatchMark(FolderWatchState.Stopped, 3) : new FolderWatchMark(FolderWatchState.None, 9));

        Assert.Equal(FolderWatchState.Stopped, list.Roots.Single(r => r.Path == @"D:\In").WatchState);
        Assert.Equal(3, list.Roots.Single(r => r.Path == @"D:\In").WatchId);
        Assert.Equal(FolderWatchState.None, list.Roots.Single(r => r.Path == @"D:\In").Folders[0].WatchState);
        Assert.Equal(0, list.Roots.Single(r => r.Path == @"D:\In").Folders[0].WatchId);
        Assert.Equal(FolderWatchState.None, list.Roots.Single(r => r.Path == @"E:\Other").WatchState);
    }

    [Fact]
    public void Watched_folders_come_first_in_the_list_by_ID_then_the_others_by_name()
    {
        var list = new MediaList();
        list.Add(@"A:\Plain", [F(@"A:\Plain\a.mov")]);
        list.Add(@"D:\Second", [F(@"D:\Second\b.mov")]);
        list.Add(@"Z:\First", [F(@"Z:\First\c.mov")]);
        list.Add(@"B:\Plain", [F(@"B:\Plain\d.mov")]);
        Assert.Equal([@"A:\Plain", @"B:\Plain", @"D:\Second", @"Z:\First"], list.RootsInOrder().Select(r => r.Path));

        list.SetWatchStates(p => p switch
        {
            @"Z:\First" => new FolderWatchMark(FolderWatchState.Watching, 1),
            @"D:\Second" => new FolderWatchMark(FolderWatchState.Stopped, 2),
            _ => default,
        });

        Assert.Equal([@"Z:\First", @"D:\Second", @"A:\Plain", @"B:\Plain"], list.RootsInOrder().Select(r => r.Path));
        Assert.Equal([@"Z:\First", @"D:\Second", @"A:\Plain", @"B:\Plain"], list.Flatten().Where(r => r.Depth == 0).Select(r => r.Node.Path));
        list.View = ListViewMode.FileFolders;
        Assert.Equal([@"Z:\First", @"D:\Second", @"A:\Plain", @"B:\Plain"], list.Flatten().Where(r => r.Node is FolderNode).Select(r => r.Node.Path));
    }

    [Fact]
    public void The_sound_for_new_watched_files_is_off_by_default_and_has_its_own_file()
    {
        Assert.Null(CompletionSounds.ForWatchedNewFiles(new NotificationSettings()));
        Assert.Equal(new SoundRequest(SoundKind.WatchNewFiles, null),
            CompletionSounds.ForWatchedNewFiles(new NotificationSettings { PlayForWatchedNewFiles = true, SuccessSound = @"C:\x.wav" }));
        var own = new NotificationSettings { PlayForWatchedNewFiles = true, WatchSound = @" C:\new.wav " }.Normalized();
        Assert.Equal(new SoundRequest(SoundKind.WatchNewFiles, @"C:\new.wav"), CompletionSounds.ForWatchedNewFiles(own));
        Assert.Equal(new SoundRequest(SoundKind.WatchNewFiles, @"C:\new.wav"), CompletionSounds.Test(SoundKind.WatchNewFiles, own));
        Assert.Equal("Windows Foreground.wav", CompletionSounds.DefaultFile(SoundKind.WatchNewFiles));
        Assert.Null(new NotificationSettings { WatchSound = "  " }.Normalized().WatchSound);
    }

    [Fact]
    public void Subfolders_take_the_state_of_the_nearest_watched_folder_above_when_it_watches_its_subfolders()
    {
        var list = new MediaList();
        list.Add("D:/W", [new FoundFile("D:/W/A/a.mov", 1, MediaKind.Video), new FoundFile("D:/W/A/B/b.mov", 1, MediaKind.Video),
            new FoundFile("D:/W/A/B/C/c.mov", 1, MediaKind.Video), new FoundFile("D:/W/x.mov", 1, MediaKind.Video)]);
        var marks = new Dictionary<string, FolderWatchMark>(StringComparer.OrdinalIgnoreCase)
        {
            ["D:/W"] = new(FolderWatchState.Watching, 1),
            ["D:/W/A/B"] = new(FolderWatchState.Stopped, 2, Subfolders: false),
        };
        list.SetWatchStates(p => marks.GetValueOrDefault(p.Replace('\\', '/')));

        Assert.Equal(FolderWatchState.None, list.FindFolder("D:/W")!.InsideWatchState);
        Assert.Equal((FolderWatchState.Watching, 1), (list.FindFolder("D:/W/A")!.InsideWatchState, list.FindFolder("D:/W/A")!.InsideWatchId));
        Assert.Equal(FolderWatchState.None, list.FindFolder("D:/W/A/B")!.InsideWatchState); // itself watched
        Assert.Equal(FolderWatchState.None, list.FindFolder("D:/W/A/B/C")!.InsideWatchState); // WF2 does not watch its subfolders
        Assert.Equal(0, list.FindFolder("D:/W/A/B/C")!.InsideWatchId);

        list.SetWatchStates(_ => default);
        Assert.Equal(FolderWatchState.None, list.FindFolder("D:/W/A")!.InsideWatchState);
    }
}
