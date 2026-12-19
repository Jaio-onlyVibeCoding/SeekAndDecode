using System.Collections.ObjectModel;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Import;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Watch folders (spec/30 "Watch folders", decisions R1-4, R1-7, R1-7b): the panel, the readings of the folders and what they change in
/// the list, files still being copied, the message of new and gone files, the Windows notification, the history of each folder (decisions
/// R2-5, R2-6). Readings and disk checks run in the background; the list changes on the UI thread. A one-second timer decides what to read:
/// Windows change events (local and network), an error of those events at once, every 60 s (network), every minute (not reachable).
/// </summary>
public sealed partial class FilesPageViewModel
{
    /// <summary>Files added to the list per step of a large first reading (the UI breathes between steps, like an import).</summary>
    private const int WatchAddSlice = 1000;

    /// <summary>The history is saved this long after its last change (a burst of readings is one write).</summary>
    private static readonly TimeSpan WatchLogSaveDelay = TimeSpan.FromSeconds(2);

    private readonly WatchActivity _watchActivity = new();
    private readonly WatchLog _watchLog = new();
    private bool _watchLogSaveScheduled;
    private readonly WatchNotificationGate _watchGate = new();
    private readonly SettleTracker _settle = new();
    private DispatcherTimer? _watchTimer;
    private bool _settleCheckRunning;

    /// <summary>The watched folders, in the order they were added.</summary>
    public ObservableCollection<WatchFolderViewModel> WatchFolders { get; } = [];

    public bool HasWatchFolders => WatchFolders.Count > 0;

    /// <summary>The panel above the list; opened and closed by its sidebar button (remembered).</summary>
    [ObservableProperty]
    public partial bool ShowWatchPanel { get; set; }

    partial void OnShowWatchPanelChanged(bool value)
    {
        if (_settings.Current.Ui.ShowWatchPanel != value)
        {
            _settings.Update(s => s with { Ui = s.Ui with { ShowWatchPanel = value } });
        }
    }

    [RelayCommand]
    private void ToggleWatchPanel() => ShowWatchPanel = !ShowWatchPanel;

    /// <summary>New files not seen yet: the badge of the sidebar button; empty when none.</summary>
    [ObservableProperty]
    public partial string WatchBadgeText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasNewWatchedFiles { get; private set; }

