using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// One row of the Watch folders panel (spec/30 "Watch folders"): the folder, its boxes, its state and the reading state behind it.
/// Lives on the UI thread; only <see cref="SignalChange"/> is called from the Windows change events.
/// </summary>
public sealed partial class WatchFolderViewModel : ObservableObject
{
    private readonly FilesPageViewModel _page;
    private int _changed;
    private int _failed;

    internal WatchFolderViewModel(FilesPageViewModel page, WatchedFolder folder, bool isNetwork)
    {
        _page = page;
        Id = folder.Id;
        Path = folder.Path;
        IsNetwork = isNetwork;
        _subfolders = folder.Subfolders;
        _notify = folder.Notify;
        _watching = folder.Watching;
    }

    /// <summary>The folder's number (decision R2-6).</summary>
    public int Id { get; }

    /// <summary>"WF1".</summary>
    public string Tag => WatchRules.Tag(Id);

    /// <summary>"Log WF1": the button of its history in the menu bar.</summary>
    public string LogButtonText => "Log " + Tag;

    public string Path { get; }

    /// <summary>A network folder: Windows change events plus a safety reading every 60 s (decision R2-1).</summary>
    public bool IsNetwork { get; }

    internal WatchMode Mode => IsNetwork ? WatchMode.Network : WatchMode.Live;

    /// <summary>Windows refused the change events of this folder (some NAS): only the 60 s readings keep it current.</summary>
    [ObservableProperty]
    public partial bool EventsUnavailable { get; internal set; }

    partial void OnEventsUnavailableChanged(bool value)
    {
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(ModeTip));
    }

    private bool _subfolders;

    /// <summary>The files of the subfolders are watched too.</summary>
    public bool Subfolders
    {
        get => _subfolders;
        set
        {
            if (SetProperty(ref _subfolders, value))
            {
                _page.OnWatchSubfoldersChanged(this);
            }
        }
    }

    private bool _notify;

    /// <summary>New files give a Windows notification.</summary>
    public bool Notify
    {
        get => _notify;
        set
        {
            if (SetProperty(ref _notify, value))
            {
                _page.SaveWatchFolders();
            }
        }
    }

    private bool _watching;

    /// <summary>The "Watching" box: on = watched automatically ("Watching" in green), off = "Stopped" in red, read only with Refresh.</summary>
    public bool Watching
    {
        get => _watching;
        set
        {
            if (SetProperty(ref _watching, value))
            {
                RaiseState();
                _page.OnWatchWatchingChanged(this);
            }
        }
    }

    [ObservableProperty]
    public partial bool IsReading { get; internal set; }

    [ObservableProperty]
    public partial bool IsUnreachable { get; internal set; }

    /// <summary>Why the folder is not reachable, or why Windows does not report its changes.</summary>
    [ObservableProperty]
    public partial string Problem { get; internal set; } = "";

    [ObservableProperty]
    public partial int FileCount { get; internal set; }

    partial void OnIsReadingChanged(bool value) => RaiseState();

    partial void OnIsUnreachableChanged(bool value) => RaiseState();

    partial void OnProblemChanged(string value)
    {
        OnPropertyChanged(nameof(StateTip));
        OnPropertyChanged(nameof(LogButtonTip));
    }

    partial void OnFileCountChanged(int value) => OnPropertyChanged(nameof(FileCountText));

    public string StateText => IsReading ? "Reading..." : IsUnreachable ? "Not reachable" : Watching ? "Watching" : "Stopped";

    public bool IsWatchingState => !IsReading && !IsUnreachable && Watching;

    public bool IsStoppedState => !IsReading && !IsUnreachable && !Watching;

    public bool IsUnreachableState => !IsReading && IsUnreachable;

    // The colour of the "Log WF1" button: like the state, kept while the folder is read
    public bool IsLogGreen => !IsUnreachable && Watching;

    public bool IsLogRed => !IsUnreachable && !Watching;

    public bool IsLogAmber => IsUnreachable;

    public string StateTip => IsReading ? "The folder is being read."
        : IsUnreachable ? $"The folder cannot be read now{(Problem.Length > 0 ? ": " + Problem : ".")}{(Watching ? " It is tried again every minute." : "")}"
        : Watching ? "Watched: new, changed and deleted files follow in the list by themselves." + (Problem.Length > 0 ? " " + Problem : "")
        : "Stopped: the folder is read again only with Refresh.";

    /// <summary>"live", "live + every 60 s" or "every 60 s" (Windows refused the change events), shown while Watching.</summary>
    public string ModeText => !Watching ? "" : !IsNetwork ? "live" : EventsUnavailable ? "every 60 s" : "live + every 60 s";

    public string ModeTip => !IsNetwork
        ? "A local folder: Windows reports its changes, and it is read again 2 seconds after the last one."
        : EventsUnavailable
            ? "A network folder whose server does not report its changes: it is read again every 60 seconds."
            : "A network folder: Windows reports its changes, and it is also read again every 60 seconds and after a lost connection, in case a change was missed.";

    /// <summary>The tooltip of "Log WF1": the folder and its state.</summary>
    public string LogButtonTip => $"History of {Tag}: {Path}{Environment.NewLine}{StateText}. Added, gone and changed files, newest first.";

    public string FileCountText => SizeFormatter.Count(FileCount, "file", "files");

    public string Name => WatchRules.DisplayName(Path);

    // Reading state, used by the page on the UI thread
    internal FolderReading Reading { get; } = new();

    internal WatchSchedule Schedule { get; } = new();

    internal IDisposable? Handle { get; set; }

    /// <summary>A network folder: Windows is being asked in the background to report its changes (user report 2026-11-16).</summary>
    internal bool IsStartingWatch { get; set; }

    /// <summary>The first reading lists what is there without calling it new.</summary>
    internal bool HasRead { get; set; }

    /// <summary>A reading was asked for while one was running: read again when it ends.</summary>
    internal bool ReadAgain { get; set; }

    internal WatchedFolder ToSettings() => new() { Id = Id, Path = Path, Subfolders = Subfolders, Notify = Notify, Stopped = !Watching };

    /// <summary>A Windows change event (any thread): the next tick of the page takes it.</summary>
    internal void SignalChange() => Interlocked.Exchange(ref _changed, 1);

    internal bool TakeChange() => Interlocked.Exchange(ref _changed, 0) == 1;

    /// <summary>The change events failed (buffer overflow, lost connection; any thread): the next tick reads the folder and watches it again.</summary>
    internal void SignalFailure() => Interlocked.Exchange(ref _failed, 1);

    internal bool TakeFailure() => Interlocked.Exchange(ref _failed, 0) == 1;

    [RelayCommand]
    private void Refresh() => _page.RefreshWatchFolder(this);

    [RelayCommand]
    private void Remove() => _page.RequestRemoveWatchFolder(this);

    /// <summary>"Log WF1": the history of the folder over the Files page.</summary>
    [RelayCommand]
    private void ShowLog() => _page.ShowWatchLog(this);

    private void RaiseState()
    {
        OnPropertyChanged(nameof(StateText));
        OnPropertyChanged(nameof(IsWatchingState));
        OnPropertyChanged(nameof(IsStoppedState));
        OnPropertyChanged(nameof(IsUnreachableState));
        OnPropertyChanged(nameof(IsLogGreen));
        OnPropertyChanged(nameof(IsLogRed));
        OnPropertyChanged(nameof(IsLogAmber));
        OnPropertyChanged(nameof(StateTip));
        OnPropertyChanged(nameof(ModeText));
        OnPropertyChanged(nameof(LogButtonTip));
    }
}
