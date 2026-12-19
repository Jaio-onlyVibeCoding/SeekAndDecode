using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Files page filter (spec/30): quick name search and the advanced filter panel. Hidden files are left alone by the list commands
/// (folder check boxes, check all, invert, remove checked).
/// </summary>
public sealed partial class FilesPageViewModel
{
    /// <summary>Quick search in the toolbar: part of the name, or a pattern with * and ?.</summary>
    [ObservableProperty]
    public partial string QuickSearchText { get; set; } = "";

    [ObservableProperty]
    public partial bool IsFilterPanelVisible { get; set; }

    public ObservableCollection<FilterConditionViewModel> FilterConditions { get; } = [];

    public static IReadOnlyList<Choice<FilterMatch>> MatchChoices { get; } =
        [new(FilterMatch.All, "Match all conditions"), new(FilterMatch.Any, "Match any condition")];

    [ObservableProperty]
    public partial Choice<FilterMatch> SelectedMatch { get; set; } = MatchChoices[0];

    /// <summary>Show the files that do NOT pass the conditions.</summary>
    [ObservableProperty]
    public partial bool FilterInvert { get; set; }

    /// <summary>A filter hides files right now (quick search or a usable condition).</summary>
    [ObservableProperty]
    public partial bool IsFilterActive { get; private set; }

    /// <summary>"Showing 12 of 340 files" while a filter is active.</summary>
    [ObservableProperty]
    public partial string FilterStatusText { get; private set; } = "";

    /// <summary>Conditions that were skipped (bad regular expression, size that cannot be read).</summary>
    [ObservableProperty]
    public partial string FilterErrorText { get; private set; } = "";

    /// <summary>The filter hides every file: the list shows a hint instead.</summary>
    [ObservableProperty]
    public partial bool HasNoMatches { get; private set; }

    /// <summary>"Show only files with name alerts" is on and no file in the list has one: good news, not an empty filter result.</summary>
    [ObservableProperty]
    public partial bool HasNoNameAlerts { get; private set; }

    public string NoNameAlertsText => $"{SizeFormatter.Count(_list.FileCount, "file name", "file names")} checked: nothing to fix.";

    /// <summary>The row under the toolbar: the conditions while Filter is open, and "Showing N of M files" while a filter hides files.</summary>
    public bool ShowFilterBar => IsFilterPanelVisible || IsFilterActive;

    public string FilterButtonText => FilterConditions.Count(c => c.ToCondition() is { } x && (x.HasNoValue || x.Value.Length > 0)) is var n && n > 0
        ? $"Filter ({n})"
        : "Filter";

    [ObservableProperty]
    public partial IReadOnlyList<SavedFilter> SavedFilters { get; private set; } = [];

