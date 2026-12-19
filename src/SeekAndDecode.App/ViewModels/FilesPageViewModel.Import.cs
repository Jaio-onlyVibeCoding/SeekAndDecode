using System.Collections.Concurrent;
using System.Globalization;
using System.Runtime.InteropServices;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Import;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Import part of the Files page (spec/30): drag &amp; drop, File > Import files/folder/path, background scan with batched UI updates,
/// Cancel that frees the UI at once (even when Windows is stuck on a dead server), skipped-files summary.
/// Imports requested while a scan runs are queued and run one after the other.
/// </summary>
public sealed partial class FilesPageViewModel
{
    private static readonly TimeSpan UiUpdateInterval = TimeSpan.FromMilliseconds(100);

    /// <summary>Files added to the list per UI update (keeps every update short, spec/70 "batch the UI updates").</summary>
    private const int MaxFilesPerUpdate = 1000;

    /// <summary>Longest single list update on the UI thread so far (measured for the 5,000-file acceptance test).</summary>
    internal TimeSpan LongestListUpdate { get; private set; }

    private readonly Queue<IReadOnlyList<string>> _pendingImports = new();
    private CancellationTokenSource? _importCts;
    private CancellationTokenSource? _pathCheckCts;
    private Task _importLoop = Task.CompletedTask;

    /// <summary>Bumped by Clear: batches of scans started before it are discarded.</summary>
    private int _listGeneration;

    /// <summary>Bumped by Cancel: a login prompt that was open at that moment does not lead to a retry.</summary>
    private int _cancelRequests;

    [ObservableProperty]
    public partial bool IsScanning { get; private set; }

    /// <summary>"Scanning... 1,204 files found" while a scan runs.</summary>
    [ObservableProperty]
    public partial string ScanProgressText { get; private set; } = "";

    /// <summary>Result of the last import ("1,204 files found - 12 files skipped"); empty before the first import.</summary>
    [ObservableProperty]
    public partial string LastImportText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasSkippedDetails { get; private set; }

    [ObservableProperty]
    public partial IReadOnlyList<FileDetailRow> SkippedDetails { get; private set; } = [];

    [ObservableProperty]
    public partial string SkippedDetailsTitle { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsSkippedVisible { get; private set; }

    [ObservableProperty]
    public partial bool IsImportPathVisible { get; private set; }

    [ObservableProperty]
    public partial string ImportPathText { get; set; } = "";

    [ObservableProperty]
    public partial string ImportPathError { get; private set; } = "";

    [ObservableProperty]
    public partial bool IsCheckingPath { get; private set; }

    /// <summary>Servers saved in Settings > Network shares, offered in the Import path dialog (refreshed each time it opens).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedServers))]
    [NotifyPropertyChangedFor(nameof(SavedServersHint))]
    public partial IReadOnlyList<string> SavedServers { get; private set; } = [];

    public bool HasSavedServers => SavedServers.Count > 0;

    public string SavedServersHint => HasSavedServers ? "Pick a server from Settings > Network shares" : "No server saved: add one in Settings > Network shares";

    /// <summary>Picking a saved server fills the path with <c>\\server\</c>; the user then types the share name.</summary>
    [ObservableProperty]
    public partial string? SelectedSavedServer { get; set; }

    partial void OnSelectedSavedServerChanged(string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            ImportPathText = @"\\" + value + @"\";
            ImportPathError = "";
            ImportPathNoticeLine.Close();
        }
    }

    /// <summary>Paths saved with "Save path" (settings <c>Import.SavedPaths</c>, most recent first).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasSavedPaths))]
    [NotifyPropertyChangedFor(nameof(SavedPathsHint))]
    public partial IReadOnlyList<string> SavedPaths { get; private set; } = [];

    public bool HasSavedPaths => SavedPaths.Count > 0;

    public string SavedPathsHint => HasSavedPaths ? "Pick a path saved with Save path" : "No path saved: use Save path below";

