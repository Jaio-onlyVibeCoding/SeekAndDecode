using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Queue;

public enum JobStatus
{
    Queued,
    Running,
    Done,
    Failed,
    Skipped,
    Cancelled,
}

/// <summary>What the whole queue ended with, for the completion sound (spec/60): nothing when only cancelled.</summary>
public enum QueueOutcome
{
    None,
    Success,
    Failed,
}

public enum QueueMove
{
    Up,
    Down,
    Top,
    Bottom,
}

/// <summary>A job in the queue as the panel shows it. Immutable: the queue replaces it on every change.</summary>
public sealed record QueueEntry(
    long Id,
    IRenderJob Job,
    JobStatus Status,
    double? Progress = null,
    double? Speed = null,
    DateTimeOffset? StartedAt = null,
    DateTimeOffset? EndedAt = null,
    string? Message = null,
    bool CancelRequested = false,
    string? OutputPath = null)
{
    /// <summary>Only queued jobs can be moved or removed (spec/60 "Queue ordering").</summary>
    public bool IsLocked => Status != JobStatus.Queued;

    public bool IsFinished => Status is JobStatus.Done or JobStatus.Failed or JobStatus.Skipped or JobStatus.Cancelled;
}

/// <summary>
/// The state of the shared Render Queue (spec/60): order, parallel jobs, reorder rules, cancel and the outcome of a run. Thread-safe; the UI reads
/// <see cref="Snapshot"/> when <see cref="Version"/> changes. No clock and no I/O: times come from the caller.
/// The list is always the locked jobs (running and finished, in the order they started) followed by the queued ones, so a queued job
/// can never be above a running one, and the scheduler takes the first queued job of the current order.
/// </summary>
public sealed class RenderQueueState
{
    public const int MinParallelJobs = 1;
    public const int MaxParallelJobs = 4;

    private readonly Lock _gate = new();
    private readonly List<QueueEntry> _entries = [];
    private long _nextId = 1;
    private long _version;
    private int _parallelJobs = MinParallelJobs;
    private long _runStartId = 1;
    private QueueOutcome? _pendingOutcome;
    private bool _started;
    private bool _paused;

    /// <summary>Changes on every change of the queue.</summary>
    public long Version
    {
        get
        {
            lock (_gate)
            {
                return _version;
            }
        }
    }

    /// <summary>
    /// With it (the app), added jobs wait for <see cref="Start"/>; once started, jobs added while it runs join it, and it stops waiting again when
    /// every job has finished (decision M5-9). Without it every added job is ready at once.
    /// </summary>
    public bool WaitsForStart { get; init; }

    /// <summary>The queue was started and has not finished yet (paused or not).</summary>
    public bool IsStarted
    {
        get
        {
            lock (_gate)
            {
                return _started;
            }
        }
    }

    /// <summary>Paused: no job starts, and the running one is frozen by the caller.</summary>
    public bool IsPaused
    {
        get
        {
            lock (_gate)
            {
                return _paused;
            }
        }
    }

    /// <summary>Starts (or resumes) the queue. False when there is nothing to run.</summary>
    public bool Start()
    {
        lock (_gate)
        {
            if (!_entries.Any(e => !e.IsFinished))
            {
                return false;
            }

            _started = true;
            _paused = false;
            _version++;
            return true;
        }
    }

    /// <summary>Pauses a started queue. False when it is not running.</summary>
    public bool Pause()
    {
        lock (_gate)
        {
            if (!_started || _paused)
            {
                return false;
            }

            _paused = true;
            _version++;
            return true;
        }
    }

    /// <summary>1..4; a change affects only jobs not started yet.</summary>
    public int ParallelJobs
    {
        get
        {
            lock (_gate)
            {
                return _parallelJobs;
            }
        }

        set
        {
            lock (_gate)
            {
                _parallelJobs = Math.Clamp(value, MinParallelJobs, MaxParallelJobs);
                _version++;
            }
        }
    }

    /// <summary>The first job of the current run (the jobs added since the queue was last idle).</summary>
    public long RunStartId
    {
        get
        {
            lock (_gate)
            {
                return _runStartId;
            }
        }
    }

    public IReadOnlyList<QueueEntry> Snapshot()
    {
        lock (_gate)
        {
            return [.. _entries];
        }
    }

    /// <summary>Jobs are running or waiting.</summary>
    public bool IsActive
    {
        get
        {
            lock (_gate)
            {
                return _entries.Any(e => !e.IsFinished);
            }
        }
    }

