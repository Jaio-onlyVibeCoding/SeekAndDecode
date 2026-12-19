using System.Diagnostics;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>
/// A Timecoder job (spec/58): checks the folder, write permission and free space like a conversion, streams the LTC into a temporary
/// <c>.part</c> file in chunks (memory stays the same for any length), checks the size and only then gives the file its name.
/// Pause holds it between chunks; a cancel deletes only the temporary file it created. Never throws.
/// </summary>
public sealed class LtcJobRunner : IJobRunner
{
    /// <summary>Samples per channel rendered and written at a time.</summary>
    public const int ChunkSamples = 1 << 16;

    private static readonly TimeSpan ProgressInterval = TimeSpan.FromMilliseconds(100);

    private readonly IFileSystem _files;
    private readonly IDiskSpace _disk;
    private readonly IAppLog _log;
    private readonly IClock _clock;
    private readonly JobOutput _output;
    private readonly long _rf64Above;

    /// <summary>
    /// <paramref name="rf64Above"/> is the RIFF size above which RF64 is written: the 32-bit limit, smaller in tests (spec/58);
    /// <paramref name="clock"/> dates the bext chunk.
    /// </summary>
    public LtcJobRunner(IFileSystem files, IDiskSpace disk, PartialOutputJournal journal, IAppLog log, IClock clock, Func<bool>? allowOverwrite = null,
        long rf64Above = uint.MaxValue)
    {
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _disk = disk ?? throw new ArgumentNullException(nameof(disk));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _output = new JobOutput(files, journal, log, allowOverwrite ?? (() => true));
        _rf64Above = rf64Above;
    }

    public bool CanRun(IRenderJob job) => job is TimecodeJob;

    public async Task<JobRunResult> RunAsync(IRenderJob job, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onProgress);
        ArgumentNullException.ThrowIfNull(isReserved);
        ArgumentNullException.ThrowIfNull(pause);
        if (job is not TimecodeJob timecode)
        {
            return Failed("This job is not a timecode job.");
        }

        string? temporary = null;
        try
        {
            return await RunCoreAsync(timecode, onProgress, isReserved, pause, t => temporary = t, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            _log.Info($"Timecode cancelled: {timecode.OutputPath}");
            return new JobRunResult(JobStatus.Cancelled, "Cancelled", null, default);
        }
        catch (IOException ex)
        {
            _log.Warn($"Timecode {timecode.OutputPath} could not be written: {ex.Message}");
            return Failed("Writing failed: " + ex.Message);
        }
        catch (UnauthorizedAccessException ex)
        {
            _log.Warn($"Timecode {timecode.OutputPath} could not be written: {ex.Message}");
            return Failed(ProtectedFolders.DeniedMessage(Path.GetDirectoryName(timecode.OutputPath) ?? "", "Writing was refused: " + ex.Message));
        }
        catch (Exception ex)
        {
            // Never let a job crash the app (spec/70).
            _log.Error($"Timecode {timecode.OutputPath} failed unexpectedly", ex);
            return Failed("Unexpected error: " + ex.Message);
        }
        finally
        {
            if (temporary is not null)
            {
                await _output.DeleteTemporaryAsync(temporary).ConfigureAwait(false);
            }
        }
    }

