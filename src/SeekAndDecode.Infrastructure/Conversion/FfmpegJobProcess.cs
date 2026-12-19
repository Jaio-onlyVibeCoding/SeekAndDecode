using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>How an ffmpeg run of a job ended: the exit code (null when it could not be read) and the last stderr lines.</summary>
internal sealed record FfmpegRunOutcome(int? ExitCode, IReadOnlyList<string> LastLines, string? StartError)
{
    public bool Started => StartError is null;
}

/// <summary>
/// One ffmpeg process of a queue job (conversion, slideshow): stderr kept (last lines), progress read from stdout on its own task, the queue
/// pause freezes the process, a cancel ends it and waits for it before the caller deletes its file. Throws only OperationCanceledException.
/// </summary>
internal static class FfmpegJobProcess
{
    private const int KeptErrorLines = 40;
    private static readonly TimeSpan ExitWait = TimeSpan.FromMinutes(3);

    public static async Task<FfmpegRunOutcome> RunAsync(string ffmpeg, FfmpegCommand command, Action<double?, double?> onProgress, PauseGate pause, IAppLog log, string what, string outputPath,
        CancellationToken cancellationToken)
    {
        var errors = new Queue<string>();
        var process = StreamingProcess.TryStart(ffmpeg, [.. command.Arguments], line =>
        {
            lock (errors)
            {
                errors.Enqueue(line);
                while (errors.Count > KeptErrorLines)
                {
                    errors.Dequeue();
                }
            }
        }, out var startError);
        if (process is null)
        {
            return new FfmpegRunOutcome(null, [], startError ?? "unknown error");
        }

        int? exitCode;
        using (process)
        {
            // Pause freezes ffmpeg where it is and Resume thaws it; a cancel ends it frozen or not.
            using var frozen = pause.Register(paused => process.SetSuspended(paused));
            // The progress is read on its own task, so a slow progress listener or a blocked pipe never delays a cancel.
            var parser = new FfmpegProgressParser();
            var reading = Task.Run(async () =>
            {
                await foreach (var line in process.ReadLinesAsync(CancellationToken.None).ConfigureAwait(false))
                {
                    if (parser.Feed(line) is { } snapshot && !cancellationToken.IsCancellationRequested)
                    {
                        onProgress(snapshot.Fraction(command.DurationSeconds, command.FrameCount), snapshot.Speed);
                    }
                }
            }, CancellationToken.None);
            try
            {
                await reading.WaitAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                // End the process and wait for it (a read from a slow share can keep it alive) before its file is deleted.
                process.Dispose();
                var waited = System.Diagnostics.Stopwatch.StartNew();
                var code = await process.WaitForExitAsync(ExitWait).ConfigureAwait(false);
                log.Info($"{what} cancelled (ffmpeg {(code is null ? "still running" : "ended")} after {waited.ElapsedMilliseconds} ms): {outputPath}");
                throw;
            }

            try
            {
                await process.ErrorClosed.WaitAsync(ExitWait, CancellationToken.None).ConfigureAwait(false);
            }
            catch (TimeoutException)
            {
                // stderr still open after stdout closed: the exit code decides.
            }

            exitCode = await process.WaitForExitAsync(ExitWait).ConfigureAwait(false);
        }

        lock (errors)
        {
            return new FfmpegRunOutcome(exitCode, [.. errors], null);
        }
    }
}
