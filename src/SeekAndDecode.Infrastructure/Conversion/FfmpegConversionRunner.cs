using System.Globalization;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>How a job ended. <see cref="OutputPath"/> is the file written (its name may differ from the planned one after a late conflict).</summary>
public sealed record JobRunResult(JobStatus Status, string? Message, string? OutputPath, EquatableArray<string> Notes);

/// <summary>Runs the jobs of one kind (spec/60 "Shared queue"); independent of the function being run (spec/65 rule 8).</summary>
public interface IJobRunner
{
    bool CanRun(IRenderJob job);

    /// <param name="job">The job to run.</param>
    /// <param name="onProgress">Fraction 0..1 (or null) and speed, from a background thread.</param>
    /// <param name="isReserved">A path another job of the queue reads or writes: never taken as an output name.</param>
    /// <param name="pause">The queue pause: the job freezes its process while paused (decision M5-9).</param>
    /// <param name="cancellationToken">Cancels the job: its process ends and its temporary file is deleted.</param>
    Task<JobRunResult> RunAsync(IRenderJob job, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause, CancellationToken cancellationToken);
}

/// <summary>
/// A conversion with ffmpeg (spec/60, spec/70): checks the source, the folder, write permission and free space; writes to a temporary
/// <c>.part</c> name next to the output, reading stdout (progress) and stderr continuously; on success verifies the file (not empty, can be
/// analysed) and only then gives it its name. On failure or cancel it deletes only the temporary file it created. Never throws.
/// </summary>
public sealed class FfmpegConversionRunner : IJobRunner
{
    private static readonly TimeSpan VerifyTimeout = TimeSpan.FromSeconds(60);

    private readonly Func<CancellationToken, Task<ToolPaths?>> _tools;
    private readonly IFileSystem _files;
    private readonly IDiskSpace _disk;
    private readonly IMediaProber _verifier;
    private readonly IAppLog _log;
    private readonly Func<bool> _allowOverwrite;
    private readonly JobOutput _output;

    public FfmpegConversionRunner(Func<CancellationToken, Task<ToolPaths?>> tools, IFileSystem files, IDiskSpace disk, IMediaProber verifier, PartialOutputJournal journal, IAppLog log,
        Func<bool>? allowOverwrite = null)
    {
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _disk = disk ?? throw new ArgumentNullException(nameof(disk));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _allowOverwrite = allowOverwrite ?? (() => true);
        _output = new JobOutput(files, journal, log, _allowOverwrite);
    }

    public bool CanRun(IRenderJob job) => job is ConversionJob;

    public async Task<JobRunResult> RunAsync(IRenderJob job, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onProgress);
        ArgumentNullException.ThrowIfNull(isReserved);
        ArgumentNullException.ThrowIfNull(pause);
        if (job is not ConversionJob conversion)
        {
            return Failed("This job is not a conversion.");
        }

