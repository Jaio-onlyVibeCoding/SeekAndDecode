using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// The Stop button next to "Analysing N of M files", and the check that no file waits for an analysis nobody is running (spec/40).
/// </summary>
public sealed partial class FilesPageViewModel
{
    /// <summary>How often the check runs while the status bar says Analysing.</summary>
    private static readonly TimeSpan AnalysisCheckInterval = TimeSpan.FromSeconds(5);

    /// <summary>Files found with no analysis at the last check: they must be still so at the next one, as a command may be between two steps.</summary>
    private readonly HashSet<string> _seenLost = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files already sent again once by the check.</summary>
    private readonly HashSet<string> _sentAgain = new(StringComparer.OrdinalIgnoreCase);

    private DispatcherTimer? _analysisCheckTimer;

    /// <summary>Stop pressed during an import: the files it still finds are not analysed either.</summary>
    private bool _stopWhileScanning;

    /// <summary>Times Stop was pressed: a size read started before the last one sends nothing.</summary>
    private int _analysisStops;

    private int _readsAgainRunning;

    /// <summary>"12 files: analysis stopped" (empty when none).</summary>
    [ObservableProperty]
    public partial string StoppedText { get; private set; } = "";

    /// <summary>
    /// Stop: what arrived stays, every file still waiting is marked, and running ffprobe processes are killed in the background. The status changes
    /// at once, also when a disk does not answer: a process on a dead disk may need a while to die, and its slot stays taken until it does.
    /// </summary>
    [RelayCommand]
    private void StopAnalysis()
    {
        ApplyProbeResults();
        _analysisStops++;
        _stopWhileScanning = IsScanning;
        _services.Probes.CancelAll();
        var stopped = _list.StopWaitingFiles();
        _seenLost.Clear();
        _sentAgain.Clear();
        _log.Info($"Analysis stopped by the user: {SizeFormatter.Count(stopped, "file", "files")} not analysed.");
        foreach (var row in Rows)
        {
            row.RefreshCells();
        }

        RefreshAnalysisStatus();
        RefreshRows();
    }

    partial void OnIsAnalysingChanged(bool value)
    {
        if (value)
        {
            _analysisCheckTimer ??= new DispatcherTimer(AnalysisCheckInterval, DispatcherPriority.Background, (_, _) => CheckAnalysisIsRunning());
            _analysisCheckTimer.Start();
        }
        else
        {
            _analysisCheckTimer?.Stop();
            _seenLost.Clear();
            _sentAgain.Clear();
        }
    }

    partial void OnIsScanningChanged(bool value)
    {
        if (!value)
        {
            _stopWhileScanning = false;
        }
    }

    /// <summary>
    /// The list says a file is waiting while the analysis knows nothing about it: nothing would ever end that wait. It gets one more analysis,
    /// then it is marked as failed with the reason. A count that drifted is corrected. Both are logged: they should never happen.
    /// </summary>
    internal void CheckAnalysisIsRunning()
    {
        if (_readsAgainRunning > 0 || IsScanning || IsRenaming || _list.HasNewFiles)
        {
            _seenLost.Clear();
            return;
        }

        ApplyProbeResults();
        if (_list.PendingProbeCount <= _services.Probes.ActiveCount)
        {
            _seenLost.Clear();
            return;
        }

        var lost = _list.Files.Where(f => f.ProbeState == MediaProbeState.Pending && !_services.Probes.IsActive(f.Path)).ToList();
        if (lost.Count == 0)
        {
            if (_list.PendingProbeCount > _services.Probes.ActiveCount && _list.RecountProbeStates())
            {
                _log.Warn($"The count of the files waiting for the analysis was wrong: now {_list.PendingProbeCount}.");
                RefreshAnalysisStatus();
            }

            _seenLost.Clear();
            return;
        }

        var confirmed = lost.Where(f => _seenLost.Contains(f.Path)).ToList();
        _seenLost.Clear();
        _seenLost.UnionWith(lost.Select(f => f.Path));
        foreach (var file in confirmed)
        {
            _seenLost.Remove(file.Path);
            if (_sentAgain.Add(file.Path))
            {
                _log.Warn($"\"{file.Path}\" was waiting for an analysis nobody was running: sent again.");
                _services.Probes.Enqueue([(file.Path, file.Size)], fresh: true);
            }
            else
            {
                _log.Warn($"\"{file.Path}\" was waiting for an analysis nobody was running, twice: marked as failed.");
                _list.SetProbeResult(file.Path, new MediaParseResult(null, "The analysis of this file was lost: use Analyse again."));
                if (_fileRows.TryGetValue(file, out var row))
                {
                    row.RefreshCells();
                }
            }
        }

        RefreshAnalysisStatus();
    }
}
