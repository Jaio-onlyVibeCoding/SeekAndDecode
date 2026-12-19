using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Renaming;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>A "Find / Replace with" line of the rename dialog.</summary>
public sealed partial class RenameReplacementViewModel(Action changed, string find = "", string replaceWith = "") : ObservableObject
{
    [ObservableProperty]
    public partial string Find { get; set; } = find;

    [ObservableProperty]
    public partial string ReplaceWith { get; set; } = replaceWith;

    /// <summary>Spaces are invisible in a text box: "(space)", "(3 spaces)" next to it.</summary>
    public string FindHint => Find.Length > 0 && Find.All(c => c == ' ')
        ? (Find.Length == 1 ? "(space)" : $"({Find.Length} spaces)")
        : "";

    [ObservableProperty]
    public partial bool CanMoveUp { get; private set; }

    [ObservableProperty]
    public partial bool CanMoveDown { get; private set; }

    internal void SetPosition(bool canMoveUp, bool canMoveDown)
    {
        CanMoveUp = canMoveUp;
        CanMoveDown = canMoveDown;
    }

    partial void OnFindChanged(string value)
    {
        OnPropertyChanged(nameof(FindHint));
        changed();
    }

    partial void OnReplaceWithChanged(string value) => changed();
}

/// <summary>A line of the rename preview.</summary>
public sealed record RenamePreviewRow(string Path, string OldName, string NewName, string StatusText, bool IsProblem, bool WillRename, string? Detail = null)
{
    /// <summary>Tooltip of the Status cell: the full reason when the column shows a short text.</summary>
    public string StatusTip => Detail ?? StatusText;
}

/// <summary>
/// Renaming source files (spec/35): Enter, double click or the context menu on a row, the batch dialog for the checked files shown, "Fix names" for name alerts, and
/// "Undo last rename". Names are planned in Core, renamed on a background thread, never overwriting; the list follows the new names.
/// </summary>
public sealed partial class FilesPageViewModel
{
    private Action? _cancelRename;
    private IReadOnlyList<RenameProposal> _renamePlan = [];
    private readonly RenameHistory _renameHistory = new();

    /// <summary>Where the files of the last run are now (old path -> current path), for the open dialog.</summary>
    private Dictionary<string, string> _lastMoves = new(StringComparer.OrdinalIgnoreCase);

    public static IReadOnlyList<Choice<RenameCase>> CaseChoices { get; } =
    [
        new(RenameCase.Keep, "Keep case"), new(RenameCase.Lower, "lower case"), new(RenameCase.Upper, "UPPER CASE"),
        new(RenameCase.Title, "Title Case"),
    ];

    public static IReadOnlyList<Choice<NumberPosition>> NumberPositionChoices { get; } =
        [new(NumberPosition.End, "at the end"), new(NumberPosition.Start, "at the start")];

    [ObservableProperty]
    public partial bool IsRenameVisible { get; private set; }

    /// <summary>"Rename 12 checked files" or "Fix names of 3 checked files".</summary>
    [ObservableProperty]
    public partial string RenameTitle { get; private set; } = "";

    public ObservableCollection<RenameReplacementViewModel> RenameReplacements { get; } = [];

    /// <summary>Basic mode: the new name without the extension (spec/35).</summary>
    [ObservableProperty]
    public partial string RenameBaseName { get; set; } = "";

    /// <summary>The "Advanced" section of the dialog is open.</summary>
    [ObservableProperty]
    public partial bool IsRenameAdvancedOpen { get; set; }

    /// <summary>Under the name box: what happens with the extension and with several files.</summary>
    public string RenameBaseNameHint => RenameBaseName.Trim().Length == 0 && _renameTargetCount > 1
        ? "Leave it empty to keep the current names (and change them only with the Advanced options)."
        : _renameTargetCount > 1
        ? $"The {_renameTargetCount} files get this name with a number: {Sample(1)}, {Sample(2)}... The extensions stay."
        : "The extension stays as it is.";

    private int _renameTargetCount;

    private string Sample(int n) => (RenameBaseName.Trim().Length > 0 ? RenameBaseName.Trim() : "name") + "_" + n.ToString("000", System.Globalization.CultureInfo.InvariantCulture);

    partial void OnRenameBaseNameChanged(string value)
    {
        OnPropertyChanged(nameof(RenameBaseNameHint));
        UpdateRenamePreview();
    }

    [ObservableProperty]
    public partial bool RenameMatchCase { get; set; }