        string? temporary = null;
        try
        {
            return await RunCoreAsync(conversion, onProgress, isReserved, pause, t => temporary = t, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new JobRunResult(JobStatus.Cancelled, "Cancelled", null, default);
        }
        catch (Exception ex)
        {
            // Never let a job crash the app (spec/70).
            _log.Error($"Conversion of {(conversion.Sources.Count > 0 ? conversion.Sources[0].Path : "?")} failed unexpectedly", ex);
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

    private async Task<JobRunResult> RunCoreAsync(ConversionJob job, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause, Action<string?> trackTemporary, CancellationToken cancellationToken)
    {
        var source = job.Sources[0].Path;
        var folder = Path.GetDirectoryName(job.OutputPath) ?? "";
        var function = ConversionCatalog.Find(job.FunctionId);
        if (function is null)
        {
            return Failed($"Unknown conversion \"{job.FunctionId}\".");
        }

        var tools = await _tools(cancellationToken).ConfigureAwait(false);
        if (tools is null)
        {
            return Failed("ffmpeg is not available: see Help > Diagnostics.");
        }

        if (!await Task.Run(() => _files.FileExists(source), cancellationToken).ConfigureAwait(false))
        {
            return Failed("The source file is no longer there.");
        }

        if (!await Task.Run(() => _files.DirectoryExists(folder), cancellationToken).ConfigureAwait(false))
        {
            return Failed($"The output folder {folder} does not exist or cannot be reached.");
        }

        if (!await Task.Run(() => _output.CanWrite(folder), cancellationToken).ConfigureAwait(false))
        {
            return Failed(SeekAndDecode.Infrastructure.IO.ProtectedFolders.DeniedMessage(folder, $"The output folder {folder} cannot be written to."));
        }

        var noRoom = OutputSizeEstimate.CheckFreeSpace(OutputSizeEstimate.Bytes(job), await Task.Run(() => _disk.FreeBytes(folder), cancellationToken).ConfigureAwait(false), folder);
        if (noRoom is not null)
        {
            return Failed(noRoom);
        }

        var temporary = _output.ReserveTemporary(job.OutputPath, isReserved);
        trackTemporary(temporary);

        var command = job.Command(temporary);
        _log.Info($"Conversion {function.Label}: {command.Preview}");
        foreach (var note in command.Notes)
        {
            _log.Info("  " + note);
        }

        var run = await FfmpegJobProcess.RunAsync(tools.Ffmpeg, command, onProgress, pause, _log, "Conversion", job.OutputPath, cancellationToken).ConfigureAwait(false);
        if (!run.Started)
        {
            return Failed("ffmpeg could not start: " + run.StartError);
        }

        var (exitCode, lastLines) = (run.ExitCode, run.LastLines);

        if (exitCode != 0)
        {
            _log.Warn($"Conversion failed (exit {exitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}): {job.OutputPath}{Environment.NewLine}{string.Join(Environment.NewLine, lastLines.TakeLast(12))}");
            return Failed(ErrorSummary(lastLines, exitCode));
        }

        var verified = await VerifyAsync(temporary, function, cancellationToken).ConfigureAwait(false);
        if (verified is not null)
        {
            _log.Warn($"Conversion output rejected ({verified}): {job.OutputPath}");
            return Failed(verified);
        }

        var notes = command.Notes.ToList();
        var final = await Task.Run(() => _output.Publish(job.OutputPath, job.MayReplaceOutput, temporary, isReserved, notes, "converting"), CancellationToken.None).ConfigureAwait(false);
        trackTemporary(null);
        _log.Info($"Conversion done: {final}");
        onProgress(1, null);
        return new JobRunResult(JobStatus.Done, null, final, new EquatableArray<string>(notes));
    }

    private async Task<string?> VerifyAsync(string temporary, ConversionFunction function, CancellationToken cancellationToken)
    {
        var size = await Task.Run(() => _files.FileExists(temporary) ? _files.GetFileSize(temporary) : 0, cancellationToken).ConfigureAwait(false);
        if (size <= 0)
        {
            return "ffmpeg wrote no data.";
        }

        var result = await _verifier.ProbeAsync(temporary, size, VerifyTimeout, cancellationToken).ConfigureAwait(false);
        if (result.Info is not { } info)
        {
            return "The converted file cannot be read: " + (result.Error ?? "unknown error");
        }

        var expectsAudio = function is WavFunction;
        if (expectsAudio ? !info.HasAudio : info.Width is null or <= 0)
        {
            return expectsAudio ? "The converted file has no audio." : "The converted file has no picture.";
        }

        return null;
    }

    /// <summary>The most useful stderr line for the job row: the last one that says error, else the last line.</summary>
    internal static string ErrorSummary(IReadOnlyList<string> lines, int? exitCode)
    {
        var useful = lines.Where(l => !string.IsNullOrWhiteSpace(l)).ToList();
        var error = useful.LastOrDefault(l => l.Contains("rror", StringComparison.Ordinal) && !l.StartsWith("Conversion failed", StringComparison.Ordinal))
            ?? useful.LastOrDefault();
        var text = error is null ? null : StripContext(error).Trim();
        return string.IsNullOrEmpty(text)
            ? string.Create(CultureInfo.InvariantCulture, $"ffmpeg failed (exit {exitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}).")
            : "ffmpeg: " + text;
    }

    /// <summary>"[hap @ 0x...] Video size ..." without the bracketed context.</summary>
    private static string StripContext(string line)
    {
        var text = line;
        while (text.StartsWith('['))
        {
            var close = text.IndexOf(']', StringComparison.Ordinal);
            if (close < 0)
            {
                break;
            }

            text = text[(close + 1)..].TrimStart();
        }

        return text;
    }

    private static JobRunResult Failed(string message) => new(JobStatus.Failed, message, null, default);
}
