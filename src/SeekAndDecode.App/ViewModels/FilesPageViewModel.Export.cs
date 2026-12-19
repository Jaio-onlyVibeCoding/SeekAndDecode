using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>What the export dialog holds (requests 7: the Export list button).</summary>
public enum ListExportKind
{
    /// <summary>Export rejected (spec/40): the rejected files with the reasons.</summary>
    Rejected,

    /// <summary>Export selected: the checked files with the visible columns, in the order of the list.</summary>
    Selected,

    /// <summary>Export group: the files of the groups of Accepted files, rejected and Not decided left out, with the visible columns.</summary>
    Group,
}

/// <summary>
/// The Export list button (spec/40, requests 7): Export selected, Export group and Export rejected. Each opens the same dialog, which gives the
/// count and offers Copy list and Save .csv.
/// </summary>
public sealed partial class FilesPageViewModel
{
    /// <summary>The files of the open dialog, taken when it opened: the count it shows is what gets exported.</summary>
    private List<RejectedFile> _rejectedFiles = [];

    /// <summary>The table of Export selected or Export group, taken when the dialog opened.</summary>
    private ListTable? _exportTable;

    private ListExportKind _exportKind;

    /// <summary>Enabled with files in the list and at least one active group: only then a file can be rejected.</summary>
    public bool CanExportRejected => HasFiles && AcceptedFiles.HasActiveGroups;

    [ObservableProperty]
    public partial bool IsExportRejectedVisible { get; private set; }

    /// <summary>The list or the file is being prepared: the dialog shows it and waits.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsExportRejectedIdle))]
    public partial bool IsExportingRejected { get; private set; }

    public bool IsExportRejectedIdle => !IsExportingRejected;

    [ObservableProperty]
    public partial string ExportRejectedText { get; private set; } = "";

    /// <summary>The title of the dialog: Export rejected, Export selected or Export group.</summary>
    [ObservableProperty]
    public partial string ExportTitle { get; private set; } = "Export rejected";

    [ObservableProperty]
    public partial string ExportCopyTip { get; private set; } = RejectedCopyTip;

    [ObservableProperty]
    public partial string ExportSaveTip { get; private set; } = RejectedSaveTip;

    private const string RejectedCopyTip = "Copy the file names and the reasons";
    private const string RejectedSaveTip = "Choose where to save a file with the columns Name, Actual value and Required value, one row per file";
    private const string ListCopyTip = "Copy the titles, then one line per file with the visible columns divided by //";
    private const string ListSaveTip = "Choose where to save a file with the visible columns in their order, one row per file in the order of the list";

    /// <summary>The rules of the moment of the click: they can change in Settings while the dialog is open, and the file must explain the list it was asked for.</summary>
    private AcceptedMatcher? _rejectedMatcher;

    private int _exportRequest;

    [RelayCommand]
    private async Task RequestExportRejectedAsync()
    {
        var matcher = AcceptedFiles;
        var request = ++_exportRequest;
        SetExportKind(ListExportKind.Rejected);
        var shown = _list.ScopeFiles.Where(f => f.Media is not null).Select(f => new RejectedFile(f.Name, f.Media!)).ToList();
        List<RejectedFile> rejected;
        if (shown.Count < BackgroundRulesThreshold)
        {
            rejected = Rejected(shown, matcher);
        }
        else
        {
            // Spec/40: a long list with many rules is prepared off the UI thread, with the dialog open and its indicator
            ExportRejectedText = "";
            IsExportRejectedVisible = true;
            IsExportingRejected = true;
            try
            {
                rejected = await Task.Run(() => Rejected(shown, matcher)).ConfigureAwait(true);
            }
            finally
            {
                IsExportingRejected = false;
            }

            if (request != _exportRequest || !IsExportRejectedVisible)
            {
                return;
            }
        }

        _rejectedMatcher = matcher;
        _rejectedFiles = rejected;
        if (_rejectedFiles.Count == 0)
        {
            IsExportRejectedVisible = false;
            Notice.Show("No rejected files in the list.", NoticeKind.Warning);
            return;
        }

        ExportRejectedText = $"{SizeFormatter.Count(_rejectedFiles.Count, "rejected file", "rejected files")}.{WaitingText()}";
        IsExportRejectedVisible = true;
    }