    /// <summary>The message of new and gone files ("Watched folders: Delivery 12 new, 3 gone"); it stays until Close.</summary>
    [ObservableProperty]
    public partial string WatchNoticeText { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsWatchNoticeVisible { get; private set; }

    /// <summary>Files are gone: the message has the warning colour.</summary>
    [ObservableProperty]
    public partial bool IsWatchNoticeWarning { get; private set; }

    [ObservableProperty]
    public partial bool IsWatchDetailsVisible { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<FileDetailRow> WatchDetails { get; private set; } = [];

    /// <summary>The folder Remove asked about: Remove from list / Keep in list / Cancel.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsRemoveWatchVisible), nameof(RemoveWatchTitle), nameof(RemoveWatchText))]
    public partial WatchFolderViewModel? RemovingWatchFolder { get; private set; }

    public bool IsRemoveWatchVisible => RemovingWatchFolder is not null;

    public string RemoveWatchTitle => RemovingWatchFolder is { } row ? $"Stop watching {row.Name}?" : "";

    public string RemoveWatchText => RemovingWatchFolder is { } row
        ? $"{row.Path} has {SizeFormatter.Count(WatchedFilesOf(row).Count, "file", "files")} in the list. Remove them from the list, or keep them as normal files? Nothing is deleted from disk."
        : "";

    /// <summary>Raised when a Windows notification was clicked: the main window comes to the front on this page.</summary>
    public event EventHandler? BringToFrontRequested;

    private WatchServices? Watch => _services.Watch;

    private DateTime Now => Watch?.UtcNow() ?? DateTime.UtcNow;

    /// <summary>Completes when no reading runs (tests).</summary>
    internal Task WhenWatchIdle() => _watchReads.Count == 0 ? Task.CompletedTask : Task.WhenAll(_watchReads.ToList());

    private readonly HashSet<Task> _watchReads = [];

    private bool _watchStatesShown;

    /// <summary>At start: the folders of the settings are read again (Stopped ones too, once) and the Watching ones watched.</summary>
    private void InitWatch()
    {
        if (Watch is not { } watch)
        {
            return;
        }

        watch.Notifier.Clicked += (_, _) => Dispatcher.UIThread.Post(() => BringToFrontRequested?.Invoke(this, EventArgs.Empty));
        foreach (var folder in _settings.Current.Watch.Folders)
        {
            AddWatchRow(folder);
        }

        _watchLog.Changed += (_, _) => ScheduleWatchLogSave();
        _ = LoadWatchLogAsync(watch);
        UpdateWatchCoverage();
        foreach (var row in WatchFolders)
        {
            StartWatching(row);
            ReadWatchFolder(row);
        }

        _watchTimer = new DispatcherTimer(DispatcherPriority.Background) { Interval = TimeSpan.FromSeconds(1) };
        _watchTimer.Tick += (_, _) => WatchTick();
        UpdateWatchTimer();
    }

    /// <summary>
    /// After Reset to defaults or File > Import settings (spec/10): the panel follows the watched folders of the settings. A folder that is no
    /// longer there stops and leaves the panel (its files stay in the list); a new or changed one is added and read as at start.
    /// </summary>
    private void SyncWatchFoldersWithSettings()
    {
        if (Watch is null)
        {
            return;
        }

        // Matched by path: a folder that only changed an option keeps its row, its log and its "new" marks
        var wanted = _settings.Current.Watch.Folders.ToList();
        static bool SamePath(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
        foreach (var row in WatchFolders.Where(r => !wanted.Any(f => SamePath(f.Path, r.Path))).ToList())
        {
            RemoveWatchFolder(row, removeFiles: false);
        }

        var added = wanted.Where(f => !WatchFolders.Any(r => SamePath(r.Path, f.Path))).Select(AddWatchRow).ToList();
        foreach (var folder in wanted)
        {
            if (WatchFolders.FirstOrDefault(r => SamePath(r.Path, folder.Path)) is { } row && !added.Contains(row))
            {
                // The setters do what the boxes of the panel do (stop, start, drop the files of the subfolders)
                row.Notify = folder.Notify;
                row.Subfolders = folder.Subfolders;
                row.Watching = folder.Watching;
            }
        }

        SaveWatchFolders();
        if (added.Count == 0)
        {
            return;
        }

        UpdateWatchCoverage();
        foreach (var row in added)
        {
            StartWatching(row);
            ReadWatchFolder(row);
        }

        _log.Info($"Watch folders: {SizeFormatter.Count(added.Count, "folder", "folders")} added from the settings.");
        AfterWatchChange();
    }

    private WatchFolderViewModel AddWatchRow(WatchedFolder folder)
    {
        var row = new WatchFolderViewModel(this, folder, Watch!.Network.IsNetworkPath(folder.Path));
        // In ID order, WF1 first (user 2026-11-15): the panel and the Log buttons follow it
        var index = 0;
        while (index < WatchFolders.Count && WatchFolders[index].Id < row.Id)
        {
            index++;
        }

        WatchFolders.Insert(index, row);
        OnPropertyChanged(nameof(HasWatchFolders));
        UpdateWatchTimer();
        return row;
    }

    /// <summary>Add folder...: the folder window of Import folder...; a folder already watched, inside one or around one is refused.</summary>
    [RelayCommand]
    private async Task AddWatchFolderAsync()
    {
        if (Watch is null)
        {
            return;
        }

        // The same window as Import folder... (decision R5-2): several folders can be chosen at once
        IReadOnlyList<string> picked;
        try
        {
            picked = await _services.Picker.PickWatchFoldersAsync().ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or PlatformNotSupportedException)
        {
            _log.Error("The Windows folder dialog could not be opened.", ex);
            Notice.Show("The Windows folder dialog could not be opened.", NoticeKind.Error);
            return;
        }

        foreach (var folder in picked.Where(p => !string.IsNullOrWhiteSpace(p)))
        {
            if (!AddWatchFolder(folder))
            {
                return;
            }
        }
    }

    /// <summary>Adds one chosen folder; false (with a notice) when it cannot be added, so the next ones are not tried.</summary>
    private bool AddWatchFolder(string picked)
    {
        var path = SeekAndDecode.Core.Paths.ImportPathParser.Parse(picked) is { IsValid: true } parsed ? parsed.Path! : picked.Trim();
        if (WatchRules.AddConflict(WatchFolders.Select(r => r.ToSettings()), path) is { } conflict)
        {
            Notice.Show(conflict, NoticeKind.Warning);
            return false;
        }

        if (WatchFolders.Count >= WatchSettings.MaxFolders)
        {
            Notice.Show($"At most {WatchSettings.MaxFolders} folders can be watched.", NoticeKind.Warning);
            return false;
        }

        var id = WatchRules.NextId(WatchFolders.Select(r => r.Id));
        var row = AddWatchRow(new WatchedFolder { Id = id, Path = path, Subfolders = true, Notify = true });
        SaveWatchFolders();
        ShowWatchPanel = true;
        _log.Info($"Watch folders: added {row.Tag} {path} ({(row.IsNetwork ? "network, Windows change events and a reading every 60 s" : "local, Windows change events")}).");
        StartWatching(row);
        ReadWatchFolder(row);
        return true;
    }

    /// <summary>Remove: asks Remove from list / Keep in list when the folder has files in the list.</summary>
    internal void RequestRemoveWatchFolder(WatchFolderViewModel row)
    {
        if (WatchedFilesOf(row).Count == 0)
        {
            RemoveWatchFolder(row, removeFiles: false);
            return;
        }

        RemovingWatchFolder = row;
    }

    [RelayCommand]
    private void RemoveWatchFromList()
    {
        if (RemovingWatchFolder is { } row)
        {
            RemovingWatchFolder = null;
            RemoveWatchFolder(row, removeFiles: true);
        }
    }

    [RelayCommand]
    private void KeepWatchInList()
    {
        if (RemovingWatchFolder is { } row)
        {
            RemovingWatchFolder = null;
            RemoveWatchFolder(row, removeFiles: false);
        }
    }

    [RelayCommand]
    private void CancelRemoveWatch() => RemovingWatchFolder = null;

    private void RemoveWatchFolder(WatchFolderViewModel row, bool removeFiles)
    {
        var files = WatchedFilesOf(row);
        StopWatching(row);
        WatchFolders.Remove(row);
        _watchLog.Remove(row.Id);
        if (ReferenceEquals(WatchLogFolder, row))
        {
            WatchLogFolder = null;
        }

        OnPropertyChanged(nameof(HasWatchFolders));
        UpdateWatchTimer();
        SaveWatchFolders();
        foreach (var file in files)
        {
            _settle.Forget(file.Path);
        }

        if (removeFiles)
        {
            CancelAnalysisOfRemoved([.. files.SelectMany(f => f.SelfAndConverted()).Where(f => f.ProbeState == MediaProbeState.Pending).Select(f => f.Path)]);
            _list.Remove(files);
        }
        else
        {
            // Normal files from now on: no "new" bar, and one still being copied is analysed now
            foreach (var file in files)
            {
                _list.MarkSeen(file);
                _list.ReleaseSettled(file, file.Size);
            }
        }

        _log.Info($"Watch folders: removed {row.Path}; {SizeFormatter.Count(files.Count, "file", "files")} {(removeFiles ? "removed from" : "kept in")} the list.");
        AfterWatchChange();
    }

    /// <summary>Refresh: reads the folder again now, Watching or Stopped.</summary>
    internal void RefreshWatchFolder(WatchFolderViewModel row)
    {
        ForgetWatchLogin(row, refresh: true); // Refresh asks for the login again after a cancelled prompt
        ReadWatchFolder(row);
    }

    internal void OnWatchWatchingChanged(WatchFolderViewModel row)
    {
        SaveWatchFolders();
        if (row.Watching)
        {
            StartWatching(row);
            ReadWatchFolder(row); // catch up with what changed while it was stopped
        }
        else
        {
            StopWatching(row);
        }

        AfterWatchChange();
    }

    internal void OnWatchSubfoldersChanged(WatchFolderViewModel row)
    {
        SaveWatchFolders();
        StopWatching(row);
        if (!row.Subfolders)
        {
            // The files of the subfolders leave the list without the "gone" message (decision R1-7b)
            var settings = row.ToSettings();
            var dropped = row.Reading.Drop(p => !WatchRules.Covers(settings, p));
            var nodes = dropped.Select(_list.FindFile).OfType<FileNode>().ToList();
            CancelAnalysisOfRemoved([.. nodes.Where(f => f.ProbeState == MediaProbeState.Pending).Select(f => f.Path)]);
            _list.Remove(nodes);
            if (nodes.Count > 0)
            {
                Notice.Show($"{SizeFormatter.Count(nodes.Count, "file", "files")} of the subfolders of {row.Name} left the list.", NoticeKind.Info);
            }
        }
        else
        {
            // What the subfolders hold is not "new": it was there already
            row.HasRead = false;
        }

        if (row.Watching)
        {
            StartWatching(row);
        }

        ReadWatchFolder(row);
        AfterWatchChange();
    }

    /// <summary>Mark all seen: no file is new any more.</summary>
    [RelayCommand]
    private void MarkAllWatchSeen()
    {
        _list.MarkAllSeen();
        if (ListView == ListViewMode.WatchUpdates)
        {
            RefreshRows(); // the view empties
        }
        else
        {
            RefreshStates();
        }
    }

    [RelayCommand]
    private void CloseWatchNotice()
    {
        _watchActivity.Clear();
        UpdateWatchNotice();
    }

    [RelayCommand]
    private void ShowWatchDetails()
    {
        WatchDetails = _watchActivity.Details;
        IsWatchDetailsVisible = true;
    }

    [RelayCommand]
    private void CloseWatchDetails() => IsWatchDetailsVisible = false;

    internal void SaveWatchFolders()
    {
        var folders = WatchFolders.Select(r => r.ToSettings()).ToList();
        UpdateWatchCoverage();
        _settings.Update(s => s with { Watch = s.Watch with { Folders = new(folders) } });
    }

    private void UpdateWatchCoverage() => Watch?.Coverage.Set(WatchFolders.Select(r => r.ToSettings()));

    /// <summary>The listed files of this folder (top-level files; the files converted from them go with them).</summary>
    private List<FileNode> WatchedFilesOf(WatchFolderViewModel row)
    {
        var settings = row.ToSettings();
        return [.. _list.Files.Where(f => f.Source is null && WatchRules.Covers(settings, f.Path))];
    }

    private void StartWatching(WatchFolderViewModel row)
    {
        if (Watch is not { } watch || !row.Watching || row.Handle is not null || row.IsStartingWatch)
        {
            return;
        }

        if (row.IsNetwork)
        {
            // A share whose server is off or slow can hold Windows for a long time: never on the UI thread (user report 2026-11-16, a test server:
            // the window never opened while a watched folder's server was off)
            _ = StartWatchingInBackgroundAsync(row, watch);
            return;
        }

        var handle = watch.Changes.Watch(row.Path, row.Subfolders, row.SignalChange, row.SignalFailure, out var problem);
        WatchStarted(row, handle, problem);
    }

    private async Task StartWatchingInBackgroundAsync(WatchFolderViewModel row, WatchServices watch)
    {
        row.IsStartingWatch = true;
        var (path, subfolders) = (row.Path, row.Subfolders);
        IDisposable? handle;
        string? problem;
        try
        {
            (handle, problem) = await Task.Run(() =>
            {
                var h = watch.Changes.Watch(path, subfolders, row.SignalChange, row.SignalFailure, out var p);
                return (h, p);
            }).ConfigureAwait(true);
        }
#pragma warning disable CA1031 // A folder that cannot be watched is read every 60 s instead; it must never crash the app (spec/70)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            (handle, problem) = (null, ex.Message);
        }
        finally
        {
            row.IsStartingWatch = false;
        }

        // Removed, stopped or changed while Windows answered: these events are not wanted any more
        if (!WatchFolders.Contains(row) || !row.Watching || row.Path != path || row.Subfolders != subfolders || row.Handle is not null)
        {
            handle?.Dispose();
            return;
        }

        WatchStarted(row, handle, problem);
    }

    private void WatchStarted(WatchFolderViewModel row, IDisposable? handle, string? problem)
    {
        row.Handle = handle;
        if (row.Handle is null && !row.EventsUnavailable)
        {
            _log.Warn($"Watch folders: Windows does not report the changes of {row.Path}{(row.IsNetwork ? "; it is read every 60 s" : "")}: {problem}");
        }

        row.EventsUnavailable = row.Handle is null;
        row.Problem = row.Handle is null && problem is not null ? "Windows does not report its changes now: " + problem : "";
    }

    private static void StopWatching(WatchFolderViewModel row)
    {
        row.Handle?.Dispose();
        row.Handle = null;
    }

    /// <summary>Once a second: change events and their errors, the 60 s readings of network folders, folders not reachable, files still being copied.</summary>
    internal void WatchTick()
    {
        var now = Now;
        foreach (var row in WatchFolders.ToList())
        {
            if (row.TakeChange())
            {
                row.Schedule.Changed(now);
            }

            if (row.TakeFailure())
            {
                // Overflow or lost connection: the events may have missed changes and may have stopped; read now, watch again after the reading
                _log.Warn($"Watch folders: the change events of {row.Path} failed; the folder is read again.");
                StopWatching(row);
                row.Schedule.Errored();
            }

            if (!row.IsReading && row.Schedule.IsDue(now, row.Mode, row.Watching))
            {
                ReadWatchFolder(row);
            }
        }

        if (_settle.Count > 0 && !_settleCheckRunning)
        {
            _ = CheckSettlingAsync();
        }
    }

    private void ReadWatchFolder(WatchFolderViewModel row)
    {
        if (Watch is null)
        {
            return;
        }

        if (row.IsReading)
        {
            row.ReadAgain = true;
            return;
        }

        var task = ReadWatchFolderAsync(row);
        _watchReads.Add(task);
        _ = task.ContinueWith(t => _watchReads.Remove(t), CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());
    }

    private async Task ReadWatchFolderAsync(WatchFolderViewModel row)
    {
        row.IsReading = true;
        row.Schedule.Started();
        var (path, subfolders) = (row.Path, row.Subfolders);
        var classifier = new MediaTypeClassifier(_settings.Current.Import);
        var reader = new WatchedFolderReader(_scanner);
        FolderReadResult result;
        try
        {
            result = await Task.Factory.StartNew(() => reader.Read(path, subfolders, classifier, CancellationToken.None),
                CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default).ConfigureAwait(true);
        }
#pragma warning disable CA1031 // a reading never crashes the app: the folder counts as not reachable this time
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Error($"Watch folders: reading {path} failed", ex);
            result = new FolderReadResult(false, ex.Message, [], _ => true, null);
        }

        try
        {
            if (!WatchFolders.Contains(row))
            {
                return; // removed meanwhile
            }

            if (row.Subfolders != subfolders)
            {
                row.ReadAgain = true; // switched meanwhile: this reading does not match the folder any more
            }
            else
            {
                await ApplyReadingAsync(row, result).ConfigureAwait(true);
            }
        }
        finally
        {
            row.IsReading = false;
        }

        if (row.ReadAgain && WatchFolders.Contains(row))
        {
            row.ReadAgain = false;
            ReadWatchFolder(row);
        }
    }

    private async Task ApplyReadingAsync(WatchFolderViewModel row, FolderReadResult result)
    {
        var now = Now;
        row.Schedule.Read(now, result.Reachable);
        if (!result.Reachable)
        {
            if (!row.IsUnreachable)
            {
                _log.Warn($"Watch folders: {row.Path} cannot be read: {result.Problem}");
            }

            row.IsUnreachable = true;
            row.Problem = result.Problem ?? "";
            if (result.LoginShare is { } share)
            {
                AskWatchLogin(share);
            }

            return;
        }

        ForgetWatchLogin(row);

        if (row.IsUnreachable)
        {
            _log.Info($"Watch folders: {row.Path} can be read again.");
            row.IsUnreachable = false;
            row.Problem = "";
        }

        // Watched again after a lost connection or an error of the events (a share that refuses them is tried at each reading)
        StartWatching(row);

        var first = !row.HasRead;
        row.HasRead = true;
        var diff = row.Reading.Update(result.Files, result.KeepMissing);
        if (diff.IsEmpty)
        {
            AfterWatchChange();
            return;
        }

        var added = new List<FileNode>();
        for (var i = 0; i < diff.Added.Count; i += WatchAddSlice)
        {
            added.AddRange(_list.AddWatched(row.Path, diff.Added.Skip(i).Take(WatchAddSlice), markNew: !first, settling: !first));
            if (i + WatchAddSlice < diff.Added.Count)
            {
                StartAnalysisOfNewFiles();
                RefreshRows();
                await Task.Delay(TimeSpan.FromMilliseconds(15)).ConfigureAwait(true);
                if (!WatchFolders.Contains(row))
                {
                    return;
                }
            }
        }

        foreach (var file in diff.Changed)
        {
            if (_list.FindFile(file.Path) is { } node)
            {
                _services.Probes.Cancel(node.Path);
                _list.BeginSettling(node, file.Size);
                MediaList.SetDates(node, file.LastWriteUtc, file.CreatedUtc);
                _settle.Track(node.Path, new FileStamp(file.Size, file.LastWriteUtc), now);
            }
            else
            {
                // Taken off the list by the user: it comes back only now that it changed
                added.AddRange(_list.AddWatched(row.Path, [file], markNew: true, settling: true));
            }
        }

        var stamps = new Dictionary<string, FileStamp>(SeekAndDecode.Core.Paths.PathKey.Comparer);
        foreach (var file in diff.Added.Concat(diff.Changed))
        {
            stamps.TryAdd(SeekAndDecode.Core.Paths.PathKey.Normalize(file.Path), new FileStamp(file.Size, file.LastWriteUtc));
        }

        foreach (var node in added.Where(n => n.IsSettling))
        {
            if (stamps.TryGetValue(SeekAndDecode.Core.Paths.PathKey.Normalize(node.Path), out var stamp))
            {
                _settle.Track(node.Path, stamp, now);
            }
        }

        var gone = diff.Gone.Select(_list.FindFile).OfType<FileNode>().Where(f => f.Source is null).ToList();
        if (gone.Count > 0)
        {
            CancelAnalysisOfRemoved([.. gone.SelectMany(f => f.SelfAndConverted()).Where(f => f.ProbeState == MediaProbeState.Pending).Select(f => f.Path)]);
            foreach (var file in gone)
            {
                _settle.Forget(file.Path);
            }

            _list.Remove(gone);
        }

        if (!first)
        {
            var addedPaths = added.Select(f => f.Path).ToHashSet(SeekAndDecode.Core.Paths.PathKey.Comparer);
            var changed = diff.Changed.Select(f => f.Path).Where(p => !addedPaths.Contains(p)).ToList();
            _watchLog.Record(row.Id, row.Path, addedPaths, [.. gone.Select(f => f.Path)], changed, DateTime.Now);
            ReportWatchActivity(row, [.. added.Select(f => f.Path)], [.. gone.Select(f => f.Path)]);
            if (ReferenceEquals(WatchLogFolder, row))
            {
                WatchLogRows = LogRowsOf(row);
            }
        }

        AfterWatchChange();
    }

    private void ReportWatchActivity(WatchFolderViewModel row, IReadOnlyCollection<string> added, IReadOnlyCollection<string> gone)
    {
        if (added.Count == 0 && gone.Count == 0)
        {
            return;
        }

        _log.Info($"Watch folders: {row.Path}: {added.Count} new, {gone.Count} gone.");
        _watchActivity.Record(row.Path, added, gone, DateTime.Now);
        UpdateWatchNotice();
        if (added.Count == 0)
        {
            return;
        }

        PlayCompletionSound(CompletionSounds.ForWatchedNewFiles(_settings.Current.Notifications));
        if (row.Notify && Watch is { } watch && _watchGate.ShouldNotify(row.Path, Now, watch.AppIsActive()))
        {
            watch.Notifier.Show("Seek and Decode", WatchActivity.NotificationText(row.Path, added.Count));
        }
    }

    private void UpdateWatchNotice()
    {
        WatchNoticeText = _watchActivity.Text;
        IsWatchNoticeVisible = !_watchActivity.IsEmpty;
        IsWatchNoticeWarning = _watchActivity.HasGone;
    }

    /// <summary>Checks the files still being copied off the UI thread; stable ones go to the analysis.</summary>
    private async Task CheckSettlingAsync()
    {
        if (Watch is not { } watch)
        {
            return;
        }

        _settleCheckRunning = true;
        try
        {
            var paths = _settle.Paths;
            var reader = watch.FileState;
            var states = await Task.Run(() => paths.Select(p => (Path: p, State: reader.Read(p))).ToList()).ConfigureAwait(true);
            var now = Now;
            var released = false;
            foreach (var (path, state) in states)
            {
                if (_settle.Observe(path, state.Stamp, state.OpensForReading, now) != SettleResult.Stable || state.Stamp is not { } stamp)
                {
                    continue;
                }

                if (_list.FindFile(path) is { IsSettling: true } node)
                {
                    _list.ReleaseSettled(node, stamp.Size);
                    MediaList.SetDates(node, stamp.LastWriteUtc);
                    released = true;
                }

                if (WatchFolders.FirstOrDefault(r => WatchRules.Covers(r.ToSettings(), path)) is { } row)
                {
                    row.Reading.Touch(path, stamp);
                }
            }

            if (released)
            {
                StartAnalysisOfNewFiles();
                RefreshRows();
            }
        }
#pragma warning disable CA1031 // checking a file never crashes the app; it is checked again at the next tick
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Warn($"Watch folders: checking files being copied failed: {ex.Message}");
        }
        finally
        {
            _settleCheckRunning = false;
        }
    }

