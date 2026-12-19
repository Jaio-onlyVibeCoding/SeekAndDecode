using System.Globalization;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Slideshow;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>
/// The exports made of ffmpeg steps: Slideshow Builder (spec/57) and Cutter (spec/59). They behave like a conversion (spec/60, spec/70): checks
/// every input, the folder, write permission and free space; writes a temporary <c>.part</c> file (the filter graph or a list in temporary files
/// when needed, intermediate files for the groups of a long list); verifies the result and only then gives it its
/// name. On failure or cancel it deletes only the temporary files it created. Never throws.
/// </summary>
public sealed class StepJobRunner : IJobRunner
{
    private static readonly TimeSpan VerifyTimeout = TimeSpan.FromSeconds(60);

    private readonly Func<CancellationToken, Task<ToolPaths?>> _tools;
    private readonly IFileSystem _files;
    private readonly IDiskSpace _disk;
    private readonly IMediaProber _verifier;
    private readonly IAppLog _log;
    private readonly JobOutput _output;

    public StepJobRunner(Func<CancellationToken, Task<ToolPaths?>> tools, IFileSystem files, IDiskSpace disk, IMediaProber verifier, PartialOutputJournal journal, IAppLog log,
        Func<bool>? allowOverwrite = null)
    {
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _disk = disk ?? throw new ArgumentNullException(nameof(disk));
        _verifier = verifier ?? throw new ArgumentNullException(nameof(verifier));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _output = new JobOutput(files, journal, log, allowOverwrite ?? (() => true));
    }

    public bool CanRun(IRenderJob job) => job is SlideshowJob or CutJob;

    public async Task<JobRunResult> RunAsync(IRenderJob job, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(onProgress);
        ArgumentNullException.ThrowIfNull(isReserved);
        ArgumentNullException.ThrowIfNull(pause);
        var export = job switch
        {
            SlideshowJob slideshow => Slideshow(slideshow),
            CutJob cut => Cut(cut),
            _ => null,
        };
        if (export is null)
        {
            return Failed("This job is not a slideshow or a cut.");
        }

        var temporaries = new List<string>();
        try
        {
            return await RunCoreAsync(export, onProgress, isReserved, pause, temporaries, cancellationToken).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return new JobRunResult(JobStatus.Cancelled, "Cancelled", null, default);
        }
        catch (Exception ex)
        {
            // Never let a job crash the app (spec/70).
            _log.Error($"{export.Label} {export.OutputPath} failed unexpectedly", ex);
            return Failed("Unexpected error: " + ex.Message);
        }
        finally
        {
            foreach (var temporary in temporaries)
            {
                await _output.DeleteTemporaryAsync(temporary).ConfigureAwait(false);
            }
        }
    }

    /// <summary>What the runner needs to know of a job made of steps.</summary>
    private sealed record StepExport(
        string Label,
        string Noun,
        string OutputPath,
        bool MayReplaceOutput,
        EquatableArray<string> Inputs,
        Func<string?> Blocker,
        bool AudioOutput,
        string Summary,
        Func<int, string> IntermediateName,
        Func<string, Func<int, string>, IReadOnlyList<SlideshowStep>> Steps,
        Func<IReadOnlyList<SlideshowStep>, long?> Bytes);

    private static StepExport Slideshow(SlideshowJob job) => new(
        "Slideshow",
        "slideshow",
        job.OutputPath,
        job.MayReplaceOutput,
        job.InputPaths,
        () =>
        {
            var timeline = job.Timeline;
            if (!timeline.CanExport)
            {
                return timeline.Blocker ?? "The slideshow cannot be exported.";
            }

            // Never the source of a running job (R2-1), also when the page was bypassed or Overwrite was chosen
            return (SlideshowPage.ReplacesAnItem(job.Items.Select(i => i.Path), job.OutputPath) is { } replaces ? replaces + "." : null)
                ?? (job.CommandTooLong() is { } tooLong ? tooLong + "." : null);
        },
        job.Output.Kind == SlideshowOutputKind.Audio,
        string.Create(CultureInfo.InvariantCulture, $"Slideshow of {job.Timeline.Played.Count()} items, {SlideshowTimelineBuilder.Seconds(job.Timeline.TotalSeconds ?? 0)}"),
        n => job.OutputPath + string.Create(CultureInfo.InvariantCulture, $".group{n}{SlideshowCommandBuilder.IntermediateExtension}"),
        job.Steps,
        steps => OutputSizeEstimate.Bytes(job, steps));