    /// <summary>Appends jobs at the end of the queued jobs; returns their ids.</summary>
    public IReadOnlyList<long> Add(IEnumerable<IRenderJob> jobs)
    {
        ArgumentNullException.ThrowIfNull(jobs);
        lock (_gate)
        {
            if (!_entries.Any(e => !e.IsFinished))
            {
                _runStartId = _nextId;
            }

            var ids = new List<long>();
            foreach (var job in jobs)
            {
                var entry = new QueueEntry(_nextId++, job, JobStatus.Queued);
                _entries.Add(entry);
                ids.Add(entry.Id);
            }

            if (ids.Count > 0)
            {
                _pendingOutcome = null;
                _version++;
            }

            return ids;
        }
    }

    /// <summary>Marks as running and returns the next queued jobs while fewer than <see cref="ParallelJobs"/> run.</summary>
    public IReadOnlyList<QueueEntry> StartNext(DateTimeOffset now)
    {
        lock (_gate)
        {
            var started = new List<QueueEntry>();
            if (WaitsForStart && (!_started || _paused))
            {
                return started;
            }

            while (_entries.Count(e => e.Status == JobStatus.Running) < _parallelJobs)
            {
                var index = _entries.FindIndex(e => e.Status == JobStatus.Queued);
                if (index < 0)
                {
                    break;
                }

                var entry = _entries[index] with { Status = JobStatus.Running, StartedAt = now, Progress = 0 };
                _entries[index] = entry;
                started.Add(entry);
            }

            if (started.Count > 0)
            {
                _version++;
            }

            return started;
        }
    }

    public void ReportProgress(long id, double? fraction, double? speed)
    {
        lock (_gate)
        {
            var index = _entries.FindIndex(e => e.Id == id);
            if (index >= 0 && _entries[index].Status == JobStatus.Running)
            {
                _entries[index] = _entries[index] with { Progress = fraction is { } f ? Math.Clamp(f, 0, 1) : _entries[index].Progress, Speed = speed };
                _version++;
            }
        }
    }

    /// <summary>A running job ended. A job asked to cancel ends as cancelled, unless it reports Done: its output is then on disk, so the row, the converted row and the sound must agree.</summary>
    public void Complete(long id, JobStatus status, string? message, DateTimeOffset now, string? outputPath = null)
    {
        if (status is JobStatus.Queued or JobStatus.Running)
        {
            throw new ArgumentOutOfRangeException(nameof(status), status, "A job ends as done, failed, skipped or cancelled");
        }

        lock (_gate)
        {
            var index = _entries.FindIndex(e => e.Id == id);
            if (index < 0 || _entries[index].Status != JobStatus.Running)
            {
                return;
            }

            var entry = _entries[index];
            var final = entry.CancelRequested && status != JobStatus.Done ? JobStatus.Cancelled : status;
            _entries[index] = entry with { Status = final, EndedAt = now, Message = message, Progress = final == JobStatus.Done ? 1 : entry.Progress, OutputPath = final == JobStatus.Done ? outputPath : null };
            _version++;
            CheckIdle();
        }
    }

    /// <summary>
    /// Cancels one job: a queued one at once (it moves up with the locked jobs), a running one is marked and the caller stops its process.
    /// Returns true when a running process must be stopped.
    /// </summary>
    public bool Cancel(long id, DateTimeOffset now)
    {
        lock (_gate)
        {
            var result = CancelLocked(id, now);
            CheckIdle();
            return result;
        }
    }

    /// <summary>Cancels every queued and running job; returns the running ones whose process must be stopped.</summary>
    public IReadOnlyList<long> CancelAll(DateTimeOffset now)
    {
        lock (_gate)
        {
            var running = new List<long>();
            foreach (var id in _entries.Where(e => !e.IsFinished).Select(e => e.Id).ToList())
            {
                if (CancelLocked(id, now))
                {
                    running.Add(id);
                }
            }

            CheckIdle();
            return running;
        }
    }

    /// <summary>Removes queued jobs (nothing on disk is touched). Locked jobs are left alone.</summary>
    public bool Remove(IEnumerable<long> ids)
    {
        ArgumentNullException.ThrowIfNull(ids);
        lock (_gate)
        {
            var set = ids.ToHashSet();
            var removed = _entries.RemoveAll(e => set.Contains(e.Id) && e.Status == JobStatus.Queued);
            if (removed > 0)
            {
                _version++;
                CheckIdle();
            }

            return removed > 0;
        }
    }

    /// <summary>Removes finished jobs from the list (the files stay).</summary>
    public bool ClearFinished()
    {
        lock (_gate)
        {
            var removed = _entries.RemoveAll(e => e.IsFinished);
            if (removed > 0)
            {
                _version++;
            }

            return removed > 0;
        }
    }

