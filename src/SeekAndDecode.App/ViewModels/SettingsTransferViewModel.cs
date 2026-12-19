using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Settings.Transfer;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>What the settings transfer dialog shows.</summary>
public enum SettingsTransferStep
{
    Closed,

    /// <summary>Saving, reading or checking: an animated bar and what runs (spec/20 "Busy feedback").</summary>
    Busy,

    /// <summary>The groups and check boxes of the file.</summary>
    Choose,

    /// <summary>"Replace N settings?" Yes / No.</summary>
    Confirm,

    /// <summary>After the import: what was imported, the paths missing here, Undo import.</summary>
    Summary,

    /// <summary>A result or a problem with Close.</summary>
    Message,
}

/// <summary>
/// File > Export settings... / Import settings... / Undo settings import (spec/10, decisions M6-1 .. M6-5). The export writes the transfer file
/// (by default in the exe folder); the import shows the file's groups with check boxes, asks, applies the checked ones, then lists the
/// programs and folders that are missing here. The settings before the import are kept in memory for Undo until the app closes.
/// </summary>
public sealed partial class SettingsTransferViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly IImportPicker _picker;
    private readonly SettingsTransferServices? _services;
    private readonly IAppLog _log;
    private readonly Action _openSettings;
    private AppSettings? _beforeImport;

    public SettingsTransferViewModel(SettingsService settings, IImportPicker picker, SettingsTransferServices? services, IAppLog log, Action openSettings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _picker = picker ?? throw new ArgumentNullException(nameof(picker));
        _services = services;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _openSettings = openSettings ?? throw new ArgumentNullException(nameof(openSettings));
    }

    public ObservableCollection<SettingsImportGroupViewModel> Groups { get; } = [];

    public ObservableCollection<string> PathProblems { get; } = [];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsOpen), nameof(IsBusy), nameof(IsChoosing), nameof(IsConfirming), nameof(IsSummary), nameof(IsMessage), nameof(ShowGroups))]
    [NotifyCanExecuteChangedFor(nameof(ExportCommand), nameof(ImportCommand), nameof(UndoImportCommand))]
    public partial SettingsTransferStep Step { get; private set; }

    public bool IsOpen => Step != SettingsTransferStep.Closed;

    public bool IsBusy => Step == SettingsTransferStep.Busy;

    public bool IsChoosing => Step == SettingsTransferStep.Choose;

    public bool IsConfirming => Step == SettingsTransferStep.Confirm;

    /// <summary>The list of groups stays on screen under the Yes / No question.</summary>
    public bool ShowGroups => Step is SettingsTransferStep.Choose or SettingsTransferStep.Confirm;

    public bool IsSummary => Step == SettingsTransferStep.Summary;

    public bool IsMessage => Step == SettingsTransferStep.Message;

    [ObservableProperty]
    public partial string Title { get; private set; } = "";

    [ObservableProperty]
    public partial string BusyText { get; private set; } = "";

    [ObservableProperty]
    public partial string MessageText { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsError { get; private set; }

    /// <summary>The file being imported.</summary>
    [ObservableProperty]
    public partial string FilePath { get; private set; } = "";

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(ApplyImportCommand))]
    public partial int CheckedCount { get; private set; }

    [ObservableProperty]
    public partial string ConfirmText { get; private set; } = "";

    [ObservableProperty]
    public partial string SummaryText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasPathProblems { get; private set; }

    /// <summary>The settings before the last import are kept: Undo puts them back (decision M6-5, until the app closes).</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(UndoImportCommand))]
    public partial bool CanUndo { get; private set; }

    public bool IsAvailable => _services is not null;

    private bool CanStart() => IsAvailable && Step == SettingsTransferStep.Closed;

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task ExportAsync()
    {
        var services = _services!;
        var path = await _picker.PickSettingsExportAsync(services.ExeFolder, SettingsTransfer.FileName);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        Title = "Export settings";
        ShowBusy("Saving the settings...");
        var settings = _settings.Current;
        string? problem;
        try
        {
            problem = await Task.Run(() => services.File.Export(path, settings));
        }
        catch (Exception ex)
        {
            // Never leave the dialog busy: it covers the whole window
            _log.Error($"Settings export to {path} failed", ex);
            problem = $"The settings could not be saved: {ex.Message}";
        }

        ShowMessage(problem ?? $"The settings were saved to {path}.\n\nOn the other PC, put this file next to SeekAndDecode.exe and use File > Import settings....",
            problem is not null);
    }

    [RelayCommand(CanExecute = nameof(CanStart))]
    private async Task ImportAsync()
    {
        var services = _services!;
        var path = await _picker.PickSettingsImportAsync(services.ExeFolder);
        if (string.IsNullOrWhiteSpace(path))
        {
            return;
        }

        Title = "Import settings";
        if (_settings.IsReadOnly)
        {
            ShowMessage("The settings of this session are read-only (see Help > Diagnostics), so imported settings could not be saved. Close the other "
                + "Seek and Decode windows and start the app again.", isError: true);
            return;
        }

        FilePath = path;
        ShowBusy("Reading the settings file...");
        var current = _settings.Current;
        SettingsImportReading reading;
        try
        {
            reading = await Task.Run(() =>
            {
                var (text, problem) = services.File.ReadText(path);
                return problem is null ? SettingsTransfer.Read(text, current) : new SettingsImportReading(null, [], problem);
            });
        }
        catch (Exception ex)
        {
            _log.Error($"Settings import from {path} could not be read", ex);
            reading = new SettingsImportReading(null, [], $"The settings file could not be read: {ex.Message}");
        }

        if (!reading.IsOk)
        {
            _log.Warn($"Settings import from {path} refused: {reading.Problem}");
            ShowMessage(reading.Problem!, isError: true);
            return;
        }

        Groups.Clear();
        foreach (var group in reading.Groups.Where(g => g.Items.Count > 0))
        {
            var row = new SettingsImportGroupViewModel(group, UpdateCount);
            row.PropertyChanged += (_, e) =>
            {
                if (e.PropertyName == nameof(SettingsImportGroupViewModel.IsExpanded))
                {
                    OnPropertyChanged(nameof(ToggleAllGroupsText));
                }
            };
            Groups.Add(row);
        }

        UpdateCount();
        OnPropertyChanged(nameof(ToggleAllGroupsText));
        Step = SettingsTransferStep.Choose;
    }

    /// <summary>The button of the dialog, as on the Settings page: "Collapse all" while any group is open, otherwise "Expand all".</summary>
    public string ToggleAllGroupsText => Groups.Any(g => g.IsExpanded) ? "Collapse all" : "Expand all";

    /// <summary>One button: closes every group when any is open, otherwise opens them all.</summary>
    [RelayCommand]
    private void ToggleAllGroups()
    {
        var expand = !Groups.Any(g => g.IsExpanded);
        foreach (var group in Groups)
        {
            group.IsExpanded = expand;
        }
    }

    [RelayCommand]
    private void CheckAll() => SetAll(true);

    [RelayCommand]
    private void UncheckAll() => SetAll(false);

    private bool CanApply() => CheckedCount > 0;

    /// <summary>Import: asks first (decision M6-2).</summary>
    [RelayCommand(CanExecute = nameof(CanApply))]
    private void ApplyImport()
    {
        ConfirmText = $"Replace {Count(CheckedCount, "setting")} of this PC with those of the file? Everything unchecked stays as it is.";
        Step = SettingsTransferStep.Confirm;
    }

    [RelayCommand]
    private void CancelConfirm() => Step = SettingsTransferStep.Choose;

    [RelayCommand]
    private async Task ConfirmImportAsync()
    {
        var items = CheckedItems();
        var before = _settings.Current;
        // Undo is possible before anything changes, so a page that fails while it reloads never leaves an import without a way back
        _beforeImport = before;
        CanUndo = true;
        ShowBusy("Applying the settings...");
        try
        {
            _settings.ReplaceAll(SettingsTransfer.Apply(before, items));
        }
        catch (Exception ex)
        {
            _log.Error("Applying the imported settings failed", ex);
            ShowMessage($"Applying the settings failed: {ex.Message} Use Undo settings import in the File menu to go back.", isError: true);
            return;
        }

        _log.Info($"Settings imported from {FilePath}: {items.Count} items ({string.Join(", ", items.Select(i => i.Id).Take(200))})");

        ShowBusy("Checking the imported programs and folders...");
        IReadOnlyList<SettingsPathProblem> problems;
        try
        {
            problems = await _services!.Paths.CheckAsync(SettingsTransfer.PathsOf(items), CancellationToken.None);
        }
        catch (Exception ex)
        {
            _log.Warn("The check of the imported paths failed", ex);
            problems = [];
        }

        PathProblems.Clear();
        foreach (var problem in problems)
        {
            PathProblems.Add(problem.Text);
        }

        HasPathProblems = PathProblems.Count > 0;
        SummaryText = $"{Count(items.Count, "setting")} imported from {Path.GetFileName(FilePath)}."
            + (HasPathProblems
                ? " These programs and folders are not on this PC: the settings keep them, change them in Settings or on their page."
                : " Every imported program and folder was found.");
        Groups.Clear();
        Step = SettingsTransferStep.Summary;
    }

    /// <summary>Puts back the settings as they were just before the last import.</summary>
    [RelayCommand(CanExecute = nameof(CanUndoNow))]
    private void UndoImport()
    {
        if (_beforeImport is not { } before)
        {
            return;
        }

        _beforeImport = null;
        CanUndo = false;
        Title = "Undo settings import";
        try
        {
            _settings.ReplaceAll(before);
        }
        catch (Exception ex)
        {
            _log.Error("Undo of the settings import failed", ex);
            ShowMessage($"Undo failed while the pages reloaded: {ex.Message}", isError: true);
            return;
        }

        _log.Info("Settings import undone.");
        ShowMessage("The import was undone: the settings are as they were before it.", isError: false);
    }

    /// <summary>Undo only while nothing runs: from the summary, a message or the File menu, never during a save, read or check.</summary>
    private bool CanUndoNow() => CanUndo && Step is SettingsTransferStep.Closed or SettingsTransferStep.Summary or SettingsTransferStep.Message;

    [RelayCommand]
    private void OpenSettings()
    {
        Close();
        _openSettings();
    }

    /// <summary>Close, Cancel or Esc; nothing to close while busy.</summary>
    [RelayCommand]
    private void Close()
    {
        if (Step == SettingsTransferStep.Busy)
        {
            return;
        }

        Groups.Clear();
        Step = SettingsTransferStep.Closed;
    }

    private void SetAll(bool check)
    {
        foreach (var group in Groups)
        {
            group.SetAll(check);
        }

        UpdateCount();
    }

    private List<SettingsImportItem> CheckedItems() =>
        [.. Groups.SelectMany(g => g.Items).Where(i => i.IsChecked).Select(i => i.Item)];

    private void UpdateCount() => CheckedCount = Groups.Sum(g => g.Items.Count(i => i.IsChecked));

    private void ShowBusy(string text)
    {
        BusyText = text;
        Step = SettingsTransferStep.Busy;
    }

    private void ShowMessage(string text, bool isError)
    {
        MessageText = text;
        IsError = isError;
        Step = SettingsTransferStep.Message;
    }

    private static string Count(int count, string noun) => count == 1 ? $"1 {noun}" : $"{count} {noun}s";
}