    /// <summary>The eyes of the folder rows, the analysis of new files, the rows, the counts.</summary>
    private void AfterWatchChange()
    {
        StartAnalysisOfNewFiles();
        RefreshRows();
    }

    /// <summary>Part of every refresh: eyes, badge, file counts of the panel (cheap: no pass over the files).</summary>
    private void RefreshWatchStates()
    {
        // Once more after the last folder went, so its eye goes too
        if (WatchFolders.Count > 0 || _list.NewFileCount > 0 || _watchStatesShown)
        {
            _watchStatesShown = WatchFolders.Count > 0;
            var states = WatchFolders.ToDictionary(
                r => SeekAndDecode.Core.Paths.PathKey.Normalize(r.Path),
                r => new FolderWatchMark(r.Watching ? FolderWatchState.Watching : FolderWatchState.Stopped, r.Id, r.Subfolders),
                SeekAndDecode.Core.Paths.PathKey.Comparer);
            _list.SetWatchStates(p => states.GetValueOrDefault(SeekAndDecode.Core.Paths.PathKey.Normalize(p)));
            foreach (var row in WatchFolders)
            {
                row.FileCount = _list.FindFolder(row.Path) is { } folder ? (row.Subfolders ? folder.FileCount : folder.Files.Count) : 0;
            }
        }

        HasNewWatchedFiles = _list.NewFileCount > 0;
        WatchBadgeText = _list.NewFileCount == 0 ? "" : _list.NewFileCount > 999 ? "999+" : _list.NewFileCount.ToString(System.Globalization.CultureInfo.InvariantCulture);
    }

