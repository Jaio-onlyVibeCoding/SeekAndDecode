using System.Collections.Concurrent;
using System.Diagnostics;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Infrastructure.Media;

/// <summary>A finished analysis, waiting to be applied to the list.</summary>
public sealed record MediaProbeCompletion(string Path, MediaParseResult Result);

/// <summary>Tells whether a path is on the network (spec/40: 2 to 4 files at a time there).</summary>
public interface INetworkPathDetector
{
    bool IsNetworkPath(string path);
}

/// <summary>UNC paths and mapped network drives.</summary>
public sealed class WindowsNetworkPathDetector : INetworkPathDetector
{
    public bool IsNetworkPath(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            return true;
        }

        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal))
        {
            return false;
        }

        if (path.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return true;
        }

        try
        {
            return path.Length >= 2 && path[1] == ':' && new DriveInfo(path[..1]).DriveType == DriveType.Network;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}

/// <summary>
/// Background analysis of the listed files (spec/40, spec/70): limited concurrency, one limit for local disks and a lower one for the
/// network, so a slow share never holds up local files; cancellable per file and as a whole. Results wait in <see cref="Drain"/> so the
/// UI applies them in batches. Thread-safe.
/// </summary>
public sealed class MediaProbeScheduler : IDisposable
{
    private readonly IMediaProber _prober;
    private readonly INetworkPathDetector _network;
    private readonly int _localConcurrency;
    private readonly int? _fixedNetworkConcurrency;
    private readonly AdaptiveNetworkLimit _networkLimit = new();
    private readonly Func<TimeSpan?> _networkTimeout;
    private readonly object _gate = new();
    private readonly Lane _local = new();
    private readonly Lane _remote = new();
    private readonly Dictionary<string, Item> _items = new(PathKey.Comparer);
    private readonly ConcurrentQueue<MediaProbeCompletion> _completed = new();
    private TaskCompletionSource _idle = NewIdleSource(completed: true);
    private bool _disposed;

    /// <param name="prober">Analyses one file.</param>
    /// <param name="network">Tells which files are on the network.</param>
    /// <param name="localConcurrency">Files at once on local disks; by default half the cores.</param>
    /// <param name="networkConcurrency">A fixed number of files at once on the network; by default it follows <see cref="AdaptiveNetworkLimit"/>.</param>
    /// <param name="networkTimeout">The forced time limit on network disks, if any.</param>
    public MediaProbeScheduler(IMediaProber prober, INetworkPathDetector network, int? localConcurrency = null, int? networkConcurrency = null, Func<TimeSpan?>? networkTimeout = null)
    {
        _prober = prober ?? throw new ArgumentNullException(nameof(prober));
        _network = network ?? throw new ArgumentNullException(nameof(network));
        _localConcurrency = Math.Max(1, localConcurrency ?? Environment.ProcessorCount / 2);
        _fixedNetworkConcurrency = networkConcurrency is { } count ? Math.Max(1, count) : null;
        _networkTimeout = networkTimeout ?? (() => null);
    }

    /// <summary>Raised on a background thread when <see cref="Drain"/> has something new.</summary>
    public event EventHandler? ResultsAvailable;