    [ObservableProperty]
    public partial bool RenameUseRegex { get; set; }

    [ObservableProperty]
    public partial bool RenameTrimSpaces { get; set; }

    [ObservableProperty]
    public partial Choice<RenameCase> RenameSelectedCase { get; set; } = CaseChoices[0];

    [ObservableProperty]
    public partial string RenamePrefix { get; set; } = "";

    [ObservableProperty]
    public partial string RenameSuffix { get; set; } = "";

    [ObservableProperty]
    public partial bool RenameNumbering { get; set; }

    [ObservableProperty]
    public partial decimal? RenameNumberStart { get; set; } = 1;

    [ObservableProperty]
    public partial decimal? RenameNumberStep { get; set; } = 1;

    [ObservableProperty]
    public partial decimal? RenameNumberDigits { get; set; } = 3;

    [ObservableProperty]
    public partial Choice<NumberPosition> RenameNumberPosition { get; set; } = NumberPositionChoices[0];

    [ObservableProperty]
    public partial string RenameNumberSeparator { get; set; } = "_";

    [ObservableProperty]
    public partial IReadOnlyList<RenamePreviewRow> RenamePreview { get; private set; } = [];

    /// <summary>"12 to rename - 3 unchanged - 1 problem".</summary>
    [ObservableProperty]
    public partial string RenameSummary { get; private set; } = "";