    /// <summary>The selected row of a new file: it is seen.</summary>
    private void MarkRowSeen(FileRowViewModel? row)
    {
        if (row?.Node is FileNode file && _list.MarkSeen(file))
        {
            row.Refresh();
            RefreshWatchStates();
        }
    }

    /// <summary>The once-a-second timer runs only while there are watched folders.</summary>
    private void UpdateWatchTimer()
    {
        if (_watchTimer is null || _watchStopped)
        {
            return;
        }

        if (WatchFolders.Count > 0)
        {
            _watchTimer.Start();
        }
        else
        {
            _watchTimer.Stop();
        }
    }

    private bool _watchStopped;

    /// <summary>App exit: no more Windows change events; a history change not saved yet is saved now.</summary>
    public void StopWatchFolders()
    {
        _watchStopped = true;
        _watchTimer?.Stop();
        foreach (var row in WatchFolders)
        {
            StopWatching(row);
        }

        FlushWatchLog();
    }

    // History of a folder, "Log WF<id>" (decisions R2-5, R2-6)

    /// <summary>The folder whose history is shown over the page; null when closed.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsWatchLogVisible), nameof(WatchLogTitle))]
    public partial WatchFolderViewModel? WatchLogFolder { get; private set; }

    public bool IsWatchLogVisible => WatchLogFolder is not null;

