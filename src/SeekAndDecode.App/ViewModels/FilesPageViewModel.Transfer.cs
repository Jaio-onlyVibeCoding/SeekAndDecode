using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Renaming;
using SeekAndDecode.Core.Transfers;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>One row of the Copy / Move preview.</summary>
public sealed record TransferPreviewRow(string Path, string Name, string TargetName, string StatusText, bool IsProblem);

/// <summary>Copy files and Move files to another folder (spec/35 "Copy and Move", decisions R2-1 (2), R2-8).</summary>
public partial class FilesPageViewModel
{
    private const string TransferCancelled = "cancelled";

    /// <summary>The files of the open dialog, by their current path, in list order.</summary>
    private List<string> _transferSources = [];
    private TransferPlan? _transferPlan;
    private int _transferPlanVersion;
    private Action? _cancelTransfer;
    private readonly RenameHistory _moveHistory = new();

    /// <summary>The last target folder of this session: the next Copy or Move starts with it.</summary>
    private string _lastTransferFolder = "";

    private IFileTransfer Transfer => _services.Transfer ?? throw new InvalidOperationException("No file transfer service");

    [ObservableProperty]
    public partial bool IsTransferVisible { get; private set; }

    [ObservableProperty]
    public partial TransferMode TransferMode { get; private set; }

    /// <summary>"Copy 3 checked files" / "Move 1 checked file".</summary>
    [ObservableProperty]
    public partial string TransferTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string TransferFolder { get; set; } = "";

    partial void OnTransferFolderChanged(string value) => RefreshTransferPlan();

    /// <summary>What to do with a name already taken in the target folder; Replace only while "Allow overwriting files" is on.</summary>
    public IReadOnlyList<Choice<NameTakenChoice>> TransferNameChoices =>
        _settings.Current.AllowOverwritingFiles
            ? [SkipTakenName, NumberTakenName, new(NameTakenChoice.Replace, "Replace the file there (deleted for good)")]
            : [SkipTakenName, NumberTakenName];

    private static readonly Choice<NameTakenChoice> SkipTakenName = new(NameTakenChoice.Skip, "Leave the file out");
    private static readonly Choice<NameTakenChoice> NumberTakenName = new(NameTakenChoice.Number, "Add a number (name_2)");

    [ObservableProperty]
    public partial Choice<NameTakenChoice>? SelectedTransferNameChoice { get; set; }

    partial void OnSelectedTransferNameChoiceChanged(Choice<NameTakenChoice>? value) => RefreshTransferPlan();

    /// <summary>While off, the dialog says how to allow replacing (decision R2-3).</summary>
    public string TransferNameChoiceHint => _settings.Current.AllowOverwritingFiles
        ? "Replace deletes the file in the target folder for good."
        : "Existing files are never replaced. To replace them, turn on Settings > Storage > Allow overwriting files.";

    [ObservableProperty]
    public partial IReadOnlyList<TransferPreviewRow> TransferPreview { get; private set; } = [];

