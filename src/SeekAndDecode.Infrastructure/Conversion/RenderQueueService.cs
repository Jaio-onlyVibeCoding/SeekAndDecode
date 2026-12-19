using System.Collections.Concurrent;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>
/// Runs the shared Render Queue (spec/60): starts jobs in the current order up to the parallel limit, passes progress to the state, cancels
/// processes, and tells when a job and the whole queue end. Keeps Windows awake while jobs run (spec/70). Events come from background
/// threads; the UI marshals them. Never throws from a job.
/// </summary>
public sealed class RenderQueueService : IDisposable
{
    private readonly IReadOnlyList<IJobRunner> _runners;
    private readonly IClock _clock;
    private readonly IAppLog _log;
    private readonly IKeepAwake _keepAwake;
    private readonly ConcurrentDictionary<long, CancellationTokenSource> _running = new();
    private readonly ConcurrentDictionary<long, Task> _tasks = new();
    private readonly Lock _pumpGate = new();
    private int _disposed;

    public RenderQueueService(IEnumerable<IJobRunner> runners, IClock clock, IAppLog log, IKeepAwake keepAwake)
    {
        ArgumentNullException.ThrowIfNull(runners);
        _runners = [.. runners];
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _keepAwake = keepAwake ?? throw new ArgumentNullException(nameof(keepAwake));
    }

    /// <summary>Added jobs wait for <see cref="Start"/> (decision M5-9).</summary>
    public RenderQueueState State { get; } = new() { WaitsForStart = true };

    /// <summary>Frozen while the queue is paused: the running job's process is suspended.</summary>
    public PauseGate PauseGate { get; } = new();

    /// <summary>A job ended (done, failed, cancelled, skipped): the finished entry and what the runner reported.</summary>
    public event Action<QueueEntry, JobRunResult>? JobEnded;

    /// <summary>The queue became idle after a run: for the completion sound.</summary>
    public event Action<QueueOutcome>? QueueEnded;

    public IReadOnlyList<long> Add(IEnumerable<IRenderJob> jobs)
    {
        var ids = State.Add(jobs);
        Pump();
        return ids;
    }

    /// <summary>Starts the queued jobs, or resumes a paused queue.</summary>
    public void Start()
    {
        if (State.Start())
        {
            PauseGate.Set(false);
        }

        Pump();
    }

    /// <summary>Freezes the running job where it is and starts no other until <see cref="Start"/>.</summary>
    public void Pause()
    {
        if (State.Pause())
        {
            PauseGate.Set(true);
        }

        AfterChange();
    }

    public int ParallelJobs
    {
        get => State.ParallelJobs;
        set
        {
            State.ParallelJobs = value;
            Pump();
        }
    }

    public void Cancel(long id)
    {
        // Under the pump lock: a job marked running by Pump always has its token registered before a cancel can look for it.
        lock (_pumpGate)
        {
            if (State.Cancel(id, _clock.Now) && _running.TryGetValue(id, out var cts))
            {
                TryCancel(cts);
            }
        }

        AfterChange();
    }

    public void CancelAll()
    {
        lock (_pumpGate)
        {
            foreach (var id in State.CancelAll(_clock.Now))
            {
                if (_running.TryGetValue(id, out var cts))
                {
                    TryCancel(cts);
                }
            }
        }

        AfterChange();
    }

    public bool Remove(IEnumerable<long> ids)
    {
        var removed = State.Remove(ids);
        AfterChange();
        return removed;
    }

    /// <summary>Completes when no job is running (tests, app exit).</summary>
    public async Task WhenIdleAsync(TimeSpan limit)
    {
        var deadline = DateTime.UtcNow + limit;
        while (!_tasks.IsEmpty && DateTime.UtcNow < deadline)
        {
            var pending = _tasks.Values.ToArray();
            try
            {
                await Task.WhenAll(pending).WaitAsync(deadline - DateTime.UtcNow).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                return;
            }
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        CancelAll();
        _keepAwake.SetActive(false);
    }

    private void Pump()
    {
        lock (_pumpGate)
        {
            if (Volatile.Read(ref _disposed) != 0)
            {
                return;
            }

            foreach (var entry in State.StartNext(_clock.Now))
            {
                var cts = new CancellationTokenSource();
                _running[entry.Id] = cts;
                _tasks[entry.Id] = Task.Run(() => RunAsync(entry, cts.Token));
            }
        }

        AfterChange();
    }

    private async Task RunAsync(QueueEntry entry, CancellationToken cancellationToken)
    {
        JobRunResult result;
        try
        {
            var runner = _runners.FirstOrDefault(r => r.CanRun(entry.Job));
            result = runner is null
                ? new JobRunResult(JobStatus.Failed, "No runner for this kind of job.", null, default)
                : await runner.RunAsync(
                    entry.Job,
                    (fraction, speed) => State.ReportProgress(entry.Id, fraction, speed),
                    path => State.Snapshot().Any(e => e.Id != entry.Id && !e.IsFinished
                        && (Core.Paths.PathKey.AreEqual(e.Job.OutputPath, path) || e.Job.InputPaths.Any(i => Core.Paths.PathKey.AreEqual(i, path)))),
                    PauseGate,
                    cancellationToken).ConfigureAwait(false);
        }
        catch (Exception ex)
        {
            _log.Error("A job of the Render Queue failed unexpectedly", ex);
            result = new JobRunResult(JobStatus.Failed, "Unexpected error: " + ex.Message, null, default);
        }

        State.Complete(entry.Id, result.Status, result.Message, _clock.Now, result.OutputPath);
        if (_running.TryRemove(entry.Id, out var cts))
        {
            cts.Dispose();
        }

        var finished = State.Snapshot().FirstOrDefault(e => e.Id == entry.Id) ?? entry with { Status = result.Status };
        Raise(() => JobEnded?.Invoke(finished, result));
        _tasks.TryRemove(entry.Id, out _);
        Pump();
    }

    private void AfterChange()
    {
        // A queue that finished is no longer paused: nothing stays frozen
        PauseGate.Set(State.IsPaused);
        _keepAwake.SetActive(State.IsStarted && !State.IsPaused);
        if (State.TakeOutcome() is { } outcome)
        {
            Raise(() => QueueEnded?.Invoke(outcome));
        }
    }

    private void Raise(Action action)
    {
        try
        {
            action();
        }
        catch (Exception ex)
        {
            _log.Error("A Render Queue listener failed", ex);
        }
    }

    private static void TryCancel(CancellationTokenSource cts)
    {
        try
        {
            cts.Cancel();
        }
        catch (ObjectDisposedException)
        {
            // The job has just ended.
        }
    }
}