    /// <summary>The file is waiting or running.</summary>
    public bool IsActive(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            return _items.ContainsKey(path);
        }
    }

    /// <summary>Files waiting or running.</summary>
    public int ActiveCount
    {
        get
        {
            lock (_gate)
            {
                return _items.Count;
            }
        }
    }

    /// <summary>Completes when nothing is waiting or running (results may still wait in <see cref="Drain"/>).</summary>
    public Task WhenIdle
    {
        get
        {
            lock (_gate)
            {
                return _idle.Task;
            }
        }
    }

    /// <param name="files">The files to analyse.</param>
    /// <param name="fresh">Analyse again (spec/40): skips the saved results and takes the place of an analysis of the same file still running or waiting.</param>
    public void Enqueue(IEnumerable<(string Path, long Size)> files, bool fresh = false)
    {
        ArgumentNullException.ThrowIfNull(files);
        var driveIsNetwork = new Dictionary<char, bool>();
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            foreach (var (path, size) in files)
            {
                if (_items.TryGetValue(path, out var existing))
                {
                    if (!fresh)
                    {
                        continue;
                    }

                    CancelItem(existing);
                }

                var item = new Item(path, size, IsNetwork(path, driveIsNetwork) ? _remote : _local) { Fresh = fresh };
                _items.Add(path, item);
                item.Lane.Waiting.Enqueue(item);
            }

            if (_items.Count > 0 && _idle.Task.IsCompleted)
            {
                _idle = NewIdleSource(completed: false);
            }

            Pump();
        }
    }

    /// <summary>The file left the list or changed its name: its result is no longer wanted.</summary>
    public void Cancel(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            if (_items.TryGetValue(path, out var item))
            {
                CancelItem(item);
            }

            CompleteIdleIfEmpty();
        }
    }

    /// <summary>Cancels these files and waits until the ones already running have stopped, so nothing holds them open (before a rename).</summary>
    public Task CancelAndWaitAsync(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var running = new List<Task>();
        lock (_gate)
        {
            foreach (var path in paths)
            {
                if (_items.TryGetValue(path, out var item))
                {
                    if (item.Cancellation is not null)
                    {
                        running.Add(item.Finished.Task);
                    }

                    CancelItem(item);
                }
            }

            CompleteIdleIfEmpty();
        }

        return Task.WhenAll(running);
    }

    public void CancelAll()
    {
        lock (_gate)
        {
            foreach (var item in _items.Values.ToList())
            {
                CancelItem(item);
            }

            CompleteIdleIfEmpty();
        }
    }

    /// <summary>Takes every result that arrived since the last call.</summary>
    public IReadOnlyList<MediaProbeCompletion> Drain()
    {
        var results = new List<MediaProbeCompletion>();
        while (_completed.TryDequeue(out var completion))
        {
            results.Add(completion);
        }

        return results;
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
        }

        CancelAll();
    }

    private bool IsNetwork(string path, Dictionary<char, bool> driveIsNetwork)
    {
        if (path.Length < 2 || path[1] != ':')
        {
            return _network.IsNetworkPath(path);
        }

        var drive = char.ToUpperInvariant(path[0]);
        if (!driveIsNetwork.TryGetValue(drive, out var isNetwork))
        {
            isNetwork = _network.IsNetworkPath(path);
            driveIsNetwork.Add(drive, isNetwork);
        }

        return isNetwork;
    }

    private void CancelItem(Item item)
    {
        _items.Remove(item.Path);
        item.IsCancelled = true;
        item.Cancellation?.Cancel();
    }

    private void Pump()
    {
        Pump(_local, _localConcurrency);
        Pump(_remote, _fixedNetworkConcurrency ?? _networkLimit.Current);
    }

    private void Pump(Lane lane, int limit)
    {
        while (lane.Running < limit && lane.Waiting.TryDequeue(out var item))
        {
            if (item.IsCancelled)
            {
                continue;
            }

            lane.Running++;
            item.Cancellation = new CancellationTokenSource();
            _ = Task.Run(() => RunAsync(item));
        }
    }

    private async Task RunAsync(Item item)
    {
        MediaParseResult? result = null;
        var watch = Stopwatch.StartNew();
        try
        {
            // Read when the file starts, so a change of the setting also reaches the files still waiting
            var forced = item.Lane == _remote ? _networkTimeout() : null;
            result = forced switch
            {
                { } none when none <= TimeSpan.Zero => new MediaParseResult(null, null, NotAnalysed: true),
                _ when item.Fresh => await _prober.ProbeFreshAsync(item.Path, item.Size, forced, item.Cancellation!.Token).ConfigureAwait(false),
                null => await _prober.ProbeAsync(item.Path, item.Size, item.Cancellation!.Token).ConfigureAwait(false),
                { } limit => await _prober.ProbeAsync(item.Path, item.Size, limit, item.Cancellation!.Token).ConfigureAwait(false),
            };
        }
        catch (OperationCanceledException) when (item.IsCancelled)
        {
            // Cancelled: nobody wants a result
        }
        catch (OperationCanceledException ex)
        {
            // Not asked for: without a result this file would wait for ever
            result = new MediaParseResult(null, "The analysis stopped by itself: " + ex.Message);
        }
        catch (Exception ex) when (!IsFatal(ex))
        {
            result = new MediaParseResult(null, "The analysis failed: " + ex.Message);
        }

        var deliver = false;
        lock (_gate)
        {
            item.Lane.Running--;
            if (item.Lane == _remote && result is { NotAnalysed: false, FromCache: false })
            {
                _networkLimit.Report(watch.Elapsed, result.TimedOut);
            }

            if (!item.IsCancelled)
            {
                _items.Remove(item.Path);
                deliver = result is not null;
            }

            item.Cancellation!.Dispose();
            item.Cancellation = null;
            if (deliver)
            {
                _completed.Enqueue(new MediaProbeCompletion(item.Path, result!));
            }

            if (!_disposed)
            {
                Pump();
            }

            CompleteIdleIfEmpty();
        }

        item.Finished.TrySetResult();
        if (deliver)
        {
            ResultsAvailable?.Invoke(this, EventArgs.Empty);
        }
    }

    private void CompleteIdleIfEmpty()
    {
        if (_items.Count == 0)
        {
            _idle.TrySetResult();
        }
    }

    private static bool IsFatal(Exception ex) => ex is OutOfMemoryException or AccessViolationException;

    private static TaskCompletionSource NewIdleSource(bool completed)
    {
        var source = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        if (completed)
        {
            source.SetResult();
        }

        return source;
    }

    private sealed class Lane
    {
        public Queue<Item> Waiting { get; } = new();

        public int Running { get; set; }
    }

    private sealed class Item(string path, long size, Lane lane)
    {
        public string Path { get; } = path;

        public long Size { get; } = size;

        public Lane Lane { get; } = lane;

        public bool IsCancelled { get; set; }

        public bool Fresh { get; init; }

        public CancellationTokenSource? Cancellation { get; set; }

        public TaskCompletionSource Finished { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
    }
}