    [ObservableProperty]
    public partial string TransferSummary { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestTransferCommand))]
    public partial int TransferReadyCount { get; private set; }

    /// <summary>The names are being checked in the target folder (a share may be slow).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestTransferCommand))]
    public partial bool IsTransferChecking { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTransferEditing))]
    public partial bool IsTransferConfirmVisible { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsTransferEditing), nameof(TransferCloseText))]
    [NotifyCanExecuteChangedFor(nameof(UndoLastMoveCommand))]
    public partial bool IsTransferring { get; private set; }

    public bool IsTransferEditing => !IsTransferring && !IsTransferConfirmVisible;

    [ObservableProperty]
    public partial string TransferProgressText { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasTransferResult), nameof(TransferCloseText))]
    public partial string TransferResultText { get; private set; } = "";

    public bool HasTransferResult => TransferResultText.Length > 0;

    [ObservableProperty]
    public partial IReadOnlyList<string> TransferFailures { get; private set; } = [];

    /// <summary>A file of the last run is open in another program: Task Manager is offered, like Rename.</summary>
    [ObservableProperty]
    public partial bool IsTransferFileInUse { get; private set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoLastMoveCommand))]
    public partial bool CanUndoMove { get; private set; }

    public string TransferCloseText => HasTransferResult ? "Close" : "Cancel";

    public string TransferStartText => TransferMode == TransferMode.Copy ? "Copy..." : "Move...";

    public string TransferConfirmButtonText => TransferMode == TransferMode.Copy ? "Copy files" : "Move files";

    public string TransferConfirmText
    {
        get
        {
            var count = SizeFormatter.Count(TransferReadyCount, "file", "files");
            var replaced = _transferPlan?.Rows.Count(r => r.Status == TransferStatus.Replaces) ?? 0;
            var replaces = replaced == 0 ? "" : $" {SizeFormatter.Count(replaced, "file", "files")} there will be replaced and deleted for good.";
            return TransferMode == TransferMode.Copy
                ? $"Copy {count} to {TransferFolder.Trim()}?{replaces}"
                : $"Move {count} to {TransferFolder.Trim()}? They leave their folder.{replaces} Undo moves them back.";
        }
    }

    [RelayCommand]
    private void ShowCopy() => OpenTransfer(TransferMode.Copy);

    [RelayCommand]
    private void ShowMove() => OpenTransfer(TransferMode.Move);

    private void OpenTransfer(TransferMode mode)
    {
        var files = _list.ScopeFiles.Where(f => f.IsChecked).Select(f => f.Path).ToList();
        if (files.Count == 0)
        {
            Notice.Show(mode == TransferMode.Copy ? "Check the files to copy first." : "Check the files to move first.", NoticeKind.Warning);
            return;
        }

        _transferSources = files;
        TransferMode = mode;
        TransferTitle = $"{(mode == TransferMode.Copy ? "Copy" : "Move")} {SizeFormatter.Count(files.Count, "checked file", "checked files")}";
        TransferResultText = "";
        TransferFailures = [];
        IsTransferFileInUse = false;
        IsTransferConfirmVisible = false;
        OnPropertyChanged(nameof(TransferNameChoices));
        OnPropertyChanged(nameof(TransferNameChoiceHint));
        OnPropertyChanged(nameof(TransferStartText));
        OnPropertyChanged(nameof(TransferConfirmButtonText));
        if (SelectedTransferNameChoice is null || !TransferNameChoices.Contains(SelectedTransferNameChoice))
        {
            SelectedTransferNameChoice = SkipTakenName;
        }

        IsTransferVisible = true;
        if (TransferFolder == _lastTransferFolder)
        {
            RefreshTransferPlan();
        }
        else
        {
            TransferFolder = _lastTransferFolder;
        }
    }

    [RelayCommand]
    private async Task BrowseTransferFolderAsync()
    {
        try
        {
            var start = TransferFolder.Trim().Length > 0 ? TransferFolder.Trim() : PathText.Folder(_transferSources.FirstOrDefault() ?? "");
            if (await _services.Picker.PickFolderAsync(start) is { } picked)
            {
                TransferFolder = picked;
            }
        }
        catch (Exception ex)
        {
            _log.Error("The folder dialog failed", ex);
        }
    }

    /// <summary>Plans again off the UI thread (names are checked on disk); an older answer that comes late is dropped.</summary>
    private async void RefreshTransferPlan()
    {
        try
        {
            if (!IsTransferVisible || IsTransferring)
            {
                return;
            }

            var version = ++_transferPlanVersion;
            var folder = TransferFolder.Trim().TrimEnd('\\');
            if (folder.Length == 0 || !Path.IsPathFullyQualified(folder + "\\"))
            {
                ShowTransferPlan(null, folder.Length == 0 ? "Choose the target folder." : "Type a full folder path, e.g. D:\\Delivery or \\\\server\\share\\folder.");
                return;
            }

            IsTransferChecking = true;
            var transfer = Transfer;
            var sources = _transferSources.ToList();
            var mode = TransferMode;
            var choice = SelectedTransferNameChoice?.Value ?? NameTakenChoice.Skip;
            var allow = _settings.Current.AllowOverwritingFiles;
            var busy = PathsUsedByQueue();
            var (plan, folderFound) = await Task.Run(() =>
            {
                if (!transfer.FolderExists(folder))
                {
                    return ((TransferPlan?)null, false);
                }

                return (TransferPlanner.Plan(sources, folder, mode, choice, allow, transfer.Exists, p => busy.Contains(PathKey.Normalize(p))), true);
            });
            if (version != _transferPlanVersion)
            {
                return;
            }

            IsTransferChecking = false;
            ShowTransferPlan(plan, folderFound ? null : "The folder is not there or cannot be reached.");
        }
        catch (Exception ex)
        {
            IsTransferChecking = false;
            _log.Error("The Copy / Move preview failed", ex);
            ShowTransferPlan(null, "The names in the target folder could not be checked.");
        }
    }

    private void ShowTransferPlan(TransferPlan? plan, string? problem)
    {
        _transferPlan = plan;
        if (plan is null)
        {
            TransferPreview = [.. _transferSources.Select(p => new TransferPreviewRow(p, PathText.FileName(p), "", "", false))];
            TransferReadyCount = 0;
            TransferSummary = problem ?? "";
            return;
        }

        TransferPreview = [.. plan.Rows.Select(r => new TransferPreviewRow(r.SourcePath, r.Name, r.WillRun ? r.TargetName : "", r.Text, !r.WillRun))];
        TransferReadyCount = plan.RunCount;
        TransferSummary = plan.Summary;
    }

    /// <summary>Sources and outputs of the conversions waiting or running: never moved away nor replaced.</summary>
    private HashSet<string> PathsUsedByQueue()
    {
        var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (_services.Queue is not { } queue)
        {
            return paths;
        }

        foreach (var entry in queue.State.Snapshot().Where(e => !e.IsFinished))
        {
            if (entry.Job is ConversionJob job)
            {
                paths.UnionWith(job.Sources.Select(s => PathKey.Normalize(s.Path)));
                paths.Add(PathKey.Normalize(job.OutputPath));
            }
            else if (entry.Job is CutJob cut)
            {
                paths.Add(PathKey.Normalize(cut.Source.Path));
                paths.Add(PathKey.Normalize(cut.OutputPath));
            }
        }

        return paths;
    }

    private bool CanRequestTransfer() => TransferReadyCount > 0 && !IsTransferChecking;

    [RelayCommand(CanExecute = nameof(CanRequestTransfer))]
    private void RequestTransfer()
    {
        OnPropertyChanged(nameof(TransferConfirmText));
        IsTransferConfirmVisible = true;
    }

    [RelayCommand]
    private void BackToTransferOptions() => IsTransferConfirmVisible = false;

    [RelayCommand]
    private void CancelTransferRun() => _cancelTransfer?.Invoke();

    [RelayCommand]
    private void CloseTransfer()
    {
        if (IsTransferring)
        {
            return;
        }

        _transferPlanVersion++;
        IsTransferChecking = false;
        IsTransferConfirmVisible = false;
        IsTransferVisible = false;
    }

    /// <summary>Copies or moves the ready files on a background thread; the dialog shows the progress and can cancel.</summary>
    [RelayCommand]
    private async Task ConfirmTransferAsync()
    {
        if (_transferPlan is not { } plan || IsTransferring)
        {
            return;
        }

        IsTransferConfirmVisible = false;
        _lastTransferFolder = plan.TargetFolder;
        var move = plan.Mode == TransferMode.Move;
        var items = plan.Rows.Where(r => r.WillRun).Select(r => new TransferItem(r.SourcePath, r.TargetPath, move, r.Status == TransferStatus.Replaces)).ToList();

        // The queue may have taken a file since the preview (a watched folder, the Render Queue): checked again now
        var (refused, allowed) = SplitByQueue(items, i => (move ? [i.Source, i.Target] : [i.Target]));
        var outcomes = refused.Concat(await RunTransfersAsync(allowed, move ? "Moving" : "Copying")).ToList();
        var moved = outcomes.Where(o => o.Done && o.Item.Move && !o.SourceKept).Select(o => (o.Item.Source, o.Item.Target)).ToList();
        if (moved.Count > 0)
        {
            _moveHistory.Push(moved);
            CanUndoMove = true;
        }

        // The dialog stays open: the files are shown where they are now, ready for another Copy or Move
        var now = moved.ToDictionary(m => m.Source, m => m.Target, StringComparer.OrdinalIgnoreCase);
        _transferSources = [.. _transferSources.Select(p => now.TryGetValue(p, out var target) ? target : p)];
        ShowTransferResult(plan.Mode, items.Count, outcomes);
        RefreshTransferPlan();
    }

    private void ShowTransferResult(TransferMode mode, int count, List<TransferOutcome> outcomes)
    {
        var done = outcomes.Count(o => o.Done);
        var cancelled = outcomes.Count < count || outcomes.Any(o => o.Cancelled);
        var failed = outcomes.Where(o => o.Error is not null).ToList();
        TransferResultText = TransferPlanner.ResultLine(mode, done, outcomes.Count(o => !o.Done && !o.Cancelled), cancelled);
        TransferFailures = [.. failed.Select(o => $"{PathText.FileName(o.Item.Source)}: {o.Error}")];
        IsTransferFileInUse = failed.Any(o => RenameMessages.IsInUse(o.Error));
    }

    private bool CanUndoLastMove() => CanUndoMove && !IsTransferring && !IsRenaming;

    /// <summary>Edit > Undo last move and the dialog's Undo: the files of the newest Move go back to where they were (never replacing a file).</summary>
    [RelayCommand(CanExecute = nameof(CanUndoLastMove))]
    private async Task UndoLastMoveAsync()
    {
        var last = _moveHistory.Pop();
        CanUndoMove = _moveHistory.CanUndo;
        if (last.Count == 0)
        {
            return;
        }

        var items = last.Reverse().Select(m => new TransferItem(m.NewPath, m.OldPath, Move: true, Replace: false)).ToList();
        if (!IsTransferVisible)
        {
            // The dialog shows the progress and Cancel (a move back across disks can take long), then the result
            OpenTransferForUndo(items);
        }

        var (refused, allowed) = SplitByQueue(items, i => [i.Source, i.Target]);
        var outcomes = refused.Concat(await RunTransfersAsync(allowed, "Moving back")).ToList();
        var back = outcomes.Count(o => o.Done && !o.SourceKept);
        var failed = outcomes.Where(o => o.Error is not null).ToList();
        foreach (var o in failed)
        {
            _log.Warn($"Not moved back: {o.Item.Source}: {o.Error}");
        }

        // What did not go back (open in a program, used by the queue, cancelled before its turn) stays in the history for another Undo
        var reached = outcomes.Where(o => o.Done).Select(o => o.Item.Source).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var left = last.Where(m => !reached.Contains(m.NewPath)).ToList();
        if (left.Count > 0)
        {
            _moveHistory.Push(left);
            CanUndoMove = true;
        }

        var text = $"Undo: {SizeFormatter.Count(back, "file moved back", "files moved back")}" +
            (left.Count > 0 ? $", {SizeFormatter.Count(left.Count, "file", "files")} not moved back (Undo again to retry)" : "") + ".";
        var now = outcomes.Where(o => o.Done && !o.SourceKept).ToDictionary(o => o.Item.Source, o => o.Item.Target, StringComparer.OrdinalIgnoreCase);
        _transferSources = [.. _transferSources.Select(p => now.TryGetValue(p, out var target) ? target : p)];
        TransferResultText = text;
        TransferFailures = [.. failed.Select(o => $"{PathText.FileName(o.Item.Source)}: {o.Error}")];
        IsTransferFileInUse = failed.Any(o => RenameMessages.IsInUse(o.Error));
        RefreshTransferPlan();
    }

    /// <summary>Edit > Undo last move with the dialog closed: it opens on the moved files, set to move them again to where they were.</summary>
    private void OpenTransferForUndo(List<TransferItem> items)
    {
        _transferPlanVersion++;
        _transferSources = [.. items.Select(i => i.Source)];
        TransferMode = TransferMode.Move;
        TransferTitle = "Undo last move";
        TransferResultText = "";
        TransferFailures = [];
        IsTransferFileInUse = false;
        IsTransferConfirmVisible = false;
        OnPropertyChanged(nameof(TransferNameChoices));
        OnPropertyChanged(nameof(TransferNameChoiceHint));
        OnPropertyChanged(nameof(TransferStartText));
        OnPropertyChanged(nameof(TransferConfirmButtonText));
        SelectedTransferNameChoice ??= SkipTakenName;
        IsTransferVisible = true;
        TransferFolder = PathText.Folder(items[0].Source);
    }

    /// <summary>Items touching a file of a waiting or running conversion are refused (decision R2-3): never moved away nor replaced.</summary>
    private (List<TransferOutcome> Refused, List<TransferItem> Allowed) SplitByQueue(List<TransferItem> items, Func<TransferItem, string[]> paths)
    {
        var busy = PathsUsedByQueue();
        var refused = new List<TransferOutcome>();
        var allowed = new List<TransferItem>();
        foreach (var item in items)
        {
            if (paths(item).Any(p => busy.Contains(PathKey.Normalize(p))))
            {
                refused.Add(new TransferOutcome(item, false, "Used by a conversion in the Render Queue"));
            }
            else
            {
                allowed.Add(item);
            }
        }

        return (refused, allowed);
    }

    /// <summary>
    /// Runs the transfers off the UI thread, one file at a time with its progress, then the list follows: moved rows go to the target
    /// folder, copies join the list when their folder is listed (decision R2-8).
    /// </summary>
    private async Task<IReadOnlyList<TransferOutcome>> RunTransfersAsync(List<TransferItem> items, string verb)
    {
        using var cts = new CancellationTokenSource();
        _cancelTransfer = cts.Cancel;
        var token = cts.Token;
        IsTransferring = true;
        var sizes = items.Select(i => _list.FindFile(i.Source)?.Size ?? 0).ToList();
        TransferProgressText = $"{verb} {SizeFormatter.Count(items.Count, "file", "files")}...";
        var progress = new Progress<(int Index, long Bytes)>(p =>
        {
            var percent = sizes[p.Index] > 0 ? string.Create(CultureInfo.InvariantCulture, $" ({Math.Min(100, p.Bytes * 100 / sizes[p.Index])}%)") : "";
            TransferProgressText = $"{verb} {p.Index + 1} of {items.Count}: {PathText.FileName(items[p.Index].Source)}{percent}...";
        });
        var transfer = Transfer;
        var outcomes = new List<TransferOutcome>();
        try
        {
            // A running analysis keeps the file open, and Windows would refuse to move it
            if (items.Any(i => i.Move))
            {
                await _services.Probes.CancelAndWaitAsync(items.Select(i => i.Source)).ConfigureAwait(true);
            }

            await Task.Run(() =>
            {
                for (var i = 0; i < items.Count && !token.IsCancellationRequested; i++)
                {
                    var index = i;
                    IProgress<(int, long)> report = progress;
                    report.Report((index, 0));
                    var outcome = transfer.Transfer(items[i], new Progress<long>(b => report.Report((index, b))), token);
                    lock (outcomes)
                    {
                        outcomes.Add(outcome);
                    }

                    if (outcome.Cancelled)
                    {
                        break;
                    }
                }
            }, CancellationToken.None);
        }
        catch (Exception ex)
        {
            _log.Error("Copy / Move failed", ex);
        }
        finally
        {
            _cancelTransfer = null;
            IsTransferring = false;
        }

        FollowTransfers(outcomes);
        return outcomes;
    }

    private void FollowTransfers(IReadOnlyList<TransferOutcome> outcomes)
    {
        foreach (var outcome in outcomes.Where(o => o.Done))
        {
            var (source, target) = (outcome.Item.Source, outcome.Item.Target);
            if (outcome.Item.Move && !outcome.SourceKept)
            {
                _list.MoveFile(source, target);
                continue;
            }

            // A copy: listed only when its folder is in the list; a listed file it replaced is read again
            if (_list.FindFile(target) is { } replaced)
            {
                _list.UpdateSize(replaced, _list.FindFile(source)?.Size ?? replaced.Size);
                _list.BeginAnalysisAgain(replaced);
                RestartAnalysis([(target, target)]);
            }
            else if (_list.FindFolder(PathText.Folder(target)) is not null && _list.FindFile(source) is { } original)
            {
                _list.Add(PathText.Folder(target), [new FoundFile(target, original.Size, original.Kind, original.ModifiedUtc, original.CreatedUtc)]);
            }
        }

        StartAnalysisOfNewFiles();
        _checkAnchor = null;
        RefreshRows();
        RefreshStates();
    }
}