    /// <summary>Picking a saved path puts it in the path box.</summary>
    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(RemoveSavedPathCommand))]
    public partial string? SelectedSavedPath { get; set; }

    partial void OnSelectedSavedPathChanged(string? value)
    {
        if (!string.IsNullOrEmpty(value))
        {
            ImportPathText = value;
            ImportPathError = "";
            ImportPathNoticeLine.Close();
        }
    }

    /// <summary>Confirmation under the path box ("Path saved.").</summary>
    public TimedNotice ImportPathNoticeLine { get; } = new();

    public string ImportPathNotice => ImportPathNoticeLine.Text;

    /// <summary>True while the Windows folder dialog of Browse... is opening or open (it can take a while on a slow server).</summary>
    [ObservableProperty]
    public partial bool IsBrowsingPath { get; private set; }

    /// <summary>Saves the path in the box (checked like Import) at the top of the saved paths.</summary>
    [RelayCommand]
    private void SavePath()
    {
        var parsed = ImportPathParser.Parse(ImportPathText);
        if (!parsed.IsValid)
        {
            ImportPathNoticeLine.Close();
            ImportPathError = parsed.Error!;
            return;
        }

        var path = parsed.Path!;
        ImportPathText = path;
        ImportPathError = "";
        _settings.Update(s => s with
        {
            Import = s.Import with { SavedPaths = ImportSettings.NormalizeSavedPaths(s.Import.SavedPaths.Prepend(path)) },
        });
        LoadSavedPaths();
        ImportPathNoticeLine.Show("Path saved: pick it later from Saved paths.", NoticeKind.Success);
    }

    [RelayCommand(CanExecute = nameof(CanRemoveSavedPath))]
    private void RemoveSavedPath()
    {
        var path = SelectedSavedPath;
        if (path is null)
        {
            return;
        }

        _settings.Update(s => s with
        {
            Import = s.Import with
            {
                SavedPaths = ImportSettings.NormalizeSavedPaths(s.Import.SavedPaths.Where(p => !string.Equals(p, path, StringComparison.OrdinalIgnoreCase))),
            },
        });
        SelectedSavedPath = null;
        LoadSavedPaths();
        ImportPathNoticeLine.Show("Saved path removed.", NoticeKind.Success);
    }

    private bool CanRemoveSavedPath() => SelectedSavedPath is not null;

    private void LoadSavedPaths() => SavedPaths = [.. _settings.Current.Import.SavedPaths];

    /// <summary>
    /// Opens the Windows folder dialog: at the path in the box when it is a valid path, otherwise at the picked saved server
    /// (Windows lists its shares). The chosen folder goes in the box.
    /// </summary>
    [RelayCommand]
    private async Task BrowsePathAsync()
    {
        var parsed = ImportPathParser.Parse(ImportPathText);
        var start = parsed.IsValid ? parsed.Path : SelectedSavedServer is { Length: > 0 } server ? @"\\" + server : null;
        IsBrowsingPath = true;
        ImportPathNoticeLine.Close();
        try
        {
            var folder = await _services.Picker.PickFolderAsync(start);
            if (!string.IsNullOrEmpty(folder))
            {
                ImportPathText = folder;
                ImportPathError = "";
            }
        }
        catch (Exception ex) when (ex is COMException or InvalidOperationException or PlatformNotSupportedException)
        {
            _log.Error("The Windows folder dialog could not be opened.", ex);
            ImportPathError = "The Windows folder dialog could not be opened. Type the path instead.";
        }
        finally
        {
            IsBrowsingPath = false;
        }
    }

    /// <summary>Completes when no import is running or queued (tests, app exit).</summary>
    public Task WhenImportIdle() => _importLoop;

    /// <summary>Imports dropped or picked paths (files and folders, mixed).</summary>
    public void Import(IReadOnlyList<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var clean = paths.Where(p => !string.IsNullOrWhiteSpace(p)).ToList();
        if (clean.Count == 0)
        {
            return;
        }

        _pendingImports.Enqueue(clean);
        if (!IsScanning)
        {
            _importLoop = RunImportsAsync();
        }
    }

    [RelayCommand]
    private async Task ImportFilesAsync() => Import(await _services.Picker.PickFilesAsync());

    [RelayCommand]
    private async Task ImportFolderAsync() => Import(await _services.Picker.PickFoldersAsync());

    [RelayCommand]
    private void ShowImportPath()
    {
        ImportPathError = "";
        ImportPathNoticeLine.Close();
        SelectedSavedServer = null;
        SelectedSavedPath = null;
        SavedServers = [.. _services.Network.Servers.Select(s => s.Server)];
        LoadSavedPaths();
        IsImportPathVisible = true;
    }

    [RelayCommand]
    private void CancelImportPath()
    {
        _pathCheckCts?.Cancel();
        IsCheckingPath = false;
        IsImportPathVisible = false;
    }

    /// <summary>Parses the typed path, checks it in the background (a dead server may take long: the dialog has Cancel), then imports it.</summary>
    [RelayCommand]
    private async Task ConfirmImportPathAsync()
    {
        var parsed = ImportPathParser.Parse(ImportPathText);
        if (!parsed.IsValid)
        {
            ImportPathError = parsed.Error!;
            return;
        }

        ImportPathText = parsed.Path!;
        ImportPathError = "";
        IsCheckingPath = true;
        _pathCheckCts?.Cancel();
        using var cts = new CancellationTokenSource();
        _pathCheckCts = cts;
        try
        {
            var lister = _services.Lister;
            var path = parsed.Path!;
            var (entry, failure) = await Task.Factory
                .StartNew(() => lister.GetEntry(path), CancellationToken.None, TaskCreationOptions.LongRunning, TaskScheduler.Default)
                .WaitAsync(cts.Token);
            var needsLogin = parsed.IsUnc && failure?.Reason is SkipReason.LoginRequired or SkipReason.AccessDenied;
            if (entry is null && !needsLogin)
            {
                var reason = failure?.Reason ?? SkipReason.NotFound;
                ImportPathError = $"{char.ToUpperInvariant(SkippedEntry.ReasonText(reason)[0])}{SkippedEntry.ReasonText(reason)[1..]}." +
                    (string.IsNullOrEmpty(failure?.Message) ? "" : $" {failure.Message}");
                return;
            }

            // A share that needs a login is imported anyway: the import shows the Windows login prompt and retries.
            IsImportPathVisible = false;
            Import([path]);
        }
        catch (OperationCanceledException)
        {
            // Dialog cancelled while Windows was still trying to reach the server: the check finishes on its own in the background.
        }
        finally
        {
            if (ReferenceEquals(_pathCheckCts, cts))
            {
                _pathCheckCts = null;
                IsCheckingPath = false;
            }
        }
    }

    /// <summary>Cancels the running scan and drops queued imports. Files already found stay in the list.</summary>
    [RelayCommand]
    private void CancelImport()
    {
        _pendingImports.Clear();
        _cancelRequests++;
        _importCts?.Cancel();
    }

    [RelayCommand]
    private void ShowSkipped() => IsSkippedVisible = HasSkippedDetails;

    [RelayCommand]
    private void CloseSkipped() => IsSkippedVisible = false;

    private async Task RunImportsAsync()
    {
        IsScanning = true;
        try
        {
            while (_pendingImports.TryDequeue(out var paths))
            {
                var (summary, progress) = await ImportOneAsync(paths, earlier: null);
                if (summary is { Cancelled: false, LoginShares.Count: > 0 } && progress.Generation == _listGeneration)
                {
                    await LoginAndRetryAsync(summary, progress, paths);
                }
            }
        }
        finally
        {
            IsScanning = false;
            RaiseMediaChanged();
            ScanProgressText = "";
        }
    }

    /// <summary>
    /// Scans <paramref name="paths"/> and reports the result. For a retry after a login, <paramref name="earlier"/> is the first pass:
    /// the report covers both passes and the returned summary and progress are the combined ones.
    /// </summary>
    private async Task<(ImportSummary? Summary, ImportProgress Progress)> ImportOneAsync(IReadOnlyList<string> paths, EarlierPass? earlier)
    {
        using var cts = new CancellationTokenSource();
        _importCts = cts;
        var batches = new ConcurrentQueue<ScanBatch>();
        var accepting = 1;
        var progress = new ImportProgress
        {
            Generation = _listGeneration,
            Added = earlier?.Progress.Added ?? 0,
            Duplicates = earlier?.Progress.Duplicates ?? 0,
        };
        var classifier = new MediaTypeClassifier(_settings.Current.Import);
        var timer = new DispatcherTimer(UiUpdateInterval, DispatcherPriority.Background, (_, _) => Drain(batches, progress));
        timer.Start();
        ScanProgressText = "Scanning...";
        _log.Info($"Import started: {string.Join(", ", paths.Take(5))}{(paths.Count > 5 ? $" and {paths.Count - 5} more" : "")}");

        var scan = Task.Factory.StartNew(
            () => _scanner.Scan(paths, classifier, b =>
            {
                if (Volatile.Read(ref accepting) == 1)
                {
                    batches.Enqueue(b);
                }
            }, cts.Token),
            CancellationToken.None,
            TaskCreationOptions.LongRunning,
            TaskScheduler.Default);

        ImportSummary? summary = null;
        string? failure = null;
        try
        {
            summary = await scan.WaitAsync(cts.Token);
        }
        catch (OperationCanceledException)
        {
            // Cancel: stop listening now; a scan stuck in a network call ends by itself later and is ignored.
            _ = scan.ContinueWith(t => _log.Warn("Cancelled scan ended with an error", t.Exception), CancellationToken.None,
                TaskContinuationOptions.OnlyOnFaulted, TaskScheduler.Default);
        }
        catch (Exception ex)
        {
            failure = ex.Message;
            _log.Error("Import failed", ex);
        }
        finally
        {
            timer.Stop();
            Volatile.Write(ref accepting, 0);
            if (ReferenceEquals(_importCts, cts))
            {
                _importCts = null;
            }
        }

        // What is left goes in in slices, letting the UI breathe between them.
        while (Drain(batches, progress))
        {
            await Task.Delay(TimeSpan.FromMilliseconds(15));
        }

        if (earlier is not null && summary is not null)
        {
            summary = ImportSummary.Combine(earlier.Summary, summary, earlier.Retried);
        }

        ReportImport(summary, progress, failure);
        return (summary, progress);
    }

    /// <summary>
    /// Moves found files into the list, at most <see cref="MaxFilesPerUpdate"/> per call so one UI update never takes long.
    /// Returns true when batches are still waiting.
    /// </summary>
    private bool Drain(ConcurrentQueue<ScanBatch> batches, ImportProgress progress)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var changed = false;
        var files = 0;
        while (files < MaxFilesPerUpdate && batches.TryDequeue(out var batch))
        {
            if (progress.Generation != _listGeneration)
            {
                continue; // the list was cleared after this scan started
            }

            var result = _list.Add(batch.RootPath, batch.Files);
            progress.Added += result.Added;
            progress.Duplicates += result.Duplicates;
            progress.Found = batch.FoundSoFar;
            files += batch.Files.Count;
            changed = true;
        }

        if (changed)
        {
            StartAnalysisOfNewFiles();
            RefreshRows();
            ScanProgressText = $"Scanning... {SizeFormatter.Count(progress.Found, "file found", "files found")}";
            if (watch.Elapsed > LongestListUpdate)
            {
                LongestListUpdate = watch.Elapsed;
            }
        }

        return !batches.IsEmpty;
    }

    private void ReportImport(ImportSummary? summary, ImportProgress progress, string? failure)
    {
        if (progress.Generation != _listGeneration)
        {
            return; // cleared meanwhile: nothing of this import is shown
        }

        if (failure is not null)
        {
            LastImportText = $"Import failed: {failure}";
        }
        else if (summary is null)
        {
            LastImportText = $"Import cancelled: {SizeFormatter.Count(progress.Added, "file added", "files added")}";
        }
        else
        {
            LastImportText = summary.Describe(progress.Duplicates);
            var details = summary.Skipped.Select(s => s.ToRow()).ToList();
            var total = summary.SkippedFiles + summary.SkippedFolders;
            if (total > details.Count)
            {
                details.Add(FileDetailRow.Note($"... and {(total - details.Count).ToString("N0", CultureInfo.InvariantCulture)} more"));
            }

            SkippedDetails = details;
            HasSkippedDetails = details.Count > 0;
            SkippedDetailsTitle = $"Not imported ({SizeFormatter.Count(total, "item", "items")})";
            _log.Info($"Import finished: {LastImportText}");
        }
    }

    /// <summary>
    /// A share asked for a login (spec/30): show the standard Windows prompt, then import the paths under that share once more.
    /// Only the folders and files that failed are scanned again, so nothing is counted twice, and the report covers both passes.
    /// A cancelled prompt leaves the import as it is; a failed login is reported in the status bar; Clear or Cancel while the prompt
    /// is open stops here.
    /// </summary>
    private async Task LoginAndRetryAsync(ImportSummary summary, ImportProgress progress, IReadOnlyList<string> paths)
    {
        var generation = _listGeneration;
        var cancels = _cancelRequests;
        foreach (var share in summary.LoginShares.ToList())
        {
            ScanProgressText = $"Waiting for the Windows login to {share}...";
            var result = await _services.Network.PromptLoginAsync(share);
            if (generation != _listGeneration || cancels != _cancelRequests)
            {
                return;
            }

            if (result.Cancelled)
            {
                continue;
            }

            if (!result.Success)
            {
                LastImportText = $"{LastImportText} - login to {share} failed: {result.Message}";
                continue;
            }

            var shareKey = PathKey.Normalize(share);
            bool UnderShare(string path) => MediaList.IsSameOrAncestor(shareKey, PathKey.Normalize(path));
            var retried = summary.Skipped.Where(e => ImportSummary.NeedsLogin(e) && UnderShare(e.Path)).ToList();

            // The details list is capped: if the failed entries were not kept, scan the imported paths under the share again.
            var retry = retried.Count > 0 ? retried.Select(e => e.Path).ToList() : paths.Where(UnderShare).ToList();
            if (retry.Count == 0)
            {
                continue;
            }

            var (combined, combinedProgress) = await ImportOneAsync(retry, new EarlierPass(summary, retried, progress));
            if (combined is null || generation != _listGeneration)
            {
                return; // retry cancelled or failed (already reported), or the list was cleared
            }

            summary = combined;
            progress = combinedProgress;
        }
    }

    /// <summary>The first pass of an import that is retried after a login, and the skipped entries the retry scans again.</summary>
    private sealed record EarlierPass(ImportSummary Summary, IReadOnlyCollection<SkippedEntry> Retried, ImportProgress Progress);

    private void ClearImportReport()
    {
        LastImportText = "";
        SkippedDetails = [];
        HasSkippedDetails = false;
        IsSkippedVisible = false;
    }

    private sealed class ImportProgress
    {
        public int Added { get; set; }

        public int Duplicates { get; set; }

        public int Found { get; set; }

        public int Generation { get; init; }
    }
}
