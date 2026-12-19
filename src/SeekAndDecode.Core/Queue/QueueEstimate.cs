using System.Globalization;

namespace SeekAndDecode.Core.Queue;

/// <summary>The numbers of the queue's header bar: counts, overall progress and time left (spec/20, spec/60).</summary>
public sealed record QueueSummary(int Running, int Queued, int Done, int Failed, double? OverallFraction, double? SecondsLeft)
{
    /// <summary>"2 running, 5 queued - 43% - ~12 min left"; "3 done, 1 failed" once idle; "Empty" with no jobs.</summary>
    public string Text
    {
        get
        {
            if (Running == 0 && Queued == 0)
            {
                var finished = new List<string>();
                if (Done > 0)
                {
                    finished.Add(string.Create(CultureInfo.InvariantCulture, $"{Done} done"));
                }

                if (Failed > 0)
                {
                    finished.Add(string.Create(CultureInfo.InvariantCulture, $"{Failed} failed"));
                }

                return finished.Count == 0 ? "Empty" : string.Join(", ", finished);
            }

            var parts = new List<string> { string.Create(CultureInfo.InvariantCulture, $"{Running} running, {Queued} queued") };
            if (OverallFraction is { } fraction)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{Math.Floor(fraction * 100):0}%"));
            }

            if (SecondsLeft is { } seconds)
            {
                parts.Add(QueueEstimate.FormatLeft(seconds));
            }

            return string.Join(" - ", parts);
        }
    }
}

/// <summary>Estimated time left with parallel jobs: the jobs are dealt to the free slots in queue order, like the scheduler does.</summary>
public static class QueueEstimate
{
    /// <summary>A running job's progress is trusted for its time left only after this share.</summary>
    public const double MinFractionForEstimate = 0.01;

    /// <summary>
    /// Seconds until the last job ends: the running jobs' remaining times occupy the slots, each queued job takes the slot that frees first.
    /// </summary>
    public static double Overall(IReadOnlyList<double> runningRemaining, IReadOnlyList<double> queuedDurations, int parallelJobs)
    {
        ArgumentNullException.ThrowIfNull(runningRemaining);
        ArgumentNullException.ThrowIfNull(queuedDurations);
        var slots = Math.Max(1, parallelJobs);
        var ends = new List<double>(runningRemaining.Select(r => Math.Max(0, r)));
        while (ends.Count < slots)
        {
            ends.Add(0);
        }

        // More jobs running than slots (the setting was lowered while they run): the extra ones end first, then the slots shrink.
        var free = new PriorityQueue<double, double>();
        foreach (var end in ends.OrderBy(e => e).Skip(Math.Max(0, ends.Count - slots)))
        {
            free.Enqueue(end, end);
        }

        var last = ends.Count == 0 ? 0 : ends.Max();
        foreach (var duration in queuedDurations)
        {
            var start = free.Dequeue();
            var end = start + Math.Max(0, duration);
            last = Math.Max(last, end);
            free.Enqueue(end, end);
        }

        return last;
    }

    /// <summary>Time left of a running job from its progress and the time it has run; null below 1%.</summary>
    public static double? RunningRemaining(double? fraction, TimeSpan elapsed)
    {
        if (fraction is not { } f || f < MinFractionForEstimate || elapsed <= TimeSpan.Zero)
        {
            return null;
        }

        return f >= 1 ? 0 : elapsed.TotalSeconds * (1 - f) / f;
    }

    /// <summary>
    /// The summary of the current run (jobs added since the queue was last idle). Queued jobs are estimated with the work rate measured on
    /// the jobs of this queue (media seconds per second); a job without known work counts as the average wall time of the finished ones.
    /// Null time left until something has been measured.
    /// </summary>
    public static QueueSummary Summarize(IReadOnlyList<QueueEntry> entries, long runStartId, int parallelJobs, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(entries);
        var run = entries.Where(e => e.Id >= runStartId || !e.IsFinished).ToList();
        var running = run.Where(e => e.Status == JobStatus.Running).ToList();
        var queued = run.Where(e => e.Status == JobStatus.Queued).ToList();
        var counted = run.Where(e => e.Status is not (JobStatus.Cancelled or JobStatus.Skipped)).ToList();

        double? overall = null;
        if (counted.Count > 0)
        {
            var total = counted.Sum(Weight);
            var doneWork = counted.Sum(e => Weight(e) * (e.Status is JobStatus.Done or JobStatus.Failed ? 1 : e.Status == JobStatus.Running ? e.Progress ?? 0 : 0));
            overall = total > 0 ? doneWork / total : null;
        }

        double measuredWork = 0, measuredWall = 0, finishedWall = 0;
        var finishedCount = 0;
        foreach (var e in entries.Where(e => e.StartedAt is not null))
        {
            var wall = ((e.EndedAt ?? now) - e.StartedAt!.Value).TotalSeconds;
            if (wall <= 0)
            {
                continue;
            }

            if (e.Status == JobStatus.Done)
            {
                finishedWall += wall;
                finishedCount++;
                if (e.Job.WorkSeconds is { } work)
                {
                    measuredWork += work;
                    measuredWall += wall;
                }
            }
            else if (e.Status == JobStatus.Running && e.Job.WorkSeconds is { } runningWork && e.Progress is >= MinFractionForEstimate)
            {
                measuredWork += runningWork * e.Progress.Value;
                measuredWall += wall;
            }
        }

        double? rate = measuredWall > 0 && measuredWork > 0 ? measuredWork / measuredWall : null;
        double? unitWall = finishedCount > 0 ? finishedWall / finishedCount : null;

        var runningLeft = new List<double>();
        foreach (var e in running)
        {
            var left = RunningRemaining(e.Progress, now - (e.StartedAt ?? now))
                ?? (e.Job.WorkSeconds is { } work && rate is { } r ? work / r : null);
            if (left is null)
            {
                return new QueueSummary(running.Count, queued.Count, Count(run, JobStatus.Done), Count(run, JobStatus.Failed), overall, null);
            }

            runningLeft.Add(left.Value);
        }

        var queuedTimes = new List<double>();
        foreach (var e in queued)
        {
            double? time = e.Job.WorkSeconds is { } work ? (rate is { } r ? work / r : null) : unitWall;
            if (time is null)
            {
                return new QueueSummary(running.Count, queued.Count, Count(run, JobStatus.Done), Count(run, JobStatus.Failed), overall, null);
            }

            queuedTimes.Add(time.Value);
        }

        double? secondsLeft = running.Count + queued.Count == 0 ? null : Overall(runningLeft, queuedTimes, parallelJobs);
        return new QueueSummary(running.Count, queued.Count, Count(run, JobStatus.Done), Count(run, JobStatus.Failed), overall, secondsLeft);
    }

    /// <summary>"~45 s left", "~12 min left", "~1 h 05 min left".</summary>
    public static string FormatLeft(double seconds)
    {
        var s = Math.Max(0, seconds);
        if (s < 60)
        {
            return string.Create(CultureInfo.InvariantCulture, $"~{Math.Max(1, Math.Ceiling(s)):0} s left");
        }

        var minutes = (long)Math.Ceiling(s / 60);
        return minutes < 60
            ? string.Create(CultureInfo.InvariantCulture, $"~{minutes} min left")
            : string.Create(CultureInfo.InvariantCulture, $"~{minutes / 60} h {minutes % 60:00} min left");
    }

    private static double Weight(QueueEntry e) => e.Job.WorkSeconds is > 0 ? e.Job.WorkSeconds.Value : 1;

    private static int Count(IEnumerable<QueueEntry> entries, JobStatus status) => entries.Count(e => e.Status == status);
}