    /// <summary>Export selected (requests 7): the checked files that pass the filter, in the order of the list, with the visible columns.</summary>
    [RelayCommand]
    private async Task RequestExportSelectedAsync()
    {
        var files = _list.FilesInListOrder().Where(f => f.IsChecked).ToList();
        if (files.Count == 0)
        {
            Notice.Show(_list.CheckedCount > 0 ? "The checked files are hidden by the search or the filter." : "Check the files to export first.", NoticeKind.Warning);
            return;
        }

        var hidden = _list.CheckedCount - files.Count;
        var hiddenText = hidden > 0 ? $" {SizeFormatter.Count(hidden, "checked file is", "checked files are")} hidden by the search or the filter and not exported." : "";
        var columns = VisibleColumns();
        await OpenListExportAsync(ListExportKind.Selected, files.Count, () => ListExport.Table(columns, files),
            $"{SizeFormatter.Count(files.Count, "checked file", "checked files")}.{hiddenText}").ConfigureAwait(true);
    }

    /// <summary>Export group (requests 7): the files of each group of Accepted files; rejected and Not decided files left out (user 2026-11-16).</summary>
    [RelayCommand]
    private async Task RequestExportGroupAsync()
    {
        var files = _list.FilesByGroupInListOrder();
        if (files.Count == 0)
        {
            Notice.Show(AcceptedFiles.HasActiveGroups ? "No files in the groups: every file shown is rejected or not decided." : "No active group: turn one on in Settings > Highlight rules > Accepted files.", NoticeKind.Warning);
            return;
        }

        var groups = files.Select(f => f.Group).Distinct(StringComparer.Ordinal).Count();
        var columns = VisibleColumns();
        await OpenListExportAsync(ListExportKind.Group, files.Count, () => ListExport.GroupTable(columns, files),
            $"{SizeFormatter.Count(files.Count, "file", "files")} in {SizeFormatter.Count(groups, "group", "groups")}, rejected and not decided files left out.{WaitingText()}").ConfigureAwait(true);
    }

    private List<ListColumn> VisibleColumns() => [.. Columns.Visible.Select(c => c.Column)];

    private string WaitingText() =>
        _list.PendingProbeCount > 0 ? $" {SizeFormatter.Count(_list.PendingProbeCount, "file is", "files are")} still waiting for the analysis and not counted." : "";

    /// <summary>Reads the cells: a long list off the UI thread, with the dialog open and its indicator.</summary>
    private async Task OpenListExportAsync(ListExportKind kind, int count, Func<ListTable> build, string text)
    {
        var request = ++_exportRequest;
        SetExportKind(kind);
        _exportTable = null;
        if (count < BackgroundRulesThreshold)
        {
            _exportTable = build();
        }
        else
        {
            ExportRejectedText = "";
            IsExportRejectedVisible = true;
            IsExportingRejected = true;
            try
            {
                var table = await Task.Run(build).ConfigureAwait(true);
                if (request != _exportRequest || !IsExportRejectedVisible)
                {
                    return;
                }

                _exportTable = table;
            }
            finally
            {
                IsExportingRejected = false;
            }
        }

        ExportRejectedText = text;
        IsExportRejectedVisible = true;
    }

    private void SetExportKind(ListExportKind kind)
    {
        _exportKind = kind;
        ExportTitle = kind switch
        {
            ListExportKind.Selected => "Export selected",
            ListExportKind.Group => "Export group",
            _ => "Export rejected",
        };
        ExportCopyTip = kind == ListExportKind.Rejected ? RejectedCopyTip : ListCopyTip;
        ExportSaveTip = kind == ListExportKind.Rejected ? RejectedSaveTip : ListSaveTip;
    }

