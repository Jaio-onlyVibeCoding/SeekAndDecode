using System.Globalization;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Files page: background analysis of the files (spec/40) and the columns. Results are applied in batches on the UI thread so a long
/// analysis never floods it (spec/70: at most about 10 updates per second).
/// </summary>
public sealed partial class FilesPageViewModel
{
    private static readonly TimeSpan ResultsInterval = TimeSpan.FromMilliseconds(150);
    private static readonly TimeSpan FilteredRefreshInterval = TimeSpan.FromSeconds(1);

    private readonly Dictionary<FileNode, FileRowViewModel> _fileRows = [];
    private int _resultsScheduled;
    private DateTime _lastFilteredRefresh = DateTime.MinValue;

    /// <summary>Shared by the header and the rows.</summary>
    public ColumnsLayout Columns { get; }

    /// <summary>Width of the Name cell of the rows.</summary>
    [ObservableProperty]
    public partial double NameColumnWidth { get; private set; } = ListColumns.DefaultNameWidth;

    /// <summary>Some columns are locked (decision M5-12): the dashed line shows at their right.</summary>
    [ObservableProperty]
    public partial bool HasLockedColumns { get; private set; }

    /// <summary>Where the dashed line is, from the left edge of the list (check box column included); it never scrolls.</summary>
    [ObservableProperty]
    public partial double LockLineX { get; private set; }

    /// <summary>Width of the part of a row that does not scroll sideways: the check box and the locked columns.</summary>
    [ObservableProperty]
    public partial double LockedAreaWidth { get; private set; } = ColumnsLayout.CheckWidth;

    /// <summary>One transform for all the rows and the titles: the locked part follows the horizontal scrolling so that it stays in place.</summary>
    public Avalonia.Media.TranslateTransform LockShift { get; } = new();

    /// <summary>Some columns are locked at the right (decision R5-2): a dashed line shows at their left.</summary>
    [ObservableProperty]
    public partial bool HasLockedRightColumns { get; private set; }

    /// <summary>Where the dashed line of Lock Right is, from the left edge of the list; it follows the visible part, not the scrolling.</summary>
    [ObservableProperty]
    public partial double LockRightLineX { get; private set; }

    /// <summary>
    /// One transform for the columns locked at the right, rows and titles (decision R5-2): they stay just left of the pinned Actions column
    /// while the list scrolls sideways, and never go right of their own place (a list that fits shows them where they are).
    /// </summary>
    public Avalonia.Media.TranslateTransform LockRightShift { get; } = new();

    private void OnColumnsChanged()
    {
        NameColumnWidth = Columns.NameWidth;
        HasLockedColumns = Columns.LockedCount > 0;
        LockedAreaWidth = ColumnsLayout.CheckWidth + Columns.LockedWidth;
        LockLineX = LockedAreaWidth;
        HasLockedRightColumns = Columns.LockedRightCount > 0;
        UpdateLockRight();
    }

    /// <summary>The right lock follows the scrolling and the visible width (from <see cref="PinActions"/>) and the columns.</summary>
    private void UpdateLockRight()
    {
        var actionsLeft = _pinnedOffset + Math.Max(0, _pinnedViewport - ActionsReservedWidth);
        var shift = Math.Min(0, actionsLeft - (ColumnsLayout.CheckWidth + Columns.TotalWidth));
        LockRightShift.X = shift;
        LockRightLineX = ColumnsLayout.CheckWidth + Columns.LockedRightStart + shift - _pinnedOffset;
    }

    /// <summary>A column title was dragged before the shown column at <paramref name="visibleIndex"/> (decision M5-12); saved.</summary>
    public void MoveColumn(ListColumn column, int visibleIndex)
    {
        if (Columns.Move(column, visibleIndex))
        {
            CommitColumnWidths();
        }
    }

    /// <summary>Right click on a title > Lock Left (null: unlocks the left only); saved.</summary>
    public void LockColumns(ListColumn? column)
    {
        Columns.Lock(column);
        CommitColumnWidths();
    }

    /// <summary>Right click on a title > Lock Right (decision R5-2; null: unlocks the right only); saved.</summary>
    public void LockColumnsRight(ListColumn? column)
    {
        Columns.LockRight(column);
        CommitColumnWidths();
    }

    /// <summary>Right click on a title > Unlock columns: both locks go; saved.</summary>
    public void UnlockColumns()
    {
        Columns.Unlock();
        CommitColumnWidths();
    }

    /// <summary>View > Columns: one item per column except Name.</summary>
    public IReadOnlyList<ColumnChoice> ColumnChoices { get; }