    private async Task<JobRunResult> RunCoreAsync(TimecodeJob job, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause,
        Action<string?> trackTemporary, CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(job.OutputPath) ?? "";
        if (!await Task.Run(() => _files.DirectoryExists(folder), cancellationToken).ConfigureAwait(false))
        {
            return Failed($"The output folder {folder} does not exist or cannot be reached.");
        }

        if (!await Task.Run(() => _output.CanWrite(folder), cancellationToken).ConfigureAwait(false))
        {
            return Failed(ProtectedFolders.DeniedMessage(folder, $"The output folder {folder} cannot be written to."));
        }

        var layout = job.Layout(_rf64Above);
        var noRoom = OutputSizeEstimate.CheckFreeSpace(layout.TotalBytes, await Task.Run(() => _disk.FreeBytes(folder), cancellationToken).ConfigureAwait(false), folder);
        if (noRoom is not null)
        {
            return Failed(noRoom);
        }

        var temporary = _output.ReserveTemporary(job.OutputPath, isReserved);
        trackTemporary(temporary);
        var rate = LtcRateInfo.Of(job.FrameRate);
        _log.Info($"Timecode {rate.Label} from {rate.LabelOf(job.StartFrame).Format(rate)}, {job.FrameCount} frames, {job.Format.SampleRate} Hz {job.Format.BitDepth} bit "
            + $"{job.Format.Channels} ch, {job.LevelDbfs} dBFS{(layout.IsRf64 ? ", RF64" : "")}: {job.OutputPath}");

        using (var running = new ManualResetEventSlim(true))
        using (pause.Register(paused =>
        {
            if (paused)
            {
                running.Reset();
            }
            else
            {
                running.Set();
            }
        }))
        {
            await Task.Run(() => Write(job, layout, temporary, onProgress, running, cancellationToken), cancellationToken).ConfigureAwait(false);
        }

        var size = await Task.Run(() => _files.FileExists(temporary) ? _files.GetFileSize(temporary) : -1, cancellationToken).ConfigureAwait(false);
        if (size != layout.TotalBytes)
        {
            _log.Warn($"Timecode output has {size} bytes, {layout.TotalBytes} expected: {job.OutputPath}");
            return Failed($"The written file has the wrong size ({size} bytes, {layout.TotalBytes} expected).");
        }

        var notes = new List<string>();
        var final = await Task.Run(() => _output.Publish(job.OutputPath, job.MayReplaceOutput, temporary, isReserved, notes, "writing"), CancellationToken.None).ConfigureAwait(false);
        trackTemporary(null);
        _log.Info($"Timecode done: {final}");
        onProgress(1, null);
        return new JobRunResult(JobStatus.Done, null, final, new(notes));
    }

    private void Write(TimecodeJob job, BroadcastWaveLayout layout, string temporary, Action<double?, double?> onProgress, ManualResetEventSlim running,
        CancellationToken cancellationToken)
    {
        var encoder = new LtcEncoder(job.Span, job.Format.SampleRate, job.LevelDbfs, job.UserBits);
        var samples = new double[ChunkSamples];
        var bytes = new byte[ChunkSamples * job.Format.BlockAlign];
        var clock = Stopwatch.StartNew();
        var working = TimeSpan.Zero;
        var lastProgress = TimeSpan.Zero;
        using var stream = _files.Create(temporary);
        stream.Write(layout.Header(job.Bext(_clock.Now.LocalDateTime)));
        while (true)
        {
            if (!running.IsSet)
            {
                // Paused: the time waiting does not count in the speed.
                working += clock.Elapsed;
                running.Wait(cancellationToken);
                clock.Restart();
            }

            cancellationToken.ThrowIfCancellationRequested();
            var count = encoder.Render(samples);
            if (count == 0)
            {
                break;
            }

            stream.Write(bytes, 0, layout.WriteSamples(samples.AsSpan(0, count), bytes));
            var elapsed = working + clock.Elapsed;
            if (elapsed - lastProgress >= ProgressInterval)
            {
                lastProgress = elapsed;
                var done = (double)encoder.Position / encoder.TotalSamples;
                var speed = elapsed.TotalSeconds > 0 ? encoder.Position / (double)job.Format.SampleRate / elapsed.TotalSeconds : (double?)null;
                onProgress(done, speed);
            }
        }

        for (var i = 0; i < layout.PadBytes; i++)
        {
            stream.WriteByte(0);
        }

        stream.Flush();
    }

    private static JobRunResult Failed(string message) => new(JobStatus.Failed, message, null, default);
}