    public string WatchLogTitle => WatchLogFolder is { } row ? $"{row.Tag} {row.Name}: history" : "";

    /// <summary>The events of the folder, newest first.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchLogCountText), nameof(HasWatchLogRows))]
    [NotifyCanExecuteChangedFor(nameof(ClearWatchLogCommand))]
    public partial IReadOnlyList<FileDetailRow> WatchLogRows { get; private set; } = [];

    public bool HasWatchLogRows => WatchLogRows.Count > 0;

    public string WatchLogCountText => WatchLogFolder is not { } row ? ""
        : WatchLogRows.Count == 0 ? $"No file was added, gone or changed in {row.Path} yet (what was there when it was added is not counted)."
        : $"{SizeFormatter.Count(WatchLogRows.Count, "event", "events")} in {row.Path}, newest first (the last {WatchLog.MaxEntries.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} are kept).";

    /// <summary>Raised by "Log WF1" in the menu bar: the main window shows the Files page.</summary>
    public event EventHandler? ShowFilesRequested;

    internal void ShowWatchLog(WatchFolderViewModel row)
    {
        ShowFilesRequested?.Invoke(this, EventArgs.Empty);
        WatchLogRows = LogRowsOf(row);
        WatchLogFolder = row;
    }

    [RelayCommand(CanExecute = nameof(HasWatchLogRows))]
    private void ClearWatchLog()
    {
        if (WatchLogFolder is { } row)
        {
            _watchLog.Clear(row.Id);
            WatchLogRows = [];
            _log.Info($"Watch folders: the history of {row.Tag} {row.Path} was cleared.");
        }
    }

