using System.Collections.ObjectModel;
using Avalonia.Media;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Import;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Files page (spec/20, spec/30): the file list (tree flattened into a virtualised list), import, check boxes, sizes and totals,
/// filename alerts, and the bottom conversion panel (M5). All list changes happen on the UI thread; scans run in the background.
/// </summary>
#pragma warning disable CA1001 // _rulesCheck is disposed when replaced; this view model lives as long as the app
public sealed partial class FilesPageViewModel : PageViewModel
#pragma warning restore CA1001
{
    /// <summary>Above this many edits the visible collection is rebuilt instead of edited row by row.</summary>
    private const int MaxIncrementalEdits = 2000;

    /// <summary>From this many files, a change of the filename rules is checked off the UI thread.</summary>
    private const int BackgroundRulesThreshold = 5000;

    private readonly SettingsService _settings;
    private readonly FilesPageServices _services;
    private readonly IAppLog _log;
    private readonly MediaScanner _scanner;
    private readonly MediaList _list;
    private readonly List<ListRow> _shown = [];
    private readonly Dictionary<ListRow, FileRowViewModel> _rowModels = [];

    public FilesPageViewModel(SettingsService settings, FilesPageServices services, IAppLog log)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _services = services ?? throw new ArgumentNullException(nameof(services));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _scanner = new MediaScanner(services.Lister);
        RenameReplacements.CollectionChanged += (_, _) => RefreshReplacementPositions();
        _list = new MediaList(settings.Current.FilenameAlerts);
        Rows = [];
        Columns = new ColumnsLayout(settings.Current.Ui.Columns, settings.Current.Ui.LockedColumn, settings.Current.Ui.LockedRightColumn);
        OnColumnsChanged();
        Columns.Changed += (_, _) => OnColumnsChanged();
        ColumnChoices = [.. ListColumns.All.Where(c => c != ListColumn.Name).Select(c => new ColumnChoice(this, c))];
        _services.Probes.ResultsAvailable += OnProbeResultsAvailable;
        AlertBrush = BrushFor(settings.Current.FilenameAlerts);
        _services.ExternalTools.Changed += OnExternalToolsChanged;
        LoadFromSettings();
        InitRenderQueue();
        InitWatch();
        _settings.Reset += (_, _) =>
        {
            LoadFromSettings();
            SyncWatchFoldersWithSettings();
        };
        _settings.Changed += (_, _) =>
        {
            ApplyRulesIfChanged();
            ApplyHighlightRulesIfChanged();
            AnalyseFilesPassedOver();
            OnPropertyChanged(nameof(VersioningTip));
            var shownFields = FilterSettings.Shown(_settings.Current.Filters);
            foreach (var condition in FilterConditions)
            {
                condition.UpdateShownFields(shownFields);
            }

            if (!SavedFilters.SequenceEqual(_settings.Current.Filters.Saved))
            {
                LoadSavedFilters();
            }
        };
    }

    public override string Title => "Files and Conversion";

    /// <summary>The visible rows (folder nodes and files) in display order.</summary>
    [ObservableProperty]
    public partial ObservableCollection<FileRowViewModel> Rows { get; private set; }

    [ObservableProperty]
    public partial FileRowViewModel? SelectedRow { get; set; }

    /// <summary>Colour of flagged characters and the warning icon (Settings > Filename alerts, M3).</summary>
    [ObservableProperty]
    public partial IBrush AlertBrush { get; private set; }

    /// <summary>Toolbar toggle "Show only files with name alerts".</summary>
    [ObservableProperty]
    public partial bool ShowOnlyAlerts { get; set; }

    /// <summary>The choices of the list view in the toolbar (spec/30).</summary>
    public static IReadOnlyList<Choice<ListViewMode>> ListViewChoices { get; } =
    [
        new(ListViewMode.Tree, "Full Path"),
        new(ListViewMode.FileFolders, "File folders"),
        new(ListViewMode.FilesOnly, "Files only"),
        new(ListViewMode.Selected, "Selected"),
        new(ListViewMode.ByGroup, "By group"),
        new(ListViewMode.WatchUpdates, "WF updates"),
    ];

    /// <summary>Toolbar: whole tree, only the folder of each file, files without any folder, or files by group (saved; spec/30).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(SelectedListView))]
    public partial ListViewMode ListView { get; set; }

    /// <summary>The list view as the item of the drop-down; a drop-down being rebuilt can send null, which changes nothing.</summary>
    public Choice<ListViewMode>? SelectedListView
    {
        get => ListViewChoices.First(c => c.Value == ListView);
        set
        {
            if (value is not null)
            {
                ListView = value.Value;
            }
        }
    }

    partial void OnListViewChanged(ListViewMode value)
    {
        if (_settings.Current.Ui.ListView != value)
        {
            _settings.Update(s => s with { Ui = s.Ui with { ListView = value } });
        }

        _checkAnchor = null;
        RefreshRows();
    }

    /// <summary>The order chosen on the column titles (saved; spec/30). Null = natural order of the names.</summary>
    [ObservableProperty]
    public partial ListSort? Sort { get; set; }

    partial void OnSortChanged(ListSort? value)
    {
        if (_settings.Current.Ui.Sort != value)
        {
            _settings.Update(s => s with { Ui = s.Ui with { Sort = value } });
        }

        _checkAnchor = null;
        RefreshRows();
    }

    /// <summary>A click on a column title: ascending, descending, back to the original order.</summary>
    public void SortByColumn(ListColumn column) => Sort = ListSort.Next(Sort, column);

    [ObservableProperty]
    public partial bool IsEmpty { get; private set; } = true;

    /// <summary>Status bar: "1,234 files - 12.4 GB" (+ checked files and size).</summary>
    [ObservableProperty]
    public partial string StatusSummary { get; private set; } = SizeFormatter.Summary(0, 0, 0, 0);

    /// <summary>Status bar: "3 files with name alerts" (empty when none).</summary>
    [ObservableProperty]
    public partial string AlertCounterText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasAlertFiles { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFilterAlerts))]
    [NotifyPropertyChangedFor(nameof(CanExportRejected))]
    public partial bool HasFiles { get; private set; }

    /// <summary>"Name alerts" button of the Toolbar (requests 7): the master switch of the filename alerts (saved in the settings).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanFilterAlerts))]
    public partial bool AlertsEnabled { get; set; } = true;

    public bool CanFilterAlerts => HasFiles && AlertsEnabled;

    partial void OnAlertsEnabledChanged(bool value)
    {
        if (!value)
        {
            ShowOnlyAlerts = false;
        }

        if (_settings.Current.FilenameAlerts.Enabled != value)
        {
            _settings.Update(s => s with { FilenameAlerts = s.FilenameAlerts with { Enabled = value } });
        }
    }

    [ObservableProperty]
    public partial bool HasCheckedFiles { get; private set; }

    /// <summary>Header "Select all / Deselect all" check box: true, false or mixed (null).</summary>
    public bool? AllChecked
    {
        get => _list.AllCheckState switch
        {
            CheckState.Checked => true,
            CheckState.Unchecked => false,
            _ => null,
        };
        set
        {
            // A click on the mixed state selects everything, like the folder check boxes.
            _list.SetAllChecked(value ?? true);
            RefreshStates();
        }
    }

    [ObservableProperty]
    public partial bool IsClearConfirmVisible { get; private set; }

    public string ClearConfirmText
    {
        get
        {
            var watched = WatchedListedCount();
            return watched == 0
                ? $"Remove all {SizeFormatter.Count(_list.FileCount, "file", "files")} from the list? Nothing is deleted from disk."
                : $"Remove the {SizeFormatter.Count(_list.FileCount - watched, "file", "files")} that are not in a watched folder from the list? " +
                  $"The {SizeFormatter.Count(watched, "file", "files")} of watched folders stay. Nothing is deleted from disk.";
        }
    }

    /// <summary>Listed files that Clear list keeps (spec/30 "Watch folders"): those in a watched folder, with the files converted from them.</summary>
    private int WatchedListedCount() => WatchFolders.Count == 0 || Watch is not { } watch
        ? 0
        : _list.Files.Count(f => watch.Coverage.Covers(OriginalOf(f).Path));

    /// <summary>The file a converted file was made from, back to the first one; the file itself otherwise.</summary>
    private static FileNode OriginalOf(FileNode file)
    {
        while (file.Source is { } source)
        {
            file = source;
        }

        return file;
    }

    [ObservableProperty]
    public partial bool IsConversionPanelExpanded { get; set; }

    [ObservableProperty]
    public partial double ConversionPanelHeight { get; set; }

    /// <summary>Summary in the always-visible header bar of the conversion panel.</summary>
    public string ConversionSummary => RenderQueue is { HasJobs: true } queue ? queue.Summary : "No jobs queued";

    /// <summary>For tests and diagnostics: the list model.</summary>
    internal MediaList List => _list;

    [RelayCommand]
    private void ToggleConversionPanel() => IsConversionPanelExpanded = !IsConversionPanelExpanded;

    [RelayCommand]
    private void RequestClear()
    {
        if (_list.FileCount == 0 && !IsScanning)
        {
            return;
        }

        if (!IsScanning && WatchedListedCount() == _list.FileCount)
        {
            Notice.Show("Every file is in a watched folder: remove the folder in the Watch folders panel to take its files off the list.", NoticeKind.Info);
            return;
        }

        OnPropertyChanged(nameof(ClearConfirmText));
        IsClearConfirmVisible = true;
    }

    [RelayCommand]
    private void ConfirmClear()
    {
        IsClearConfirmVisible = false;
        CancelImport();
        _listGeneration++;
        if (WatchFolders.Count > 0 && Watch is { } watch)
        {
            // The files of watched folders stay (spec/30 "Watch folders"); only the others and their analysis go
            var others = _list.Files.Where(f => f.Source is null && !watch.Coverage.Covers(f.Path)).ToList();
            CancelAnalysisOfRemoved([.. others.SelectMany(f => f.SelfAndConverted()).Where(f => f.ProbeState == MediaProbeState.Pending).Select(f => f.Path)]);
            _list.Remove(others);
        }
        else
        {
            _services.Probes.CancelAll();
            _list.Clear();
        }

        _checkAnchor = null;
        ClearImportReport();
        RefreshRows();
    }

    [RelayCommand]
    private void CancelClear() => IsClearConfirmVisible = false;

    [ObservableProperty]
    public partial bool IsRemoveConfirmVisible { get; private set; }

    /// <summary>A dialog of the page is open: list shortcuts are off meanwhile.</summary>
    public bool IsAnyDialogOpen => IsRemoveConfirmVisible || IsClearConfirmVisible || IsImportPathVisible || IsSkippedVisible || IsRenameVisible || IsExportRejectedVisible || IsOpenManyConfirmVisible || IsRemoveWatchVisible || IsWatchDetailsVisible || IsWatchLogVisible || IsTransferVisible;

    public string RemoveConfirmText => (_list.HasScope && _list.ScopeCheckedCount < _list.CheckedCount
        ? $"Remove the {SizeFormatter.Count(_list.ScopeCheckedCount, "checked file", "checked files")} shown from the list? Checked files hidden by the filter stay."
        : $"Remove the {SizeFormatter.Count(_list.ScopeCheckedCount, "checked file", "checked files")} from the list?")
        + ConvertedAlsoRemoved() + " Nothing is deleted from disk.";

    /// <summary>Converted files under a removed source go with it (spec/30): the question says so.</summary>
    private string ConvertedAlsoRemoved()
    {
        var extra = _list.CheckedToRemove().Count(f => !f.IsChecked);
        return extra == 0 ? "" : $" The {SizeFormatter.Count(extra, "converted file", "converted files")} under them go too.";
    }

    /// <summary>Delete key / Edit > Remove checked from list: asks first (spec/30).</summary>
    [RelayCommand]
    private void RequestRemoveChecked()
    {
        if (_list.ScopeCheckedCount == 0)
        {
            return;
        }

        OnPropertyChanged(nameof(RemoveConfirmText));
        IsRemoveConfirmVisible = true;
    }

    [RelayCommand]
    private void ConfirmRemoveChecked()
    {
        IsRemoveConfirmVisible = false;
        var pending = _list.CheckedToRemove().Where(f => f.ProbeState == MediaProbeState.Pending).Select(f => f.Path).ToList();
        _list.RemoveChecked();
        CancelAnalysisOfRemoved(pending);
        _checkAnchor = null;
        RefreshRows();
    }

    [RelayCommand]
    private void CancelRemoveChecked() => IsRemoveConfirmVisible = false;

    /// <summary>Ctrl+A.</summary>
    [RelayCommand]
    private void CheckAll() => SetAllChecked(true);

    /// <summary>Ctrl+Shift+A.</summary>
    [RelayCommand]
    private void UncheckAll() => SetAllChecked(false);

    private void SetAllChecked(bool isChecked)
    {
        _list.SetAllChecked(isChecked);
        RefreshStates();
    }

    [RelayCommand]
    private void InvertChecked()
    {
        _list.InvertChecked();
        RefreshStates();
    }

    /// <summary>
    /// Toolbar row "Versioning" (decisions R2-8, R5-2): checks the older versions of the files shown and unchecks the latest, or the other
    /// way round, as Settings > Versioning says.
    /// </summary>
    [RelayCommand]
    private void CheckVersions()
    {
        var options = _settings.Current.Versioning;
        var pick = _list.CheckVersions(options);
        RefreshStates();
        Notice.Show(VersionSearch.Describe(pick, options), pick.Sets == 0 ? NoticeKind.Info : NoticeKind.Success);
    }

    /// <summary>The tooltip of the Versioning button, from Settings > Versioning.</summary>
    public string VersioningTip
    {
        get
        {
            var options = _settings.Current.Versioning;
            if (!options.IsOn)
            {
                return "Versioning is off: set a suffix begin in Settings > Versioning.";
            }

            var example = VersionSearch.Example(options);
            var what = options.Check == VersioningCheck.Latest
                ? "check the latest version of each file and uncheck the older ones"
                : "check the older versions of each file and uncheck the latest";
            return $"Among the files shown, {what}. Versions: names like {example} in the same folder, any extension (Settings > Versioning).";
        }
    }

    [RelayCommand]
    private void ExpandAll()
    {
        _list.SetAllExpanded(true);
        RefreshRows();
    }

    [RelayCommand]
    private void CollapseAll()
    {
        _list.SetAllExpanded(false);
        RefreshRows();
    }

    /// <summary>Every folder is open: the icon next to the check-all box then closes them all (decision R1-3).</summary>
    public bool AllFoldersExpanded => _list.AllExpanded;

    public string ExpandAllTip => AllFoldersExpanded ? "Close all folders" : "Open all folders";

    /// <summary>The icon at the right of the check-all box: opens every folder if one is closed, otherwise closes them all.</summary>
    [RelayCommand]
    private void ToggleAllExpanded()
    {
        if (AllFoldersExpanded)
        {
            CollapseAll();
        }
        else
        {
            ExpandAll();
        }
    }

    /// <summary>Keyboard and arrow-button expand/collapse of a folder or section row.</summary>
    [RelayCommand]
    private void ToggleExpanded(FileRowViewModel? row)
    {
        switch (row?.Node)
        {
            case FolderNode folder:
                MediaList.SetExpanded(folder, !folder.IsExpanded);
                RefreshRows();
                break;
            case GroupNode group:
                MediaList.SetExpanded(group, !group.IsExpanded);
                RefreshRows();
                break;
            case FileNode { Converted.Count: > 0 } file:
                MediaList.SetConvertedExpanded(file, !file.IsConvertedExpanded);
                RefreshRows();
                break;
        }
    }

    /// <summary>Left/Right keys: collapse or expand the selected folder or section (no-op when already in that state).</summary>
    public void SetSelectedExpanded(bool expanded)
    {
        if (SelectedRow is { IsExpandable: true } row && row.IsExpanded != expanded)
        {
            ToggleExpanded(row);
        }
    }

    /// <summary>Space key: toggle the check box of the selected row; Shift+Space applies it to the rows from the anchor (spec/30).</summary>
    public void ToggleSelectedChecked(bool extendRange = false)
    {
        if (SelectedRow is { } row)
        {
            SetRowChecked(row, row.IsChecked != true, extendRange);
        }
    }

    /// <summary>
    /// Set by the view from the Shift key of the click in progress: a check box clicked with Shift applies its new state to every row
    /// between the anchor (the last row checked or unchecked without Shift) and itself, like Shift-selection in Explorer.
    /// </summary>
    public bool ExtendCheckRange { get; set; }

    private FileRowViewModel? _checkAnchor;

    partial void OnShowOnlyAlertsChanged(bool value) => RefreshRows();

    /// <summary>"Show all files" in the "No name alerts" message.</summary>
    [RelayCommand]
    private void ShowAllFiles() => ShowOnlyAlerts = false;

    public string ConversionToggleTip => IsConversionPanelExpanded ? "Hide the Render Queue panel" : "Show the Render Queue panel";

    partial void OnIsConversionPanelExpandedChanged(bool value)
    {
        OnPropertyChanged(nameof(ConversionToggleTip));
        _settings.Update(s => s with { Ui = s.Ui with { ConversionPanelExpanded = value } });
    }

    partial void OnConversionPanelHeightChanged(double value) =>
        _settings.Update(s => s with { Ui = s.Ui with { ConversionPanelHeight = value } });

    private void OnRowCheckClicked(FileRowViewModel row, bool isChecked) => SetRowChecked(row, isChecked, ExtendCheckRange);

    private void SetRowChecked(FileRowViewModel row, bool isChecked, bool extendRange = false)
    {
        // In "Selected" the anchor's own check moved it to the top: the range follows the order the rows had at that click (decision R5-2)
        List<ListRow> order = ListView == ListViewMode.Selected && _anchorOrder is { } snapshot ? snapshot : _shown;
        var to = IndexIn(order, row.Row);
        var from = extendRange && _checkAnchor is { } anchor ? IndexIn(order, anchor.Row) : -1;
        if (from >= 0 && to >= 0)
        {
            // Files in the range, and collapsed folders (their hidden files belong to the range). An expanded folder is skipped:
            // its visible rows decide, so a range that ends inside it does not reach the files below the range.
            for (var i = Math.Min(from, to); i <= Math.Max(from, to); i++)
            {
                if (_rowModels.TryGetValue(order[i], out var r) && (r.IsFile || !r.IsExpanded))
                {
                    _list.SetChecked(r.Node, isChecked);
                }
            }
        }
        else
        {
            _list.SetChecked(row.Node, isChecked);
            _checkAnchor = row;
            _anchorOrder = ListView == ListViewMode.Selected ? [.. _shown] : null;
        }

        RefreshStates();
    }

    /// <summary>The rows as they were at the click that set the range anchor, in the "Selected" view only.</summary>
    private List<ListRow>? _anchorOrder;

    private static int IndexIn(List<ListRow> rows, ListRow row)
    {
        for (var i = 0; i < rows.Count; i++)
        {
            if (rows[i].Equals(row))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>Brings the visible rows in line with the list (in-place edits, so scrolling and focus survive) and updates the totals.</summary>
    private void RefreshRows()
    {
        _refreshAfterEdit = false;
        _rowsCheckVersion = _list.CheckVersion;
        _list.OnlyAlerts = ShowOnlyAlerts;
        _list.View = ListView;
        _list.Sort = Sort;
        var selected = SelectedRow?.Row;
        RowsChanging?.Invoke(this, EventArgs.Empty);
        RefreshWatchStates(); // the watched folders are drawn first by their ID, so their IDs must be set before the rows are built
        var next = _list.Flatten();
        var edits = ListDiff.Compute(_shown, next);
        var moved = false;
        if (edits.Count > MaxIncrementalEdits)
        {
            _shown.Clear();
            _shown.AddRange(next);
            var keep = next.ToHashSet();
            foreach (var stale in _rowModels.Keys.Where(k => !keep.Contains(k)).ToList())
            {
                ForgetRow(stale);
            }

            Rows = new ObservableCollection<FileRowViewModel>(next.Select(ModelFor));
        }
        else
        {
            var removed = new List<ListRow>();
            foreach (var edit in edits)
            {
                if (edit.IsInsert)
                {
                    _shown.Insert(edit.Index, edit.Row);
                    Rows.Insert(edit.Index, ModelFor(edit.Row));
                }
                else
                {
                    _shown.RemoveAt(edit.Index);
                    Rows.RemoveAt(edit.Index);
                    removed.Add(edit.Row);
                }
            }

            // A row that only moved (a sort, a check in Selected) keeps its model: forgotten only when it is gone
            if (removed.Count > 0)
            {
                var keep = next.ToHashSet();
                moved = removed.Exists(keep.Contains);
                foreach (var gone in removed.Where(r => !keep.Contains(r)))
                {
                    ForgetRow(gone);
                }
            }
        }

        // A row that moved was taken out and put back: it stays selected
        if (selected is { } row && SelectedRow?.Row != row && _rowModels.TryGetValue(row, out var model))
        {
            SelectedRow = model;
            SelectionPutBack?.Invoke(this, EventArgs.Empty);
        }
        else if (moved && selected is not null)
        {
            // Rows moved around the selected one (it stayed): the list keeps its place instead of following the selection
            SelectionPutBack?.Invoke(this, EventArgs.Empty);
        }

        SelectRowThatCameBack();
        RefreshStates();
    }

    /// <summary>A file's row at another depth may already have replaced this one (a change of view): that one stays the row of the file.</summary>
    private void ForgetRow(ListRow row)
    {
        _rowModels.Remove(row);
        if (row.Node is FileNode file && _fileRows.TryGetValue(file, out var model) && model.Row == row)
        {
            _fileRows.Remove(file);
        }
    }

    /// <summary>The rows are about to change: the view notes where the list is scrolled.</summary>
    public event EventHandler? RowsChanging;

    /// <summary>The selected row moved and stays selected: the list goes back to where it was instead of following it.</summary>
    public event EventHandler? SelectionPutBack;

    /// <summary>The check boxes as they were when the rows were built: the "Selected" view is built again when they changed (decision R5-2).</summary>
    private long _rowsCheckVersion;

    /// <summary>Refreshes values that change without adding or removing rows (checks, sizes, alerts) and the status texts.</summary>
    private void RefreshStates()
    {
        if (ListView == ListViewMode.Selected && _rowsCheckVersion != _list.CheckVersion)
        {
            // A check moves its row at once: checked files on top (RefreshRows ends here again, with the version in line)
            RefreshRows();
            return;
        }

        RefreshWatchStates();
        foreach (var row in Rows)
        {
            row.Refresh();
        }

        IsEmpty = _list.FileCount == 0;
        HasFiles = _list.FileCount > 0;
        HasCheckedFiles = _list.CheckedCount > 0;
        StatusSummary = SizeFormatter.Summary(_list.FileCount, _list.TotalBytes, _list.CheckedCount, _list.CheckedBytes);
        HasAlertFiles = _list.AlertFileCount > 0;
        AlertCounterText = HasAlertFiles ? SizeFormatter.Count(_list.AlertFileCount, "file with name alerts", "files with name alerts") : "";
        RefreshFilterStatus();
        RefreshAnalysisStatus();
        RefreshCheckedPlayer();
        OnPropertyChanged(nameof(AllChecked));
        OnPropertyChanged(nameof(AllFoldersExpanded));
        OnPropertyChanged(nameof(ExpandAllTip));
    }

    private FileRowViewModel ModelFor(ListRow row)
    {
        if (!_rowModels.TryGetValue(row, out var model))
        {
            model = new FileRowViewModel(row, OnRowCheckClicked, r => ToggleExpanded(r), () => Highlights, () => AcceptedFiles, () => _services.ExternalTools.Current)
            {
                IsInRenderQueue = row.Node is FileNode inQueue && _sourcesInQueue.Contains(inQueue.Path),
            };
            _rowModels[row] = model;
            if (row.Node is FileNode file)
            {
                _fileRows[file] = model;
            }
        }

        return model;
    }

    private void ApplyRulesIfChanged()
    {
        var rules = _settings.Current.FilenameAlerts;
        AlertsEnabled = rules.Enabled;
        if (rules == _list.Rules)
        {
            return;
        }

        AlertBrush = BrushFor(rules);
        if (_list.OnlyColorDiffers(rules))
        {
            // Dragging the colour sliders: every step would check every name for nothing
            _list.UpdateAlertColor(rules.AlertColor);
            return;
        }

        var version = ++_rulesVersion;
        _rulesCheck?.Cancel();
        _rulesCheck?.Dispose();
        _rulesCheck = null;
        if (_list.FileCount < BackgroundRulesThreshold)
        {
            _list.UpdateRules(rules);
            RefreshRows();
            LogPatternGaveUp();
            return;
        }

        // Spec/45: a long list is checked off the UI thread; while typing in Settings only the last rules count
        var (nodes, checker) = _list.BeginRulesUpdate(rules);
        _rulesCheck = new CancellationTokenSource();
        _ = CheckNamesInBackgroundAsync(nodes, checker, rules, version, _rulesCheck.Token);
    }

    private void LogPatternGaveUp()
    {
        if (_list.PatternGaveUp)
        {
            _log.Warn("The custom pattern of the filename alerts takes too long on some names and is not applied: simplify it in Settings.");
        }
    }

    private async Task CheckNamesInBackgroundAsync(
        IReadOnlyList<ListNode> nodes, FilenameChecker checker, FilenameAlertRules rules, int version, CancellationToken cancellationToken)
    {
        try
        {
            var results = await Task.Run(() => MediaList.CheckNames(nodes, checker, rules, cancellationToken), cancellationToken).ConfigureAwait(true);
            if (version == _rulesVersion)
            {
                _list.ApplyChecked(results);
                RefreshRows();
                LogPatternGaveUp();
            }
        }
        catch (OperationCanceledException)
        {
            // Newer rules took over
        }
        catch (Exception ex) when (ex is InvalidOperationException or ArgumentException or OutOfMemoryException)
        {
            _log.Error("Checking the file names failed", ex);
        }

        RulesCheckCompleted?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>For tests: a background check of the names ended.</summary>
    internal event EventHandler? RulesCheckCompleted;

    private int _rulesVersion;

    private CancellationTokenSource? _rulesCheck;

    private void LoadFromSettings()
    {
        var ui = _settings.Current.Ui;
        ConversionPanelHeight = Math.Clamp(ui.ConversionPanelHeight, UiSettings.MinConversionPanelHeight, UiSettings.MaxConversionPanelHeight);
        IsConversionPanelExpanded = ui.ConversionPanelExpanded;
        ShowFunctionsToolbar = !ui.HideFunctionsToolbar;
        ShowWatchPanel = ui.ShowWatchPanel;
        ActionsCollapsed = ui.CollapseActions;
        ListView = ui.ListView;
        Columns.Load(ui.Columns, ui.LockedColumn, ui.LockedRightColumn);
        Sort = ui.Sort is { } sort && Columns.IsVisible(sort.Column) ? sort : null;
        foreach (var choice in ColumnChoices)
        {
            choice.Sync();
        }

        LoadSavedFilters();
        ApplyRulesIfChanged();
        ApplyHighlightRulesIfChanged();
    }

    private static SolidColorBrush BrushFor(FilenameAlertRules rules) =>
        new(Color.TryParse(rules.AlertColor, out var color) ? color : Color.Parse(FilenameAlertRules.DefaultAlertColor));
}