    internal HighlightMatcher Highlights { get; private set; } = HighlightMatcher.Empty;

    internal AcceptedMatcher AcceptedFiles { get; private set; } = AcceptedMatcher.Empty;

    /// <summary>Files are being analysed: the status bar shows an animated indicator.</summary>
    [ObservableProperty]
    public partial bool IsAnalysing { get; private set; }

    /// <summary>"Analysing 120 of 5,000 files".</summary>
    [ObservableProperty]
    public partial string AnalysisText { get; private set; } = "";

    /// <summary>"2 files could not be read" (empty when none).</summary>
    [ObservableProperty]
    public partial string AnalysisProblemText { get; private set; } = "";

    /// <summary>"12 files not analysed": the analysis of network disks is switched off, which is no problem (empty when none).</summary>
    [ObservableProperty]
    public partial string NotAnalysedText { get; private set; } = "";

    /// <summary>Waits for every analysis in progress and applies the results (tests; the timer does it otherwise).</summary>
    public async Task WhenAnalysisIdle()
    {
        await _services.Probes.WhenIdle.ConfigureAwait(true);
        ApplyProbeResults();
    }

    /// <summary>Takes the finished analyses into the list and updates only the rows they touch.</summary>
    public void ApplyProbeResults()
    {
        Interlocked.Exchange(ref _resultsScheduled, 0);
        var results = _services.Probes.Drain();
        if (results.Count == 0)
        {
            RefreshAnalysisStatus();
            return;
        }

        foreach (var completion in results)
        {
            if (_list.SetProbeResult(completion.Path, completion.Result) is { } file && _fileRows.TryGetValue(file, out var row))
            {
                row.RefreshCells();
            }
        }

        RefreshAnalysisStatus();
        RaiseMediaChanged();
        if (!_filterFollowsAnalysis && Sort is null && ListView != ListViewMode.ByGroup)
        {
            return;
        }

        // A name being typed in the list is not taken away by rows moving: the order waits for the end of the edit
        if ((Sort is not null || ListView == ListViewMode.ByGroup) && SelectedRow is { IsEditing: true })
        {
            _refreshAfterEdit = true;
            return;
        }

        // Files join, leave or move; the whole list is walked, so not on every batch of a long analysis, and a long list waits longer
        var now = DateTime.UtcNow;
        if (_list.PendingProbeCount == 0 || now - _lastFilteredRefresh >= _filteredRefreshGap)
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            RefreshRows();
            _lastFilteredRefresh = DateTime.UtcNow;
            _filteredRefreshGap = TimeSpan.FromTicks(Math.Max(FilteredRefreshInterval.Ticks, watch.Elapsed.Ticks * RefreshIdleFactor));
        }
    }

    /// <summary>At most 1 part in this many of the time goes to walking the list during an analysis.</summary>
    private const int RefreshIdleFactor = 20;

    private TimeSpan _filteredRefreshGap = FilteredRefreshInterval;

    /// <summary>Results arrived during an edit of a name in a sorted list: the rows have not followed yet.</summary>
    private bool _refreshAfterEdit;

    /// <summary>A name is no longer being edited and nothing else will refresh the rows.</summary>
    private void RefreshIfPutOffByEdit()
    {
        if (_refreshAfterEdit)
        {
            RefreshRows();
        }
    }

    /// <summary>Right click > Copy row: the name and every column shown, separated by tabs, ready to paste in a spreadsheet.</summary>
    public string RowAsText(FileRowViewModel row)
    {
        ArgumentNullException.ThrowIfNull(row);
        return string.Join('\t', Columns.Visible.Select(c => c.Column == ListColumn.Name ? row.Name : row.CellFor(c.Column).Text));
    }

    /// <summary>The clipboard refused a text (another program may be holding it).</summary>
    public void NoteCopyFailed(Exception error)
    {
        ArgumentNullException.ThrowIfNull(error);
        _log.Error("Copy to the clipboard failed", error);
        Notice.Show($"Could not copy: {error.Message}", NoticeKind.Error);
    }

    [RelayCommand]
    private void ResetColumns()
    {
        // Widths, shown columns, starting order and no lock (decision M5-12)
        Columns.Load(ListColumns.Defaults, null);
        CommitColumnWidths();
        foreach (var choice in ColumnChoices)
        {
            choice.Sync();
        }

        ClearSortOnHiddenColumn();
    }

    /// <summary>The order never hangs on a column that is not on screen.</summary>
    private void ClearSortOnHiddenColumn()
    {
        if (Sort is { } sort && !Columns.IsVisible(sort.Column))
        {
            Sort = null;
        }
    }

    /// <summary>The header drag ended, or the order, the lock or the shown columns changed: all saved.</summary>
    public void CommitColumnWidths()
    {
        var columns = Columns.ToSettings();
        var locked = Columns.Locked;
        var lockedRight = Columns.LockedRight;
        _settings.Update(s => s with { Ui = s.Ui with { Columns = columns, LockedColumn = locked, LockedRightColumn = lockedRight } });
    }

    /// <summary>Space before the name in a file row: the place of the arrow and of the file icon, with their margins (FilesPageView.axaml).</summary>
    private const double NameCellStart = 18 + 6 + 16 + 6;

    /// <summary>Space taken by each small icon before the name: error, timeout, name alert.</summary>
    private const double NameCellIcon = 16 + 6;

    /// <summary>So that rounding never trims the last letter.</summary>
    private const double FitSlack = 2;

    /// <summary>
    /// Double click on the handle of a column (spec/40): the width of its longest cell among the files shown; the title and the folders do not
    /// count. With no text in any file the width stays. <paramref name="measure"/> gives the width of a text, normal or semibold.
    /// </summary>
    public void FitColumnToFiles(ListColumn column, Func<string, bool, double> measure)
    {
        ArgumentNullException.ThrowIfNull(measure);
        var files = Rows.Where(r => r.IsFile);
        var width = column == ListColumn.Name ? WidestName(files, measure) : WidestCell(files, column, measure);
        if (width > 0)
        {
            Columns.SetWidth(column, Math.Ceiling(width + FitSlack));
            CommitColumnWidths();
        }
    }

    private static double WidestName(IEnumerable<FileRowViewModel> files, Func<string, bool, double> measure)
    {
        static double Start(FileRowViewModel row) => row.Indent.Left + NameCellStart
            + (row.HasProbeError || row.HasProbeTimeout ? NameCellIcon : 0)
            + (row.HasAlerts ? NameCellIcon : 0);

        // A rough width for the choice: about 7 px for each letter
        var widest = ColumnFit.Widest(files, r => Start(r) + (r.Name.Length * 7d));
        return widest.Count == 0 ? 0 : widest.Max(r => Start(r) + r.NameRuns.Sum(run => measure(run.Text, run.IsFlagged)));
    }

    private static double WidestCell(IEnumerable<FileRowViewModel> files, ListColumn column, Func<string, bool, double> measure)
    {
        var cells = files.Select(r => r.CellFor(column)).Where(c => !string.IsNullOrEmpty(c.Text)).Select(c => (c.Text, SemiBold: c.Color is not null)).Distinct();
        var widest = ColumnFit.Widest(cells, c => c.Text.Length);
        return widest.Count == 0 ? 0 : widest.Max(c => measure(c.Text, c.SemiBold)) + (2 * ListColumns.CellPadding);
    }

    private void StartAnalysisOfNewFiles()
    {
        if (_stopWhileScanning)
        {
            _list.StopWaitingFiles();
            RefreshAnalysisStatus();
            return;
        }

        var files = _list.TakeNewFiles();
        if (files.Count > 0)
        {
            _services.Probes.Enqueue(files.Select(f => (f.Path, f.Size)));
        }

        RefreshAnalysisStatus();
    }

    private void CancelAnalysisOfRemoved(IReadOnlyList<string> paths)
    {
        foreach (var path in paths)
        {
            _services.Probes.Cancel(path);
        }

        RefreshAnalysisStatus();
    }

    /// <summary>Right click > Analyse again: the row under the pointer, or all the files of a folder.</summary>
    [RelayCommand]
    private void AnalyseRowAgain()
    {
        if (SelectedRow is { } row)
        {
            // With "Not analysed" off the row leaves the list while it waits: it comes back selected
            _selectWhenBack = row.Row;
            AnalyseAgain(_list.FilesOf(row.Row));
        }
        else
        {
            Notice.Show("Select a file or a folder to analyse first.", NoticeKind.Warning);
        }
    }

    /// <summary>The Analyse selected button and Edit > Analyse selected: the files with a check mark, whatever row is highlighted (spec/40).</summary>
    [RelayCommand]
    private void AnalyseCheckedAgain()
    {
        var files = _list.ScopeFiles.Where(f => f.IsChecked).ToList();
        if (files.Count == 0)
        {
            Notice.Show("Check the files to analyse first.", NoticeKind.Warning);
            return;
        }

        AnalyseAgain(files);
    }

    private ListRow? _selectWhenBack;

    /// <summary>The row of Analyse again is in the list again; meanwhile the user may have selected another one, which stays.</summary>
    private void SelectRowThatCameBack()
    {
        if (_selectWhenBack is { } row && _rowModels.TryGetValue(row, out var model))
        {
            _selectWhenBack = null;
            if (SelectedRow is null)
            {
                SelectedRow = model;
                SelectionPutBack?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void AnalyseAgain(IReadOnlyList<FileNode> files)
    {
        _log.Info(files.Count == 1 ? $"Analyse again: {files[0].Path}" : $"Analyse again: {files.Count} files");

        // A result already waiting must not count as the new analysis
        ApplyProbeResults();
        foreach (var file in files)
        {
            _services.Probes.Cancel(file.Path);
            _list.BeginAnalysisAgain(file);
            if (_fileRows.TryGetValue(file, out var row))
            {
                row.RefreshCells();
            }
        }

        RefreshAnalysisStatus();
        _analysedAgain = ReadAgainAndAnalyseAsync(files.Select(f => f.Path).ToList());
    }

    private Task _analysedAgain = Task.CompletedTask;

    /// <summary>For tests: the sizes of the last "Analyse again" have been read and the files sent to the analysis.</summary>
    internal Task WhenAnalysedAgainSent => _analysedAgain;

    /// <summary>No answer from a disk for this long: its files go to the analysis with the size known so far, and the analysis has its own timeout.</summary>
    internal TimeSpan AnalyseAgainStallLimit { get; set; } = TimeSpan.FromSeconds(10);

    /// <summary>Each disk on its own, so that a share that does not answer does not hold the files of the others.</summary>
    private async Task ReadAgainAndAnalyseAsync(List<string> paths)
    {
        _readsAgainRunning++;
        try
        {
            var disks = paths.GroupBy(p => Path.GetPathRoot(p) ?? "", StringComparer.OrdinalIgnoreCase);
            await Task.WhenAll(disks.Select(d => ReadDiskAgainAndAnalyseAsync(d.ToList(), _analysisStops))).ConfigureAwait(true);
        }
#pragma warning disable CA1031 // Whatever went wrong, the check below finds these files again: nothing may wait for ever
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Error("Analysing the files again failed", ex);
        }
        finally
        {
            _readsAgainRunning--;
        }
    }

    /// <summary>The size comes from the disk again, off the UI thread as a share may be slow. A file that is gone keeps its row with the reason.</summary>
    private async Task ReadDiskAgainAndAnalyseAsync(List<string> paths, int stopsWhenAsked)
    {
        var lister = _services.Lister;
        var answers = new System.Collections.Concurrent.ConcurrentDictionary<string, (Infrastructure.IO.DirEntry? Entry, Infrastructure.IO.IoFailure? Failure)>();
        var reading = Task.Run(() =>
        {
            foreach (var path in paths)
            {
                answers[path] = lister.GetEntry(path);
            }
        });

        var seen = -1;
        while (!reading.IsCompleted && answers.Count != seen)
        {
            seen = answers.Count;
            await Task.WhenAny(reading, Task.Delay(AnalyseAgainStallLimit)).ConfigureAwait(true);
        }

        if (reading.IsCompleted)
        {
            await reading.ConfigureAwait(true);
        }

        if (stopsWhenAsked != _analysisStops)
        {
            return; // Stopped by the user while the sizes were being read
        }

        var again = new List<(string, long)>();
        foreach (var path in paths)
        {
            if (_list.FindFile(path) is not { } file)
            {
                continue;
            }

            // The file was asked for again: whatever came in the meantime is not the new analysis
            if (file.ProbeState != MediaProbeState.Pending)
            {
                _list.BeginAnalysisAgain(file);
            }

            if (!answers.TryGetValue(path, out var answer))
            {
                again.Add((file.Path, file.Size));
            }
            else if (answer.Entry is { IsDirectory: false } entry)
            {
                _list.UpdateSize(file, entry.Size);
                MediaList.SetDates(file, entry.LastWriteUtc, entry.CreatedUtc);
                again.Add((file.Path, entry.Size));
            }
            else
            {
                _list.SetProbeResult(path, new MediaParseResult(null, answer.Failure?.Message ?? "The file is no longer there."));
            }

            if (_fileRows.TryGetValue(file, out var row))
            {
                row.RefreshCells();
            }
        }

        _services.Probes.Enqueue(again, fresh: true);
        RefreshRows();
    }

    /// <summary>After a rename: files whose analysis was stopped start again under the name they have now.</summary>
    private void RestartAnalysis(IEnumerable<(string OldPath, string NewPath)> items)
    {
        var again = new List<(string, long)>();
        foreach (var (oldPath, newPath) in items)
        {
            var file = _list.FindFile(newPath) ?? _list.FindFile(oldPath);
            if (file is { ProbeState: MediaProbeState.Pending })
            {
                again.Add((file.Path, file.Size));
            }
        }

        // Files not sent yet leave the list of new files: they are sent here or by the next import, never twice
        _services.Probes.Enqueue(again);
    }

    /// <summary>The analysis of network disks is on again: files passed over meanwhile get it now.</summary>
    private void AnalyseFilesPassedOver()
    {
        if (_list.NotAnalysedProbeCount == 0 || _settings.Current.NetworkShares.ForcedAnalysisTimeout == TimeSpan.Zero)
        {
            return;
        }

        _services.Probes.Enqueue(_list.ReopenNotAnalysed().Select(f => (f.Path, f.Size)));
        RefreshAnalysisStatus();
    }

    private void RefreshAnalysisStatus()
    {
        var pending = _list.PendingProbeCount;
        IsAnalysing = pending > 0;
        StoppedText = _list.StoppedProbeCount > 0
            ? SizeFormatter.Count(_list.StoppedProbeCount, "file: analysis stopped", "files: analysis stopped")
            : "";
        AnalysisText = pending > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Analysing {_list.FileCount - pending:N0} of {SizeFormatter.Count(_list.FileCount, "file", "files")}")
            : "";
        var problems = new List<string>();
        if (_list.FailedProbeCount > 0)
        {
            problems.Add(SizeFormatter.Count(_list.FailedProbeCount, "file could not be read", "files could not be read"));
        }

        if (_list.TimedOutProbeCount > 0)
        {
            problems.Add(SizeFormatter.Count(_list.TimedOutProbeCount, "file: timeout", "files: timeout"));
        }

        AnalysisProblemText = string.Join(", ", problems);
        NotAnalysedText = _list.NotAnalysedProbeCount > 0
            ? SizeFormatter.Count(_list.NotAnalysedProbeCount, "file not analysed", "files not analysed")
            : "";
    }

    private void OnProbeResultsAvailable(object? sender, EventArgs e)
    {
        if (Interlocked.Exchange(ref _resultsScheduled, 1) == 0)
        {
            Dispatcher.UIThread.Post(() => DispatcherTimer.RunOnce(ApplyProbeResults, ResultsInterval));
        }
    }

    private void ApplyHighlightRulesIfChanged()
    {
        var rules = _settings.Current.Highlight.Rules;
        var groups = _settings.Current.Highlight.Groups;
        var master = _settings.Current.Highlight.MasterRules;
        if (rules.Equals(_appliedHighlightRules) && groups.Equals(_appliedGroups) && master.Equals(_appliedMasterRules))
        {
            return;
        }

        var groupsChanged = !groups.Equals(_appliedGroups) || !master.Equals(_appliedMasterRules);
        _appliedHighlightRules = rules;
        _appliedGroups = groups;
        _appliedMasterRules = master;
        Highlights = HighlightMatcher.Create(rules);
        AcceptedFiles = AcceptedMatcher.Create(groups, master);
        OnPropertyChanged(nameof(CanExportRejected));
        foreach (var row in Rows)
        {
            row.RefreshCells();
        }

        if (groupsChanged)
        {
            _list.Groups = AcceptedFiles;
            if (ListView == ListViewMode.ByGroup)
            {
                RefreshRows();
            }
        }
    }

    private Core.Collections.EquatableArray<HighlightRule> _appliedHighlightRules;
    private Core.Collections.EquatableArray<AcceptedGroup> _appliedGroups;
    private Core.Collections.EquatableArray<AcceptedRule> _appliedMasterRules;

    /// <summary>A check item of View > Columns.</summary>
    public sealed partial class ColumnChoice : ObservableObject
    {
        private readonly FilesPageViewModel _page;

        internal ColumnChoice(FilesPageViewModel page, ListColumn column)
        {
            _page = page;
            Column = column;
            IsVisible = page.Columns.IsVisible(column);
        }

        public ListColumn Column { get; }

        public string Title => ListColumns.Title(Column);

        [ObservableProperty]
        public partial bool IsVisible { get; set; }

        internal void Sync() => IsVisible = _page.Columns.IsVisible(Column);

        partial void OnIsVisibleChanged(bool value)
        {
            if (_page.Columns.IsVisible(Column) != value)
            {
                _page.Columns.SetVisible(Column, value);
                _page.CommitColumnWidths();
                _page.ClearSortOnHiddenColumn();
            }
        }
    }
}
