using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>The Actions column, the toolbar with the functions and the right click items that open files in other programs (spec/30, spec/50).</summary>
#pragma warning disable CA1001 // See the main file: _rulesCheck is disposed when replaced; this view model lives as long as the app
public sealed partial class FilesPageViewModel
#pragma warning restore CA1001
{
    /// <summary>The icons at the right edge of a row: seven 20 px buttons (user 2026-11-14: icons sized to the text).</summary>
    public const double ActionsOpenWidth = 166;

    /// <summary>Closed (decision M4b-8): only the Convert icon, and the button that opens the column again above it.</summary>
    public const double ActionsClosedWidth = 32;

    /// <summary>The scroll bars never hide (decision R1-1b): the visible width already leaves them out, so no gutter (a 16 px one put the icons left of their title).</summary>
    public const double ActionsGutterWidth = 0;

    private double _pinnedOffset;
    private double _pinnedViewport;

    /// <summary>Closed with the &gt; button in its title: only Convert is left (saved; decision M4b-8).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ActionsColumnWidth), nameof(ActionsReservedWidth), nameof(ActionsToggleTip), nameof(ActionsOpen))]
    public partial bool ActionsCollapsed { get; set; }

    partial void OnActionsCollapsedChanged(bool value)
    {
        if (_settings.Current.Ui.CollapseActions != value)
        {
            _settings.Update(s => s with { Ui = s.Ui with { CollapseActions = value } });
        }

        PinActions(_pinnedOffset, _pinnedViewport);
    }

    public bool ActionsOpen => !ActionsCollapsed;

    public double ActionsColumnWidth => ActionsCollapsed ? ActionsClosedWidth : ActionsOpenWidth;

    /// <summary>What a row leaves free at its end, so that scrolling sideways brings its last column out from under the icons.</summary>
    public double ActionsReservedWidth => ActionsColumnWidth + ActionsGutterWidth;

    public string ActionsToggleTip => ActionsCollapsed ? "Open the Actions column" : "Close the Actions column: only Convert stays";

    [RelayCommand]
    private void ToggleActions() => ActionsCollapsed = !ActionsCollapsed;

    /// <summary>A launch that ends sooner shows no indicator: it would only flash.</summary>
    internal static TimeSpan OpeningIndicatorDelay { get; set; } = TimeSpan.FromMilliseconds(300);

    private readonly HashSet<string> _launchTargets = new(StringComparer.OrdinalIgnoreCase);
    private int _launchesRunning;
    private int _playersStarting;
    private FileRowViewModel? _rowToOpenWhenAnswered;
    private volatile bool _stopOpening;

    /// <summary>One transform for all the rows: scrolling sideways moves the icons without measuring or arranging any row.</summary>
    public TranslateTransform ActionsShift { get; } = new();

    /// <summary>Where the icons are drawn, from the visible part of the list.</summary>
    public void PinActions(double horizontalOffset, double viewportWidth)
    {
        _pinnedOffset = horizontalOffset;
        _pinnedViewport = viewportWidth;
        ActionsShift.X = horizontalOffset + Math.Max(0, viewportWidth - ActionsReservedWidth);
        LockShift.X = horizontalOffset;
        UpdateLockRight();
    }

    /// <summary>Button "Toolbar" right of Rename (requests 7): the row with the functions is open, or takes no room at all (saved; spec/30).</summary>
    [ObservableProperty]
    public partial bool ShowFunctionsToolbar { get; set; } = true;

    partial void OnShowFunctionsToolbarChanged(bool value)
    {
        if (_settings.Current.Ui.HideFunctionsToolbar == value)
        {
            _settings.Update(s => s with { Ui = s.Ui with { HideFunctionsToolbar = !value } });
        }

        if (!value)
        {
            ShowOnlyAlerts = false; // its button closes with the Toolbar row (requests 9): no filter stays on without a way to turn it off
        }

        RefreshCheckedPlayer();
    }

    [RelayCommand]
    private void ToggleFunctionsToolbar() => ShowFunctionsToolbar = !ShowFunctionsToolbar;

    [RelayCommand]
    private void ToggleAlerts() => AlertsEnabled = !AlertsEnabled;

    [ObservableProperty]
    public partial bool CanOpenCheckedInPlayer { get; private set; }

    [ObservableProperty]
    public partial string OpenCheckedTip { get; private set; } = ExternalActions.NoCheckedFilesTip;

    /// <summary>Next to the button when files are checked and cannot be opened together: why (spec/30).</summary>
    [ObservableProperty]
    public partial string OpenCheckedMessage { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsOpenManyConfirmVisible { get; private set; }

    [ObservableProperty]
    public partial string OpenManyConfirmText { get; private set; } = "";

    /// <summary>Status bar: a launch is waiting, usually for a slow share.</summary>
    [ObservableProperty]
    public partial bool IsOpeningExternal { get; private set; }

    [ObservableProperty]
    public partial string OpeningExternalText { get; private set; } = "";

    /// <summary>Many files are being opened one after the other: the status bar has a Stop button, which leaves the windows already open.</summary>
    [ObservableProperty]
    public partial bool CanStopOpening { get; private set; }

    [RelayCommand]
    private void StopOpening() => _stopOpening = true;

    /// <summary>For tests: the last launch has ended.</summary>
    internal Task WhenLaunchDone { get; private set; } = Task.CompletedTask;

    /// <summary>The files the toolbar acts on: checked and shown, like Analyse selected and Remove checked.</summary>
    private IEnumerable<FileNode> CheckedShownFiles => _list.ScopeFiles.Where(f => f.IsChecked);

    private void OnExternalToolsChanged(object? sender, EventArgs e)
    {
        if (!Dispatcher.UIThread.CheckAccess())
        {
            Dispatcher.UIThread.Post(() => OnExternalToolsChanged(sender, e));
            return;
        }

        foreach (var row in Rows)
        {
            row.RefreshActions();
        }

        RefreshCheckedPlayer();
    }

    /// <summary>Only while the toolbar can show it: this walks the checked files, and is called after every change of a check.</summary>
    private void RefreshCheckedPlayer()
    {
        if (!ShowFunctionsToolbar)
        {
            return;
        }

        var tools = _services.ExternalTools.Current;
        var action = _list.CheckedCount == 0
            ? new PlayerAction(false, ExternalActions.NoCheckedFilesTip, null)
            : ExternalActions.CheckedFiles(tools.Players, tools.Available, CheckedShownFiles.Select(f => f.Path));
        CanOpenCheckedInPlayer = action.IsEnabled;
        OpenCheckedTip = action.IsEnabled ? $"{action.Tip}, one window per file" : action.Tip;
        OpenCheckedMessage = !action.IsEnabled && _list.CheckedCount > 0 ? action.Tip : "";
        RefreshCheckedFrames();
    }

    [RelayCommand]
    private void ShowRowInExplorer(FileRowViewModel? row)
    {
        switch (row?.Node)
        {
            case FileNode file:
                _ = LaunchAsync($"Opening Explorer on {file.Name}...", () => _services.Shell.ShowFileInExplorer(file.Path), file.Name, "Explorer", "explorer|" + file.Path);
                break;
            case FolderNode folder:
                _ = LaunchAsync($"Opening Explorer on {folder.Name}...", () => _services.Shell.ShowFolderInExplorer(folder.Path), folder.Name, "Explorer", "explorer|" + folder.Path);
                break;
        }
    }

    [RelayCommand]
    private void OpenRowInMediaInfo(FileRowViewModel? row)
    {
        var program = _services.ExternalTools.Current.Available.MediaInfoPath;
        if (row is { CanOpenInMediaInfo: true, Node: FileNode file } && program is not null)
        {
            _ = LaunchAsync($"Opening {file.Name} in MediaInfo...", () => _services.Shell.OpenFileInProgram(program, [file.Path], file.Path), file.Name, "MediaInfo", program + "|" + file.Path);
        }
    }

    [RelayCommand]
    private void OpenRowInPlayer(FileRowViewModel? row)
    {
        if (row is not { CanOpenInPlayer: true, Node: FileNode file, PlayerAction.Command: { } command })
        {
            return;
        }

        if (ExternalActions.AsksBeforeOpening(PlayerWindowsOpen, 1))
        {
            _rowToOpenWhenAnswered = row;
            OpenManyConfirmText = ExternalActions.OpenManyQuestion(PlayerWindowsOpen, 1, command.DisplayName);
            IsOpenManyConfirmVisible = true;
            return;
        }

        _ = OpenOneAsync(file, command);
    }

    /// <summary>Those still starting count too: on a slow share they are not running yet, and quick clicks would all pass the question.</summary>
    private int PlayerWindowsOpen => _services.Shell.OpenPlayerWindows + _playersStarting;

    private Task OpenOneAsync(FileNode file, PlayerCommand command) =>
        CountWhileStartingAsync(1, LaunchAsync($"Opening {file.Name} in {command.DisplayName}...", () => OpenInPlayer(file, command), file.Name, command.DisplayName, command.Program + "|" + file.Path));

    /// <summary>Only the bundled mpv has the buttons that ask. The file above or below loads in the same window, also where that file has another player for its own row.</summary>
    private PlayerListQuestion? ListQuestionFor(PlayerCommand command) =>
        command.IsBundled ? (current, forward) => PlayerListStepAsync(command, current, forward) : null;

    /// <summary>With the picture for audio files of the kind of the file it loads (spec/50).</summary>
    private Task<PlayerListStep> PlayerListStepAsync(PlayerCommand command, string current, bool forward) =>
        Dispatcher.UIThread.InvokeAsync(() =>
        {
            var files = Rows.Where(r => r is { CanOpenInPlayer: true, Node: FileNode }).Select(r => (FileNode)r.Node).ToList();
            var step = PlayerList.Step(files.ConvertAll(f => f.Path), current, forward);
            return step.File is { } path && files.Find(f => f.Path == path) is { } next
                ? step with { AudioPicture = command.AudioPictureFor(next.Kind) }
                : step;
        }).GetTask();

    /// <summary>Off the UI thread: the file may be on a slow share.</summary>
    private LaunchResult OpenInPlayer(FileNode file, PlayerCommand command) =>
        _services.Shell.OpenFileInPlayer(command.Program, command.ArgumentsFor(file.Path, file.Kind), file.Path, ListQuestionFor(command), command.AudioPictureFor(file.Kind));

    private async Task CountWhileStartingAsync(int count, Task launch)
    {
        _playersStarting += count;
        try
        {
            await launch.ConfigureAwait(true);
        }
        finally
        {
            _playersStarting -= count;
        }
    }

    /// <summary>Toolbar: one window per file, asking first above a few windows (decision 11).</summary>
    [RelayCommand]
    private void RequestOpenCheckedInPlayer()
    {
        if (CheckedPlayerNow() is not { } now)
        {
            return;
        }

        if (!ExternalActions.AsksBeforeOpening(PlayerWindowsOpen, now.Files.Count))
        {
            _ = OpenAllAsync(now.Files, now.Command);
            return;
        }

        _rowToOpenWhenAnswered = null;
        OpenManyConfirmText = ExternalActions.OpenManyQuestion(PlayerWindowsOpen, now.Files.Count, now.Command.DisplayName);
        IsOpenManyConfirmVisible = true;
    }

    /// <summary>The checks and the settings can change while the question is open, as the menus stay usable: what opens is what is checked at this moment.</summary>
    [RelayCommand]
    private void ConfirmOpenMany()
    {
        IsOpenManyConfirmVisible = false;
        if (_rowToOpenWhenAnswered is { } row)
        {
            _rowToOpenWhenAnswered = null;
            if (row is { CanOpenInPlayer: true, Node: FileNode file, PlayerAction.Command: { } command })
            {
                _ = OpenOneAsync(file, command);
            }

            return;
        }

        if (CheckedPlayerNow() is { } now)
        {
            _ = OpenAllAsync(now.Files, now.Command);
        }
    }

    [RelayCommand]
    private void CancelOpenMany()
    {
        IsOpenManyConfirmVisible = false;
        _rowToOpenWhenAnswered = null;
    }

    private (List<FileNode> Files, PlayerCommand Command)? CheckedPlayerNow()
    {
        var tools = _services.ExternalTools.Current;
        var files = CheckedShownFiles.ToList();
        var action = ExternalActions.CheckedFiles(tools.Players, tools.Available, files.Select(f => f.Path));
        if (action.Command is not { } command)
        {
            if (files.Count > 0)
            {
                Notice.Show(action.Tip, NoticeKind.Warning);
            }

            return null;
        }

        return (files, command);
    }

    private Task OpenAllAsync(List<FileNode> files, PlayerCommand command)
    {
        if (files.Count == 1)
        {
            return OpenOneAsync(files[0], command);
        }

        const string target = "checked files";
        if (!_launchTargets.Add(target))
        {
            return Task.CompletedTask;
        }

        _stopOpening = false;
        CanStopOpening = true;
        var count = 0;
        var notFound = 0;
        var failed = 0;
        return CountWhileStartingAsync(files.Count, TrackLaunchAsync($"Opening {files.Count:N0} files in {command.DisplayName}...", () =>
        {
            foreach (var file in files)
            {
                if (_stopOpening)
                {
                    break;
                }

                switch (OpenInPlayer(file, command))
                {
                    case LaunchResult.Opened:
                        count++;
                        break;
                    case LaunchResult.NotFound:
                        notFound++;
                        break;
                    default:
                        failed++;
                        break;
                }
            }
        }, () =>
        {
            if (_stopOpening)
            {
                Notice.Show($"{count:N0} of {files.Count:N0} files opened in {command.DisplayName}, then stopped.", NoticeKind.Warning);
            }
            else if (notFound + failed > 0)
            {
                Notice.Show($"{count:N0} of {files.Count:N0} files opened in {command.DisplayName}: {notFound:N0} not found, {failed:N0} could not be opened (see the log).", failed > 0 ? NoticeKind.Error : NoticeKind.Warning);
            }

            if (failed > 0)
            {
                _ = _services.ExternalTools.RefreshAsync();
            }
        }, target));
    }

    /// <summary>A second click on an icon while its launch waits on a slow share does nothing, so the window does not open twice when the share answers.</summary>
    private Task LaunchAsync(string busyText, Func<LaunchResult> launch, string name, string program, string target)
    {
        if (!_launchTargets.Add(target))
        {
            return Task.CompletedTask;
        }

        var result = LaunchResult.Opened;
        return TrackLaunchAsync(busyText, () => result = launch(), () =>
        {
            if (result == LaunchResult.NotFound)
            {
                Notice.Show($"{name} is not there any more: it may have been moved or deleted.", NoticeKind.Warning);
            }
            else if (result == LaunchResult.Failed)
            {
                Notice.Show($"Could not open {name} in {program}: see the log for the reason.", NoticeKind.Error);
                _ = _services.ExternalTools.RefreshAsync();
            }
        }, target);
    }

    /// <summary>Off the UI thread: Explorer and a program can wait a long time on a share that does not answer. The indicator appears only if it takes a while.</summary>
    private Task TrackLaunchAsync(string busyText, Action work, Action finished, string target)
    {
        WhenLaunchDone = RunAsync();
        return WhenLaunchDone;

        async Task RunAsync()
        {
            _launchesRunning++;
            using var cancelIndicator = new CancellationTokenSource();
            var indicator = ShowIndicatorLaterAsync(busyText, cancelIndicator.Token);
            try
            {
                await Task.Run(work).ConfigureAwait(true);
                finished();
            }
            catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or IOException or UnauthorizedAccessException or System.Runtime.InteropServices.ExternalException)
            {
                _log.Error("Opening a file in another program failed", ex);
                Notice.Show($"Could not open the file: {ex.Message}", NoticeKind.Error);
            }
            finally
            {
                await cancelIndicator.CancelAsync().ConfigureAwait(true);
                await indicator.ConfigureAwait(true);
                _launchTargets.Remove(target);
                _launchesRunning--;
                if (_launchesRunning == 0)
                {
                    IsOpeningExternal = false;
                    CanStopOpening = false;
                }
            }
        }
    }

    private async Task ShowIndicatorLaterAsync(string text, CancellationToken cancellationToken)
    {
        try
        {
            await Task.Delay(OpeningIndicatorDelay, cancellationToken).ConfigureAwait(true);

            // A delay that ended just as the launch did, with this line waiting behind other UI work: the launch is over, and nothing would ever hide the indicator
            if (cancellationToken.IsCancellationRequested)
            {
                return;
            }

            OpeningExternalText = text;
            IsOpeningExternal = true;
        }
        catch (OperationCanceledException)
        {
            // Finished in time
        }
    }
}