    [ObservableProperty]
    public partial string RenameError { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RequestRenameCommand))]
    public partial int RenameReadyCount { get; private set; }

    /// <summary>Second step: "Rename N files on disk?" before anything is touched.</summary>
    [ObservableProperty]
    public partial bool IsRenameConfirmVisible { get; private set; }

    public string RenameConfirmText =>
        $"Rename {SizeFormatter.Count(RenameReadyCount, "file", "files")} on disk? Names that already exist are skipped, never overwritten. " +
        "Edit > Undo last rename puts the old names back.";

    [ObservableProperty]
    public partial bool IsRenaming { get; private set; }

    [ObservableProperty]
    public partial string RenameProgressText { get; private set; } = "";

    /// <summary>After renaming: what happened, with the files that were skipped and why.</summary>
    [ObservableProperty]
    public partial string RenameResultText { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<string> RenameFailures { get; private set; } = [];

    public bool HasRenameResult => RenameResultText.Length > 0;

    public string RenameCloseText => HasRenameResult ? "Close" : "Cancel";

    /// <summary>The rules and the preview can be changed: always, except while asking for confirmation or renaming.</summary>
    public bool IsRenameEditing => !IsRenameConfirmVisible && !IsRenaming;

    /// <summary>The message over the conversion bar for renames in the list and undo: closes by itself, the list never moves (spec/20).</summary>
    public TimedNotice Notice { get; } = new();

    /// <summary>The text of <see cref="Notice"/>.</summary>
    public string RenameNotice => Notice.Text;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoLastRenameCommand))]
    public partial bool CanUndoRename { get; private set; }

    /// <summary>The checked files shown (the filter decides), in list order: what the dialog renames.</summary>
    private List<FileNode> RenameTargets() => [.. _list.ScopeFiles.Where(f => f.IsChecked)];

    private bool CanRequestRenameDialog() => true;

    /// <summary>Edit > Rename checked files...</summary>
    [RelayCommand(CanExecute = nameof(CanRequestRenameDialog))]
    private void ShowRename() => OpenRename(fixNames: false);

    /// <summary>"Fix names...": the dialog with one replacement per flagged character of the checked files.</summary>
    [RelayCommand]
    private void ShowFixNames() => OpenRename(fixNames: true);

    private bool _renameFixNames;

    private string RenameTitleFor(int count) => _renameFixNames
        ? $"Fix names of {SizeFormatter.Count(count, "checked file", "checked files")}"
        : $"Rename {SizeFormatter.Count(count, "checked file", "checked files")}";

    private void OpenRename(bool fixNames)
    {
        var targets = RenameTargets();
        if (targets.Count == 0)
        {
            Notice.Show("Check the files to rename first.", NoticeKind.Warning);
            return;
        }

        _renaming = true;
        RenameReplacements.Clear();
        if (fixNames)
        {
            var fixes = RenamePlanner.SuggestFixes(targets.Select(f => f.Alerts));
            if (fixes.Count == 0)
            {
                _renaming = false;
                Notice.Show("None of the checked files has characters to fix.", NoticeKind.Info);
                return;
            }

            foreach (var fix in fixes)
            {
                RenameReplacements.Add(new RenameReplacementViewModel(UpdateRenamePreview, fix.Find, fix.ReplaceWith));
            }
        }
        else
        {
            RenameReplacements.Add(new RenameReplacementViewModel(UpdateRenamePreview));
        }

        RenameMatchCase = fixNames;
        RenameUseRegex = false;
        RenameTrimSpaces = false;
        RenameSelectedCase = CaseChoices[0];
        RenamePrefix = "";
        RenameSuffix = "";
        RenameNumbering = false;
        _renameTargetCount = targets.Count;
        _renameOrder = [.. targets.Select(f => f.Path)];
        _renameListOrder = [.. _renameOrder];
        SelectedRenameRow = null;
        OnPropertyChanged(nameof(CanReorderRename));
        RenameBaseName = !fixNames && targets.Count == 1 ? Path.GetFileNameWithoutExtension(targets[0].Name) : "";
        IsRenameAdvancedOpen = fixNames;
        OnPropertyChanged(nameof(RenameBaseNameHint));
        _renaming = false;
        _renameFixNames = fixNames;
        RenameTitle = RenameTitleFor(targets.Count);
        RenameResultText = "";
        ClearRenameFailures();
        IsRenameConfirmVisible = false;
        Notice.CloseUnlessError();
        IsRenameVisible = true;
        UpdateRenamePreview();
    }

    /// <summary>The files of the dialog in the order used for the numbers (list order at first; the user can change it).</summary>
    private List<string> _renameOrder = [];

    /// <summary>The order of the list when the dialog opened ("Reset order").</summary>
    private List<string> _renameListOrder = [];

    /// <summary>Several files: the order can be changed by dragging the preview rows or with the arrow buttons.</summary>
    public bool CanReorderRename => _renameOrder.Count > 1;

    /// <summary>The preview row selected for the arrow buttons.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(MoveRenameUpCommand), nameof(MoveRenameDownCommand), nameof(MoveRenameToTopCommand), nameof(MoveRenameToBottomCommand))]
    public partial RenamePreviewRow? SelectedRenameRow { get; set; }

    /// <summary>Moves a file of the dialog to another position; the numbers follow the new order. Out-of-range indexes are ignored.</summary>
    public void MoveRenameItem(int from, int to)
    {
        if (from < 0 || from >= _renameOrder.Count || to < 0 || to >= _renameOrder.Count || from == to || !IsRenameEditing)
        {
            return;
        }

        var path = _renameOrder[from];
        _renameOrder.RemoveAt(from);
        _renameOrder.Insert(to, path);
        SelectedRenameRow = RenamePreview.FirstOrDefault(r => r.Path == path);
        UpdateRenamePreview();
        NotifyRenameMoves();
    }

    private int SelectedRenameIndex => SelectedRenameRow is { } row ? _renameOrder.IndexOf(row.Path) : -1;

    private bool CanMoveRenameUp() => SelectedRenameIndex > 0;

    private bool CanMoveRenameDown() => SelectedRenameIndex >= 0 && SelectedRenameIndex < _renameOrder.Count - 1;

    [RelayCommand(CanExecute = nameof(CanMoveRenameUp))]
    private void MoveRenameUp() => MoveRenameItem(SelectedRenameIndex, SelectedRenameIndex - 1);

    [RelayCommand(CanExecute = nameof(CanMoveRenameDown))]
    private void MoveRenameDown() => MoveRenameItem(SelectedRenameIndex, SelectedRenameIndex + 1);

    [RelayCommand(CanExecute = nameof(CanMoveRenameUp))]
    private void MoveRenameToTop() => MoveRenameItem(SelectedRenameIndex, 0);

    [RelayCommand(CanExecute = nameof(CanMoveRenameDown))]
    private void MoveRenameToBottom() => MoveRenameItem(SelectedRenameIndex, _renameOrder.Count - 1);

    /// <summary>Back to the order of the list.</summary>
    [RelayCommand]
    private void ResetRenameOrder()
    {
        _renameOrder = [.. _renameListOrder];
        UpdateRenamePreview();
        NotifyRenameMoves();
    }

    private void NotifyRenameMoves()
    {
        MoveRenameUpCommand.NotifyCanExecuteChanged();
        MoveRenameDownCommand.NotifyCanExecuteChanged();
        MoveRenameToTopCommand.NotifyCanExecuteChanged();
        MoveRenameToBottomCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private void AddRenameReplacement() => RenameReplacements.Add(new RenameReplacementViewModel(UpdateRenamePreview));

    [RelayCommand]
    private void RemoveRenameReplacement(RenameReplacementViewModel? line)
    {
        if (line is not null && RenameReplacements.Remove(line))
        {
            UpdateRenamePreview();
        }
    }

    /// <summary>The lines apply from the top: the result of one is what the next one reads, so the order matters.</summary>
    [RelayCommand]
    private void MoveRenameReplacementUp(RenameReplacementViewModel? line) => MoveRenameReplacement(line, -1);

    [RelayCommand]
    private void MoveRenameReplacementDown(RenameReplacementViewModel? line) => MoveRenameReplacement(line, 1);

    private void MoveRenameReplacement(RenameReplacementViewModel? line, int delta)
    {
        var index = line is null ? -1 : RenameReplacements.IndexOf(line);
        if (index >= 0 && index + delta >= 0 && index + delta < RenameReplacements.Count)
        {
            RenameReplacements.Move(index, index + delta);
            UpdateRenamePreview();
        }
    }

    private void RefreshReplacementPositions()
    {
        for (var i = 0; i < RenameReplacements.Count; i++)
        {
            RenameReplacements[i].SetPosition(i > 0, i < RenameReplacements.Count - 1);
        }
    }

    public RenameOptions CurrentRenameOptions => new()
    {
        BaseName = RenameBaseName,
        Replacements = new(RenameReplacements.Select(r => new RenameReplacement(r.Find, r.ReplaceWith))),
        MatchCase = RenameMatchCase,
        UseRegex = RenameUseRegex,
        TrimSpaces = RenameTrimSpaces,
        Case = RenameSelectedCase.Value,
        Prefix = RenamePrefix,
        Suffix = RenameSuffix,
        Numbering = RenameNumbering,
        NumberStart = (int)Math.Clamp(RenameNumberStart ?? 1, 0, 1_000_000),
        NumberStep = (int)Math.Clamp(RenameNumberStep ?? 1, 1, 1000),
        NumberDigits = (int)Math.Clamp(RenameNumberDigits ?? 3, 1, 9),
        NumberPosition = RenameNumberPosition.Value,
        NumberSeparator = RenameNumberSeparator,
    };

    private bool _renaming;

    partial void OnRenameMatchCaseChanged(bool value) => UpdateRenamePreview();

    partial void OnRenameUseRegexChanged(bool value) => UpdateRenamePreview();

    partial void OnRenameTrimSpacesChanged(bool value) => UpdateRenamePreview();

    partial void OnRenameSelectedCaseChanged(Choice<RenameCase> value) => UpdateRenamePreview();

    partial void OnRenamePrefixChanged(string value) => UpdateRenamePreview();

    partial void OnRenameSuffixChanged(string value) => UpdateRenamePreview();

    partial void OnRenameNumberingChanged(bool value) => UpdateRenamePreview();

    partial void OnRenameNumberStartChanged(decimal? value) => UpdateRenamePreview();

    partial void OnRenameNumberStepChanged(decimal? value) => UpdateRenamePreview();

    partial void OnRenameNumberDigitsChanged(decimal? value) => UpdateRenamePreview();

    partial void OnRenameNumberPositionChanged(Choice<NumberPosition> value) => UpdateRenamePreview();

    partial void OnRenameNumberSeparatorChanged(string value) => UpdateRenamePreview();

    partial void OnIsRenameConfirmVisibleChanged(bool value) => OnPropertyChanged(nameof(IsRenameEditing));

    partial void OnIsRenamingChanged(bool value)
    {
        OnPropertyChanged(nameof(IsRenameEditing));
        OnPropertyChanged(nameof(CanRenameSelected));
    }

    partial void OnRenameResultTextChanged(string value)
    {
        OnPropertyChanged(nameof(HasRenameResult));
        OnPropertyChanged(nameof(RenameCloseText));
        OnPropertyChanged(nameof(IsRenameEditing));
    }

    private void UpdateRenamePreview()
    {
        if (_renaming || !IsRenameVisible)
        {
            return;
        }

        var keep = SelectedRenameRow?.Path;
        _renamePlan = RenamePlanner.Plan(_renameOrder, CurrentRenameOptions, out var error);
        RenameError = error ?? "";
        // A file the last run could not rename shows why in Status (for example the program that keeps it open); it can be tried again
        RenamePreview = [.. _renamePlan.Select(p => p.WillRename && _lastRenameErrors.TryGetValue(p.OldPath, out var failed)
            ? new RenamePreviewRow(p.OldPath, p.OldName, p.NewName, RenameMessages.FailedStatus(failed), true, true, $"Not renamed: {failed}")
            : new RenamePreviewRow(
                p.OldPath, p.OldName, p.Status == RenameStatus.Unchanged ? "" : p.NewName, p.Message,
                p.Status is RenameStatus.Invalid or RenameStatus.Duplicate, p.WillRename))];
        SelectedRenameRow = keep is null ? null : RenamePreview.FirstOrDefault(r => r.Path == keep);
        RenameReadyCount = _renamePlan.Count(p => p.WillRename);
        var unchanged = _renamePlan.Count(p => p.Status == RenameStatus.Unchanged);
        var problems = _renamePlan.Count(p => p.Status is RenameStatus.Invalid or RenameStatus.Duplicate);
        RenameSummary = $"{RenameReadyCount.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} to rename - " +
            $"{unchanged.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} unchanged - " +
            SizeFormatter.Count(problems, "problem", "problems");
    }

    private bool CanRequestRename() => RenameReadyCount > 0;

    [RelayCommand(CanExecute = nameof(CanRequestRename))]
    private void RequestRename()
    {
        OnPropertyChanged(nameof(RenameConfirmText));
        IsRenameConfirmVisible = true;
    }

    [RelayCommand]
    private void BackToRenameRules() => IsRenameConfirmVisible = false;

    /// <summary>Renames the ready files on a background thread; the dialog shows the progress and can cancel between files.</summary>
    [RelayCommand]
    private async Task ConfirmRenameAsync()
    {
        IsRenameConfirmVisible = false;
        RenameResultText = "";
        ClearRenameFailures();
        var items = _renamePlan.Where(p => p.WillRename).Select(p => (p.OldPath, p.NewPath)).ToList();
        var outcomes = await RunRenamesAsync(items, "Renaming");
        var renamed = outcomes.Where(o => o.Renamed).ToList();
        _renameHistory.Push(renamed.Select(o => (o.OldPath, o.NewPath)));
        CanUndoRename = _renameHistory.CanUndo;
        var skipped = items.Count - renamed.Count;
        var cancelled = outcomes.Any(o => o.Error == RenameCancelled);
        var result = $"{SizeFormatter.Count(renamed.Count, "file renamed", "files renamed")}" +
            (skipped > 0 ? $", {SizeFormatter.Count(skipped, "file", "files")} not renamed" : "") +
            (cancelled ? " (cancelled)" : "") + ".";

        // The dialog stays open with the result and shows the files under their new names, ready for the next rename (user 2026-11-04)
        SetRenameFailures(outcomes);
        RenameResultText = result;
        FollowRenamesInDialog();
    }

    /// <summary>Why the last run could not rename a file, by the file's current path: shown in the Status column of the preview.</summary>
    private Dictionary<string, string> _lastRenameErrors = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>A file of the last run is open in another program: the dialog offers Task Manager to close it (spec/35).</summary>
    [ObservableProperty]
    public partial bool IsRenameFileInUse { get; private set; }

    private void SetRenameFailures(IReadOnlyList<RenameOutcome> outcomes)
    {
        var failed = outcomes.Where(o => !o.Renamed && o.Error != RenameCancelled).ToList();
        RenameFailures = [.. failed.Select(o => $"{Path.GetFileName(o.OldPath)}: {o.Error}")];
        _lastRenameErrors = failed.ToDictionary(
            o => _lastMoves.TryGetValue(o.OldPath, out var now) ? now : o.OldPath, o => o.Error ?? "", StringComparer.OrdinalIgnoreCase);
        IsRenameFileInUse = failed.Any(o => RenameMessages.IsInUse(o.Error));
    }

    private void ClearRenameFailures()
    {
        RenameFailures = [];
        _lastRenameErrors = new(StringComparer.OrdinalIgnoreCase);
        IsRenameFileInUse = false;
    }

    /// <summary>Opens Windows Task Manager, where the user can close the program that keeps a file open. The app closes nothing itself.</summary>
    [RelayCommand]
    private void OpenTaskManager() => _services.Shell.OpenTaskManager();

    /// <summary>
    /// The "-" at the end of a preview row: the file leaves this rename and its check box in the list is cleared (user 2026-11-04).
    /// The last file closes the dialog.
    /// </summary>
    [RelayCommand]
    private void RemoveFromRename(RenamePreviewRow? row)
    {
        if (row is null || !IsRenameEditing)
        {
            return;
        }

        if (_list.FindFile(row.Path) is { } file)
        {
            _list.SetChecked(file, false);
        }

        _renameOrder.RemoveAll(p => string.Equals(p, row.Path, StringComparison.OrdinalIgnoreCase));
        _renameListOrder.RemoveAll(p => string.Equals(p, row.Path, StringComparison.OrdinalIgnoreCase));
        _lastRenameErrors.Remove(row.Path);
        RefreshRows();
        if (_renameOrder.Count == 0)
        {
            CloseRename();
            return;
        }

        _renameTargetCount = _renameOrder.Count;
        RenameTitle = RenameTitleFor(_renameOrder.Count);
        OnPropertyChanged(nameof(CanReorderRename));
        OnPropertyChanged(nameof(RenameBaseNameHint));
        if (SelectedRenameRow?.Path == row.Path)
        {
            SelectedRenameRow = null;
        }

        UpdateRenamePreview();
        NotifyRenameMoves();
    }

    /// <summary>Error of a file the run did not reach because it was cancelled (Core <see cref="RenameSequence"/>).</summary>
    private const string RenameCancelled = "Cancelled";

    /// <summary>
    /// After a rename or an undo with the dialog open: its files take their current paths and the preview is computed again, so the
    /// user can go on renaming. The numbering order follows the list again unless the user had changed it.
    /// </summary>
    private void FollowRenamesInDialog()
    {
        if (!IsRenameVisible)
        {
            return;
        }

        string Map(string path) => _lastMoves.TryGetValue(path, out var moved) ? moved : path;
        var customised = !_renameOrder.SequenceEqual(_renameListOrder, StringComparer.OrdinalIgnoreCase);
        var selected = SelectedRenameRow is { } row ? Map(row.Path) : null;
        _renameOrder = [.. _renameOrder.Select(Map)];
        var inDialog = _renameOrder.ToHashSet(StringComparer.OrdinalIgnoreCase);
        var listOrder = _list.ScopeFiles.Select(f => f.Path).Where(inDialog.Contains).ToList();
        listOrder.AddRange(_renameOrder.Where(p => !listOrder.Contains(p, StringComparer.OrdinalIgnoreCase)));
        _renameListOrder = listOrder;
        if (!customised)
        {
            _renameOrder = [.. listOrder];
        }

        SelectedRenameRow = null;
        UpdateRenamePreview();
        SelectedRenameRow = selected is null ? null : RenamePreview.FirstOrDefault(r => string.Equals(r.Path, selected, StringComparison.OrdinalIgnoreCase));
        NotifyRenameMoves();
    }

    [RelayCommand]
    private void CancelRenameRun() => _cancelRename?.Invoke();

    [RelayCommand]
    private void CloseRename()
    {
        if (IsRenaming)
        {
            return;
        }

        IsRenameVisible = false;
        IsRenameConfirmVisible = false;
        RenameResultText = "";
        ClearRenameFailures();
    }

    private bool CanUndo() => CanUndoRename && !IsRenaming;

    /// <summary>
    /// Edit > Undo last rename, as many times as there are steps (spec/35): the files of the newest batch or single rename get their old
    /// names back. A file still open in a program stays in the history, so Ctrl+Z after closing it finishes the job; any other failure
    /// (file gone, name taken) cannot be retried and leaves the history.
    /// </summary>
    [RelayCommand(CanExecute = nameof(CanUndo))]
    private async Task UndoLastRenameAsync()
    {
        var items = _renameHistory.Pop().Select(r => (r.NewPath, r.OldPath)).Reverse().ToList();
        CanUndoRename = false;
        var selectedPath = SelectedRow?.FullPath;
        var outcomes = await RunRenamesAsync(items, "Undoing the last rename");
        KeepSelectionAfterUndo(selectedPath, outcomes);
        _renameHistory.Push(outcomes.Where(o => !o.Renamed && RenameMessages.IsInUse(o.Error)).Reverse().Select(o => (o.NewPath, o.OldPath)));
        CanUndoRename = _renameHistory.CanUndo;
        var failed = outcomes.Count(o => !o.Renamed);
        var more = _renameHistory.Count == 0 ? "" : $" {SizeFormatter.Count(_renameHistory.Count, "more rename", "more renames")} can be undone (Ctrl+Z).";
        var message = (failed == 0
            ? $"Old names restored ({SizeFormatter.Count(outcomes.Count, "file", "files")})."
            : $"Old names restored for {outcomes.Count - failed} of {items.Count} files; the others are listed in the log.") + more;
        if (IsRenameVisible)
        {
            // Undo from the dialog: the result and the refreshed preview stay in the dialog
            SetRenameFailures(outcomes);
            RenameResultText = message;
            FollowRenamesInDialog();
        }
        else
        {
            Notice.Show(message, failed == 0 ? NoticeKind.Success : failed == outcomes.Count ? NoticeKind.Error : NoticeKind.Warning);
        }
    }

    /// <summary>The selected file got its old name back: its row is a new one, so selection and focus move to it and Enter keeps working.</summary>
    private void KeepSelectionAfterUndo(string? selectedPath, IReadOnlyList<RenameOutcome> outcomes)
    {
        var undone = outcomes.FirstOrDefault(o => o.Renamed && string.Equals(o.OldPath, selectedPath, StringComparison.OrdinalIgnoreCase));
        var row = undone is null || IsRenameVisible ? null : Rows.FirstOrDefault(r => string.Equals(r.FullPath, undone.NewPath, StringComparison.OrdinalIgnoreCase));
        if (row is not null)
        {
            SelectedRow = row;
            SelectionFollowedUndo?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>Raised when an undo moved the selection to the file's row: the view gives that row the focus.</summary>
    public event EventHandler? SelectionFollowedUndo;

    /// <summary>Raised when editing of a row starts: the view moves the focus into its name box.</summary>
    public event EventHandler<FileRowViewModel>? EditStarted;

    /// <summary>Edit > Rename selected file (Enter).</summary>
    [RelayCommand]
    private void RenameSelected() => BeginEditSelected();

    /// <summary>Edit the name of the selected file in the list.</summary>
    public void BeginEditSelected()
    {
        if (SelectedRow is { IsFile: true } row && !IsRenaming)
        {
            row.EditName = row.Name;
            row.IsEditing = true;
            EditStarted?.Invoke(this, row);
        }
    }

    public void CancelEdit(FileRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        row.IsEditing = false;
        RefreshIfPutOffByEdit();
    }

    /// <summary>Enter or leaving the box while editing a name: renames the file when the name changed and is allowed.</summary>
    public async Task CommitEditAsync(FileRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (!row.IsEditing)
        {
            return;
        }

        row.IsEditing = false;
        var proposal = RenamePlanner.PlanSingle(row.FullPath, row.EditName.Trim());
        if (proposal.Status == RenameStatus.Unchanged)
        {
            RefreshIfPutOffByEdit();
            return;
        }

        if (!proposal.WillRename)
        {
            ShowError($"Not renamed: {proposal.Message}.");
            return;
        }

        var outcomes = await RunRenamesAsync([(proposal.OldPath, proposal.NewPath)], "Renaming");
        var outcome = outcomes.Count > 0 ? outcomes[0] : null;
        if (outcome is { Renamed: true })
        {
            _renameHistory.Push([(outcome.OldPath, outcome.NewPath)]);
            CanUndoRename = true;
            Notice.Show($"Renamed \"{proposal.OldName}\" to \"{proposal.NewName}\".", NoticeKind.Success);
        }
        else
        {
            ShowError($"Could not rename \"{proposal.OldName}\": {outcome?.Error ?? "cancelled"}.");
        }
    }

    /// <summary>The new path of a file renamed by the last rename, or the same path when it was not renamed.</summary>
    public string LastRenamedPath(string oldPath) =>
        _renameHistory.Latest.FirstOrDefault(r => string.Equals(r.OldPath, oldPath, StringComparison.OrdinalIgnoreCase)).NewPath ?? oldPath;

    [RelayCommand]
    private void CloseRenameNotice() => Notice.Close();

    /// <summary>An error message: it stays until Close; the log keeps it too.</summary>
    private void ShowError(string message)
    {
        _log.Warn(message);
        Notice.Show(message, NoticeKind.Error);
    }

    /// <summary>How long a message stays (user 2026-11-05).</summary>
    internal static readonly TimeSpan NoticeTimeout = TimeSpan.FromSeconds(TimedNotice.Seconds);

    /// <summary>For tests: the countdown runs (headless tests do not wait for timers).</summary>
    internal bool IsNoticeCountdownRunning => Notice.IsCountingDown;

    /// <summary>The countdown ended: the message closes. For tests.</summary>
    internal void ExpireNotice() => Notice.Close();

    /// <summary>The selected row is a file: the list's context menu can offer Rename.</summary>
    public bool CanRenameSelected => SelectedRow is { IsFile: true } && !IsRenaming;

    partial void OnSelectedRowChanged(FileRowViewModel? value)
    {
        OnPropertyChanged(nameof(CanRenameSelected));
        MarkRowSeen(value);
    }

    /// <summary>
    /// Runs the renamer off the UI thread in the safe order (Core <see cref="RenameSequence"/>: a file waits until its new name is freed,
    /// swapped names go through a temporary name) and moves the rows to where the files are now. Returns one outcome per file.
    /// </summary>
    private async Task<IReadOnlyList<RenameOutcome>> RunRenamesAsync(List<(string OldPath, string NewPath)> items, string verb)
    {
        using var cts = new CancellationTokenSource();
        _cancelRename = cts.Cancel;
        var token = cts.Token;
        IsRenaming = true;
        UndoLastRenameCommand.NotifyCanExecuteChanged();
        RenameProgressText = $"{verb} {SizeFormatter.Count(items.Count, "file", "files")}...";
        var steps = RenameSequence.Build(items);
        var progress = new Progress<int>(done => RenameProgressText = $"{verb}: {Math.Min(done, items.Count)} of {items.Count}...");
        IReadOnlyList<RenameFileResult> summary;
        List<(string OldPath, string NewPath)> moves = [];
        try
        {
            // A running analysis keeps the file open, and Windows would refuse the rename
            await _services.Probes.CancelAndWaitAsync(items.Select(i => i.OldPath)).ConfigureAwait(true);
            summary = await Task.Run(() => RunSteps(items, steps, moves, progress, token), CancellationToken.None);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Error("Rename failed", ex);
            summary = [];
        }
        finally
        {
            _cancelRename = null;
            IsRenaming = false;
            UndoLastRenameCommand.NotifyCanExecuteChanged();
        }

        _lastMoves = summary.ToDictionary(s => s.OldPath, s => s.CurrentPath, StringComparer.OrdinalIgnoreCase);
        // The list follows the moves in the order they happened (a name is freed before another file takes it)
        foreach (var (oldPath, newPath) in moves)
        {
            _list.RenameFile(oldPath, newPath);
        }

        RestartAnalysis(items);
        _checkAnchor = null;
        RefreshRows();
        return [.. summary.Select(s => new RenameOutcome(s.OldPath, s.NewPath, s.Renamed, s.Error))];
    }

    /// <summary>The steps, then any file left on a temporary name is moved back to its old name (never cancelled).</summary>
    private List<RenameFileResult> RunSteps(
        List<(string OldPath, string NewPath)> items, IReadOnlyList<RenameStep> steps, List<(string OldPath, string NewPath)> moves,
        IProgress<int> progress, CancellationToken token)
    {
        var outcomes = _services.Renamer.Rename([.. steps.Select(s => (s.OldPath, s.NewPath))], progress, token);
        var results = outcomes.Select((o, i) => new RenameStepResult(steps[i], o.Renamed, o.Error)).ToList();
        moves.AddRange(outcomes.Where(o => o.Renamed).Select(o => (o.OldPath, o.NewPath)));
        var summary = RenameSequence.Summarize(items, results).ToList();
        var stranded = RenameSequence.Stranded(summary);
        if (stranded.Count == 0)
        {
            return summary;
        }

        var back = _services.Renamer.Rename(stranded, null, CancellationToken.None);
        moves.AddRange(back.Where(o => o.Renamed).Select(o => (o.OldPath, o.NewPath)));
        for (var i = 0; i < summary.Count; i++)
        {
            var file = summary[i];
            var restore = back.FirstOrDefault(b => string.Equals(b.OldPath, file.CurrentPath, StringComparison.OrdinalIgnoreCase));
            if (restore is null)
            {
                continue;
            }

            summary[i] = restore.Renamed
                ? file with { CurrentPath = file.OldPath }
                : file with { Error = $"{file.Error}; it is now named \"{Path.GetFileName(file.CurrentPath)}\"" };
        }

        return summary;
    }
}