    public bool HasSavedFilters => SavedFilters.Count > 0;

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteSavedFilterCommand))]
    public partial SavedFilter? SelectedSavedFilter { get; set; }

    /// <summary>Name typed for "Save filter".</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(SaveFilterCommand))]
    public partial string FilterSaveName { get; set; } = "";

    public TimedNotice FilterNoticeLine { get; } = new();

    public string FilterNotice => FilterNoticeLine.Text;

    /// <summary>The advanced filter as set in the panel (without the quick search).</summary>
    public ListFilter CurrentFilter => new()
    {
        Conditions = new(FilterConditions.Select(c => c.ToCondition())),
        Match = SelectedMatch.Value,
        Invert = FilterInvert,
    };

    partial void OnQuickSearchTextChanged(string value) => ApplyFilter();

    partial void OnSelectedMatchChanged(Choice<FilterMatch> value) => ApplyFilter();

    partial void OnFilterInvertChanged(bool value) => ApplyFilter();

    partial void OnIsFilterPanelVisibleChanged(bool value) => OnPropertyChanged(nameof(ShowFilterBar));

    partial void OnIsFilterActiveChanged(bool value) => OnPropertyChanged(nameof(ShowFilterBar));

    partial void OnSavedFiltersChanged(IReadOnlyList<SavedFilter> value) => OnPropertyChanged(nameof(HasSavedFilters));

    partial void OnSelectedSavedFilterChanged(SavedFilter? value)
    {
        if (value is not null && !_syncingSavedSelection)
        {
            LoadFilter(value.Filter);
            FilterSaveName = value.Name;
            FilterNoticeLine.Close();
        }
    }

    /// <summary>The search box is always in the Files window, at the left of Clear list (decision R1-1): Ctrl+F only puts the focus in it.</summary>
    public event EventHandler? SearchFocusRequested;

    /// <summary>The quick search also looks at folder names: a matching folder is shown with everything inside it (decision R1-2).</summary>
    [ObservableProperty]
    public partial bool SearchFolders { get; set; }

    partial void OnSearchFoldersChanged(bool value) => ApplyFilter();

    /// <summary>Puts the focus in the search box (Ctrl+F).</summary>
    public void OpenSearch() => SearchFocusRequested?.Invoke(this, EventArgs.Empty);

    [RelayCommand]
    private void ToggleFilterPanel()
    {
        IsFilterPanelVisible = !IsFilterPanelVisible;
        if (IsFilterPanelVisible && FilterConditions.Count == 0)
        {
            AddCondition();
        }
    }

    [RelayCommand]
    private void AddCondition()
    {
        if (FilterConditions.Count >= FilterSettings.MaxConditions)
        {
            return;
        }

        FilterConditions.Add(new FilterConditionViewModel(ApplyFilter, null, FilterSettings.Shown(_settings.Current.Filters)));
        ApplyFilter();
    }

    [RelayCommand]
    private void RemoveCondition(FilterConditionViewModel? condition)
    {
        if (condition is not null && FilterConditions.Remove(condition))
        {
            ApplyFilter();
        }
    }

    /// <summary>Clears the quick search and every condition: all files are shown again.</summary>
    [RelayCommand]
    private void ClearFilter()
    {
        _applyingFilter = true;
        QuickSearchText = "";
        FilterConditions.Clear();
        FilterInvert = false;
        SelectedMatch = MatchChoices[0];
        SelectedSavedFilter = null;
        _applyingFilter = false;
        FilterNoticeLine.Close();
        ApplyFilter();
    }

    private bool CanSaveFilter() => FilterSaveName.Trim().Length > 0;

    /// <summary>Saves the panel's conditions under the typed name (same name = replaced), newest first.</summary>
    [RelayCommand(CanExecute = nameof(CanSaveFilter))]
    private void SaveFilter()
    {
        var name = FilterSaveName.Trim();
        var saved = new SavedFilter(name, CurrentFilter);
        _settings.Update(s => s with
        {
            Filters = s.Filters with
            {
                Saved = FilterSettings.NormalizeSaved(
                    new[] { saved }.Concat(s.Filters.Saved.Where(f => !string.Equals(f.Name, name, StringComparison.OrdinalIgnoreCase)))),
            },
        });
        LoadSavedFilters();
        FilterNoticeLine.Show($"Filter \"{name}\" saved.", NoticeKind.Success);
    }

    private bool CanDeleteSavedFilter() => SelectedSavedFilter is not null;

    [RelayCommand(CanExecute = nameof(CanDeleteSavedFilter))]
    private void DeleteSavedFilter()
    {
        if (SelectedSavedFilter is not { } selected)
        {
            return;
        }

        _settings.Update(s => s with
        {
            Filters = s.Filters with
            {
                Saved = new(s.Filters.Saved.Where(f => !string.Equals(f.Name, selected.Name, StringComparison.OrdinalIgnoreCase))),
            },
        });
        LoadSavedFilters();
        FilterNoticeLine.Show($"Filter \"{selected.Name}\" deleted.", NoticeKind.Success);
    }

    private CompiledFilter? _compiledFilter;
    private bool _filterUsesMedia;

    private bool _filterFollowsAnalysis;
    private bool _applyingFilter;
    private bool _syncingSavedSelection;

    private void LoadFilter(ListFilter filter)
    {
        _applyingFilter = true;
        FilterConditions.Clear();
        foreach (var condition in FilterSettings.NormalizeFilter(filter).Conditions)
        {
            FilterConditions.Add(new FilterConditionViewModel(ApplyFilter, condition, FilterSettings.Shown(_settings.Current.Filters)));
        }

        SelectedMatch = MatchChoices.First(c => c.Value == filter.Match);
        FilterInvert = filter.Invert;
        _applyingFilter = false;
        ApplyFilter();
    }

    private void LoadSavedFilters()
    {
        var keep = SelectedSavedFilter?.Name;
        SavedFilters = [.. _settings.Current.Filters.Saved];
        var match = SavedFilters.FirstOrDefault(f => string.Equals(f.Name, keep, StringComparison.OrdinalIgnoreCase));
        if (!ReferenceEquals(match, SelectedSavedFilter))
        {
            // Without reloading the panel: the selection only follows the saved list
            _syncingSavedSelection = true;
            SelectedSavedFilter = match;
            _syncingSavedSelection = false;
        }
    }

    /// <summary>Compiles the quick search and the conditions and shows only the matching files.</summary>
    private void ApplyFilter()
    {
        if (_applyingFilter)
        {
            return;
        }

        var compiled = CompiledFilter.Compile(CurrentFilter, QuickSearchText, SearchFolders);
        _compiledFilter = compiled;
        _filterUsesMedia = compiled.UsesMedia;
        _filterFollowsAnalysis = compiled.FollowsAnalysis;
        _list.Filter = compiled.IsActive ? compiled.Matches : null;
        IsFilterActive = compiled.IsActive;
        FilterErrorText = string.Join(Environment.NewLine, compiled.Errors);
        OnPropertyChanged(nameof(FilterButtonText));
        _checkAnchor = null;
        RefreshRows();
    }

    /// <summary>Spec/30: files left out because their value is not known are never left out silently.</summary>
    private string UnknownValuesText()
    {
        if (!_filterUsesMedia || _compiledFilter is not { } filter)
        {
            return "";
        }

        int notAnalysed = 0, unreadable = 0, timedOut = 0, passedOver = 0, notInMetadata = 0;
        foreach (var file in _list.Files)
        {
            if (filter.Evaluate(file) == FilterOutcome.Unknown && (!ShowOnlyAlerts || file.Alerts.HasIssues))
            {
                if (file.ProbeState == MediaProbeState.Failed)
                {
                    unreadable++;
                }
                else if (file.ProbeState == MediaProbeState.TimedOut)
                {
                    timedOut++;
                }
                else if (file.ProbeState is MediaProbeState.NotAnalysed or MediaProbeState.Stopped)
                {
                    passedOver++;
                }
                else if (file.Media is not null)
                {
                    notInMetadata++;
                }
                else
                {
                    notAnalysed++;
                }
            }
        }

        var parts = new List<string>();
        if (notAnalysed > 0)
        {
            parts.Add(notAnalysed.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " not analysed yet");
        }

        if (unreadable > 0)
        {
            parts.Add(unreadable.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " could not be read");
        }

        if (timedOut > 0)
        {
            parts.Add(SizeFormatter.Count(timedOut, "timeout", "timeouts"));
        }

        if (passedOver > 0)
        {
            parts.Add(passedOver.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " not analysed");
        }

        if (notInMetadata > 0)
        {
            parts.Add(notInMetadata.ToString("N0", System.Globalization.CultureInfo.InvariantCulture) + " not known from the metadata");
        }

        return parts.Count == 0 ? "" : " - " + string.Join(", ", parts);
    }

    /// <summary>The "WF updates" view has no new file to show: "No new files in watched folders".</summary>
    [ObservableProperty]
    public partial bool HasNoWatchUpdates { get; private set; }

    /// <summary>Filter texts that depend on the list (called with the other status texts).</summary>
    private void RefreshFilterStatus()
    {
        var shown = _list.ScopeFileCount;
        HasNoNameAlerts = _list.FileCount > 0 && ShowOnlyAlerts && _list.AlertFileCount == 0;
        // The "WF updates" view without new files (decision R2-5): its own message, not a filter without matches
        HasNoWatchUpdates = _list.FileCount > 0 && ListView == ListViewMode.WatchUpdates && shown == 0 && !IsFilterActive && !ShowOnlyAlerts;
        HasNoMatches = _list.FileCount > 0 && _list.HasScope && shown == 0 && !HasNoNameAlerts && !HasNoWatchUpdates;
        OnPropertyChanged(nameof(NoNameAlertsText));
        FilterStatusText = IsFilterActive || ShowOnlyAlerts
            ? $"Showing {shown.ToString("N0", System.Globalization.CultureInfo.InvariantCulture)} of {SizeFormatter.Count(_list.FileCount, "file", "files")}{UnknownValuesText()}"
            : "";
    }
}