    private static List<RejectedFile> Rejected(List<RejectedFile> files, AcceptedMatcher matcher) =>
        [.. files.Where(f => matcher.SectionOf(f.Media) == AcceptedMatcher.Rejected)];

    [RelayCommand]
    private void CancelExportRejected() => CloseExportRejected();

    /// <summary>The text for the clipboard, which the view fills: it is the one that can reach it. Null while another export runs.</summary>
    public async Task<string?> BuildRejectedTextAsync()
    {
        if (IsExportingRejected)
        {
            return null;
        }

        IsExportingRejected = true;
        try
        {
            if (_exportKind != ListExportKind.Rejected)
            {
                var table = _exportTable;
                return table is null ? null : await Task.Run(() => ListExport.ToText(table)).ConfigureAwait(true);
            }

            var (matcher, files) = (_rejectedMatcher ?? AcceptedFiles, _rejectedFiles);
            return await Task.Run(() => RejectedExport.ToText(matcher, files)).ConfigureAwait(true);
        }
        finally
        {
            IsExportingRejected = false;
        }
    }

    /// <summary>The clipboard took the list.</summary>
    public void NoteRejectedCopied()
    {
        Notice.Show($"{ExportedCount()} copied.", NoticeKind.Success);
        CloseExportRejected();
    }

    /// <summary>"3 rejected files", "3 files": what the open dialog exports.</summary>
    private string ExportedCount() => _exportKind == ListExportKind.Rejected
        ? SizeFormatter.Count(_rejectedFiles.Count, "rejected file", "rejected files")
        : SizeFormatter.Count(_exportTable?.Rows.Count ?? 0, "file", "files");

    /// <summary>Asks where to save, then writes without holding the UI: the destination may be a slow network share.</summary>
    [RelayCommand]
    private async Task SaveRejectedCsvAsync()
    {
        if (IsExportingRejected)
        {
            return;
        }

        IsExportingRejected = true;
        string? path = null;
        try
        {
            var defaultName = _exportKind switch
            {
                ListExportKind.Selected => ListExport.SelectedFileName,
                ListExportKind.Group => ListExport.GroupFileName,
                _ => RejectedExport.DefaultFileName,
            };
            if (await _services.RejectedExport.PickCsvAsync(defaultName).ConfigureAwait(true) is not { } picked)
            {
                return; // back to the dialog, nothing lost
            }

            var target = RejectedExport.CsvPath(picked);
            path = target;
            var separator = CultureInfo.CurrentCulture.TextInfo.ListSeparator;
            var (kind, table, matcher, files) = (_exportKind, _exportTable, _rejectedMatcher ?? AcceptedFiles, _rejectedFiles);
            var count = ExportedCount();
            await Task.Run(async () =>
            {
                var csv = kind == ListExportKind.Rejected || table is null ? RejectedExport.ToCsv(matcher, files, separator) : ListExport.ToCsv(table, separator);
                await _services.RejectedExport.WriteAsync(target, csv).ConfigureAwait(false);
            }).ConfigureAwait(true);
            Notice.Show($"{count} saved to {target}.", NoticeKind.Success, "Open folder", () => _ = LaunchAsync($"Opening Explorer on {Path.GetFileName(target)}...", () => _services.Shell.ShowFileInExplorer(target), Path.GetFileName(target), "Explorer", "explorer|" + target));
            CloseExportRejected();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.Error($"{ExportTitle} could not save the file", ex);
            Notice.Show(ex is UnauthorizedAccessException && Infrastructure.IO.ProtectedFolders.IsProtected(path) ? Infrastructure.IO.ProtectedFolders.Hint : $"Could not save the file: {ex.Message}", NoticeKind.Error);
            CloseExportRejected();
        }
        finally
        {
            IsExportingRejected = false;
        }
    }

    private void CloseExportRejected()
    {
        IsExportRejectedVisible = false;
        _rejectedFiles = [];
        _exportTable = null;
        _rejectedMatcher = null;
    }
}