    private static StepExport Cut(CutJob job)
    {
        return new StepExport(
            "Cut",
            "cut",
            job.OutputPath,
            job.MayReplaceOutput,
            job.InputPaths,
            () =>
            {
                var timeline = job.Timeline;
                if (!timeline.CanExport)
                {
                    return timeline.Blocker ?? "The cut cannot be exported.";
                }

                if (job.PartIndex is { } part && (part < 0 || part >= timeline.Entries.Count))
                {
                    return "This part is no longer in the cut.";
                }

                // Never the source of a running job (R2-1), also when the page was bypassed or Overwrite was chosen
                return string.Equals(Path.GetFullPath(job.OutputPath), Path.GetFullPath(job.Source.Path), StringComparison.OrdinalIgnoreCase)
                    ? "The output would replace the file being cut: choose another name or folder."
                    : null;
            },
            CutFormats.IsAudioOutput(job.Source, job.Export),
            string.Create(CultureInfo.InvariantCulture,
                $"Cut of {Path.GetFileName(job.Source.Path)}, {(job.PartIndex is { } p ? $"part {p + 1}" : $"{job.Parts.Count} part(s)")}, {SlideshowTimelineBuilder.Seconds(job.WorkSeconds ?? 0)}"),
            n => job.OutputPath + string.Create(CultureInfo.InvariantCulture, $".group{n}{SlideshowCommandBuilder.IntermediateExtension}"),
            job.Steps,
            steps => OutputSizeEstimate.Bytes(job, steps));
    }

    private async Task<JobRunResult> RunCoreAsync(StepExport job, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause, List<string> temporaries,
        CancellationToken cancellationToken)
    {
        var folder = Path.GetDirectoryName(job.OutputPath) ?? "";
        if (job.Blocker() is { } blocker)
        {
            return Failed(blocker);
        }

        var tools = await _tools(cancellationToken).ConfigureAwait(false);
        if (tools is null)
        {
            return Failed("ffmpeg is not available: see Help > Diagnostics.");
        }

        var missing = await Task.Run(() => job.Inputs.FirstOrDefault(p => !_files.FileExists(p)), cancellationToken).ConfigureAwait(false);
        if (missing is not null)
        {
            return Failed($"{Path.GetFileName(missing)} is no longer there.");
        }

        if (!await Task.Run(() => _files.DirectoryExists(folder), cancellationToken).ConfigureAwait(false))
        {
            return Failed($"The output folder {folder} does not exist or cannot be reached.");
        }

        if (!await Task.Run(() => _output.CanWrite(folder), cancellationToken).ConfigureAwait(false))
        {
            return Failed(ProtectedFolders.DeniedMessage(folder, $"The output folder {folder} cannot be written to."));
        }

        var temporary = _output.ReserveTemporary(job.OutputPath, isReserved);
        temporaries.Add(temporary);
        string Reserve(string path)
        {
            var reserved = _output.ReserveTemporary(path, isReserved);
            temporaries.Add(reserved);
            return reserved;
        }

        // Group files of a long list: next to the output, deleted when they have been read and at the end.
        var steps = job.Steps(temporary, n => Reserve(job.IntermediateName(n)));

        var noRoom = OutputSizeEstimate.CheckFreeSpace(job.Bytes(steps), await Task.Run(() => _disk.FreeBytes(folder), cancellationToken).ConfigureAwait(false), folder);
        if (noRoom is not null)
        {
            return Failed(noRoom);
        }

        _log.Info(string.Create(CultureInfo.InvariantCulture, $"{job.Summary}, {steps.Count} step(s): {job.OutputPath}"));
        var work = steps.Sum(s => Math.Max(s.Command.DurationSeconds, 0.001));
        var done = 0.0;
        foreach (var step in steps)
        {
            var failed = await RunStepAsync(job, step, tools.Ffmpeg, (f, speed) => onProgress(f is { } v ? (done + (v * step.Command.DurationSeconds)) / work : null, speed), isReserved, pause, temporaries, cancellationToken)
                .ConfigureAwait(false);
            if (failed is not null)
            {
                return Failed(failed);
            }

            done += Math.Max(step.Command.DurationSeconds, 0.001);
            foreach (var consumed in step.Consumes)
            {
                await _output.DeleteTemporaryAsync(consumed).ConfigureAwait(false);
                temporaries.Remove(consumed);
            }
        }

        var command = steps[^1].Command;

        var verified = await VerifyAsync(temporary, job, cancellationToken).ConfigureAwait(false);
        if (verified is not null)
        {
            _log.Warn($"{job.Label} output rejected ({verified}): {job.OutputPath}");
            return Failed(verified);
        }

        var notes = command.Notes.ToList();
        var final = await Task.Run(() => _output.Publish(job.OutputPath, job.MayReplaceOutput, temporary, isReserved, notes, "exporting"), CancellationToken.None).ConfigureAwait(false);
        temporaries.Remove(temporary);
        _log.Info($"{job.Label} done: {final}");
        onProgress(1, null);
        return new JobRunResult(JobStatus.Done, null, final, new EquatableArray<string>(notes));
    }