    [RelayCommand]
    private void CloseWatchLog() => WatchLogFolder = null;

    private IReadOnlyList<FileDetailRow> LogRowsOf(WatchFolderViewModel row) => [.. _watchLog.Entries(row.Id).Select(e => e.ToRow())];

    /// <summary>The saved history is read off the UI thread; events recorded meanwhile stay in front of it.</summary>
    private async Task LoadWatchLogAsync(WatchServices watch)
    {
        if (watch.LogStore is not { } store)
        {
            return;
        }

        try
        {
            var saved = await Task.Run(store.Load).ConfigureAwait(true);
            _watchLog.Load(saved, WatchFolders.Select(r => (r.Id, r.Path)));
            if (WatchLogFolder is { } row)
            {
                WatchLogRows = LogRowsOf(row);
            }
        }
#pragma warning disable CA1031 // the history is not worth a crash: the app goes on without the saved part
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Warn($"Watch folders: the saved history could not be loaded: {ex.Message}");
        }
    }

    /// <summary>One save a little after the last change, written off the UI thread.</summary>
    private void ScheduleWatchLogSave()
    {
        if (_watchLogSaveScheduled || Watch?.LogStore is not { } store)
        {
            return;
        }

        _watchLogSaveScheduled = true;
        DispatcherTimer.RunOnce(() =>
        {
            if (!_watchLogSaveScheduled)
            {
                return;
            }

            _watchLogSaveScheduled = false;
            var snapshot = _watchLog.Snapshot();
            _ = Task.Run(() => store.Save(snapshot));
        }, WatchLogSaveDelay, DispatcherPriority.Background);
    }

    /// <summary>Saves a pending history change now (tests).</summary>
    internal void FlushWatchLog()
    {
        if (_watchLogSaveScheduled && Watch?.LogStore is { } store)
        {
            _watchLogSaveScheduled = false;
            store.Save(_watchLog.Snapshot());
        }
    }
}
