using System.Collections.Concurrent;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Infrastructure.Conversion;

namespace SeekAndDecode.UI.Tests;

/// <summary>Runs Render Queue jobs without ffmpeg: each job waits until the test ends it (or it is cancelled).</summary>
internal sealed class FakeJobRunner : IJobRunner
{
    private readonly ConcurrentDictionary<string, TaskCompletionSource<JobRunResult>> _running = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Output paths of the jobs started, in order.</summary>
    public ConcurrentQueue<string> Started { get; } = new();

    public ConcurrentQueue<IRenderJob> Jobs { get; } = new();

    /// <summary>Output paths of the running jobs the queue pause has frozen.</summary>
    public ConcurrentDictionary<string, bool> Frozen { get; } = new(StringComparer.OrdinalIgnoreCase);

    public bool CanRun(IRenderJob job) => true;

    public async Task<JobRunResult> RunAsync(IRenderJob job, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(job);
        ArgumentNullException.ThrowIfNull(onProgress);
        var done = new TaskCompletionSource<JobRunResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        _running[job.OutputPath] = done;
        Jobs.Enqueue(job);
        Started.Enqueue(job.OutputPath);
        onProgress(0.25, 1.0);
        using var registration = cancellationToken.Register(() => done.TrySetResult(new JobRunResult(JobStatus.Cancelled, "Cancelled", null, default)));
        using var frozen = pause.Register(paused => Frozen[job.OutputPath] = paused);
        try
        {
            return await done.Task.ConfigureAwait(false);
        }
        finally
        {
            _running.TryRemove(job.OutputPath, out _);
        }
    }

    public bool IsRunning(string outputPath) => _running.ContainsKey(outputPath);

    /// <summary>Ends a running job well.</summary>
    public void Finish(string outputPath) =>
        End(outputPath, new JobRunResult(JobStatus.Done, null, outputPath, default));

    /// <summary>Ends a running job with an error.</summary>
    public void Fail(string outputPath, string message) =>
        End(outputPath, new JobRunResult(JobStatus.Failed, message, null, default));

    private void End(string outputPath, JobRunResult result)
    {
        // One job runs at a time: the next one starts on a background thread just after the one before ends
        TaskCompletionSource<JobRunResult>? done = null;
        for (var i = 0; i < 1000 && !_running.TryGetValue(outputPath, out done); i++)
        {
            Thread.Sleep(5);
        }

        if (done is null)
        {
            throw new InvalidOperationException("No running job writes " + outputPath);
        }

        done.TrySetResult(result);
    }
}

internal sealed class NoKeepAwake : IKeepAwake
{
    public void SetActive(bool active)
    {
    }
}

/// <summary>Records the sounds instead of playing them.</summary>
internal sealed class FakeSoundPlayer : SeekAndDecode.Infrastructure.Sound.ISoundPlayer
{
    public ConcurrentQueue<SeekAndDecode.Core.Settings.SoundRequest> Played { get; } = new();

    public void Play(SeekAndDecode.Core.Settings.SoundRequest request) => Played.Enqueue(request);
}