    /// <summary>Runs one step; null when it went well, else the message for the job row.</summary>
    private async Task<string?> RunStepAsync(StepExport job, SlideshowStep step, string ffmpeg, Action<double?, double?> onProgress, Func<string, bool> isReserved, PauseGate pause,
        List<string> temporaries, CancellationToken cancellationToken)
    {
        var command = step.Command.Inline;
        if (step.Command.NeedsGraphFile)
        {
            // The graph is too long for a command line: ffmpeg reads it from a file next to the output (deleted with the other temporaries).
            var graphFile = _output.ReserveTemporary(job.OutputPath + ".graph", isReserved);
            temporaries.Add(graphFile);
            await Task.Run(() => _files.WriteAllTextDurable(graphFile, step.Command.FilterGraph), cancellationToken).ConfigureAwait(false);
            command = step.Command.WithGraphFile(graphFile);
        }

        _log.Info($"{job.Label}{(step.IsFinal ? "" : " step")}: {command.Preview}");
        foreach (var note in command.Notes)
        {
            _log.Info("  " + note);
        }

        var run = await FfmpegJobProcess.RunAsync(ffmpeg, command, onProgress, pause, _log, job.Label, job.OutputPath, cancellationToken).ConfigureAwait(false);
        if (!run.Started)
        {
            return "ffmpeg could not start: " + run.StartError;
        }

        if (run.ExitCode != 0)
        {
            _log.Warn($"{job.Label} failed (exit {run.ExitCode?.ToString(CultureInfo.InvariantCulture) ?? "unknown"}): {job.OutputPath}{Environment.NewLine}{string.Join(Environment.NewLine, run.LastLines.TakeLast(12))}");
            return FfmpegConversionRunner.ErrorSummary(run.LastLines, run.ExitCode);
        }

        return null;
    }

    private async Task<string?> VerifyAsync(string temporary, StepExport job, CancellationToken cancellationToken)
    {
        var size = await Task.Run(() => _files.FileExists(temporary) ? _files.GetFileSize(temporary) : 0, cancellationToken).ConfigureAwait(false);
        if (size <= 0)
        {
            return "ffmpeg wrote no data.";
        }

        var result = await _verifier.ProbeAsync(temporary, size, VerifyTimeout, cancellationToken).ConfigureAwait(false);
        if (result.Info is not { } info)
        {
            return $"The {job.Noun} file cannot be read: " + (result.Error ?? "unknown error");
        }

        return job.AudioOutput
            ? info.HasAudio ? null : $"The {job.Noun} file has no audio."
            : info.Width is null or <= 0 ? $"The {job.Noun} file has no picture." : null;
    }

    private static JobRunResult Failed(string message) => new(JobStatus.Failed, message, null, default);
}