    /// <summary>Moves the queued jobs among <paramref name="ids"/> together; locked ones are ignored. Returns whether the order changed.</summary>
    public bool Move(IReadOnlyCollection<long> ids, QueueMove move)
    {
        ArgumentNullException.ThrowIfNull(ids);
        lock (_gate)
        {
            var first = FirstQueuedIndex();
            var queued = _entries.Skip(first).ToList();
            var selected = ids.ToHashSet();
            List<QueueEntry> reordered = move switch
            {
                QueueMove.Top => [.. queued.Where(e => selected.Contains(e.Id)), .. queued.Where(e => !selected.Contains(e.Id))],
                QueueMove.Bottom => [.. queued.Where(e => !selected.Contains(e.Id)), .. queued.Where(e => selected.Contains(e.Id))],
                QueueMove.Up => Step(queued, selected),
                _ => Step([.. Enumerable.Reverse(queued)], selected).AsEnumerable().Reverse().ToList(),
            };
            return Replace(first, queued, reordered);
        }
    }

    /// <summary>
    /// Drag and drop: puts the selected queued jobs before the job at <paramref name="insertIndex"/> of the whole list (the list's
    /// length = at the end). An index above the queued jobs means the first queued place.
    /// </summary>
    public bool MoveTo(IReadOnlyCollection<long> ids, int insertIndex)
    {
        ArgumentNullException.ThrowIfNull(ids);
        lock (_gate)
        {
            var first = FirstQueuedIndex();
            var queued = _entries.Skip(first).ToList();
            var selected = ids.ToHashSet();
            var moving = queued.Where(e => selected.Contains(e.Id)).ToList();
            if (moving.Count == 0)
            {
                return false;
            }

            var target = Math.Clamp(insertIndex, first, _entries.Count) - first;
            var before = queued.Take(target).Count(e => selected.Contains(e.Id));
            var rest = queued.Where(e => !selected.Contains(e.Id)).ToList();
            rest.InsertRange(target - before, moving);
            return Replace(first, queued, rest);
        }
    }

    /// <summary>The queue's outcome once it has become idle (each outcome is taken once). Null while running or already taken.</summary>
    public QueueOutcome? TakeOutcome()
    {
        lock (_gate)
        {
            var outcome = _pendingOutcome;
            _pendingOutcome = null;
            return outcome;
        }
    }

    /// <summary>
    /// The path is read or written by a job still waiting or running: such a file must not be overwritten, and no other output may take
    /// its name (spec/60 conflicts).
    /// </summary>
    public bool IsInUse(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        lock (_gate)
        {
            return _entries.Where(e => !e.IsFinished)
                .Any(e => PathKey.AreEqual(e.Job.OutputPath, path) || e.Job.InputPaths.Any(i => PathKey.AreEqual(i, path)));
        }
    }

    private bool CancelLocked(long id, DateTimeOffset now)
    {
        var index = _entries.FindIndex(e => e.Id == id);
        if (index < 0)
        {
            return false;
        }

        var entry = _entries[index];
        if (entry.Status == JobStatus.Running)
        {
            if (!entry.CancelRequested)
            {
                _entries[index] = entry with { CancelRequested = true };
                _version++;
            }

            return true;
        }

        if (entry.Status == JobStatus.Queued)
        {
            _entries.RemoveAt(index);
            _entries.Insert(FirstQueuedIndex(), entry with { Status = JobStatus.Cancelled, EndedAt = now });
            _version++;
        }

        return false;
    }

    private void CheckIdle()
    {
        if (_entries.Any(e => !e.IsFinished))
        {
            return;
        }

        _started = false;
        _paused = false;

        var run = _entries.Where(e => e.Id >= _runStartId).ToList();
        if (run.Count == 0)
        {
            return;
        }

        _pendingOutcome = run.Any(e => e.Status == JobStatus.Failed) ? QueueOutcome.Failed
            : run.Any(e => e.Status == JobStatus.Done) ? QueueOutcome.Success
            : QueueOutcome.None;
        _runStartId = _nextId;
    }

    private int FirstQueuedIndex()
    {
        var index = _entries.FindIndex(e => e.Status == JobStatus.Queued);
        return index < 0 ? _entries.Count : index;
    }

    private static List<QueueEntry> Step(List<QueueEntry> queued, HashSet<long> selected)
    {
        var list = queued.ToList();
        for (var i = 1; i < list.Count; i++)
        {
            if (selected.Contains(list[i].Id) && !selected.Contains(list[i - 1].Id))
            {
                (list[i - 1], list[i]) = (list[i], list[i - 1]);
            }
        }

        return list;
    }

    private bool Replace(int first, List<QueueEntry> before, List<QueueEntry> after)
    {
        if (before.Select(e => e.Id).SequenceEqual(after.Select(e => e.Id)))
        {
            return false;
        }

        _entries.RemoveRange(first, before.Count);
        _entries.AddRange(after);
        _version++;
        return true;
    }
}
