using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;

namespace SeekAndDecode.Core.Queue;

/// <summary>The kinds of job the shared queue runs (spec/60 "Shared queue"); each row shows its icon.</summary>
public enum JobKind
{
    Conversion,
    Timecode,
    Slideshow,
    Cut,
}

/// <summary>
/// One job of the shared Render Queue. Ordering, parallel jobs, progress, cancel, conflicts, disk checks and sounds are the same for every kind;
/// a new kind adds an implementation of this interface and its runner.
/// </summary>
public interface IRenderJob
{
    JobKind Kind { get; }

    /// <summary>The file the job writes, final name.</summary>
    string OutputPath { get; }

    /// <summary>The files the job reads (1..N).</summary>
    EquatableArray<string> InputPaths { get; }

    /// <summary>Media seconds of work, for the estimated time; null when not known (the job then counts as one unit).</summary>
    double? WorkSeconds { get; }

    /// <summary>The user chose Overwrite for an output that already existed.</summary>
    bool MayReplaceOutput { get; }
}

/// <summary>A conversion (spec/60, spec/65 rule 3): immutable, 1..N inputs, a function id, option values and output rules.</summary>
public sealed record ConversionJob(
    EquatableArray<ConversionSource> Sources,
    string FunctionId,
    ConversionOptions Options,
    OutputRules Rules,
    string OutputPath,
    int? AudioTrack = null,
    bool MayReplaceOutput = false) : IRenderJob
{
    public JobKind Kind => JobKind.Conversion;

    public EquatableArray<string> InputPaths => new(Sources.Select(s => s.Path));

    public double? WorkSeconds
    {
        get
        {
            var function = ConversionCatalog.Find(FunctionId);
            var source = Sources.Count > 0 ? Sources[0] : null;
            if (source is null)
            {
                return null;
            }

            // A still video's work is its frame count at its rate; a PNG or TIFF is one unit.
            return source.Info.Kind == Listing.MediaKind.Image
                ? function is StillImageFunction ? null : Options.ImageFrameCount() / Options.ImageRate.Value
                : source.Info.DurationSeconds;
        }
    }

    /// <summary>The command ffmpeg runs, writing to <paramref name="temporaryPath"/>.</summary>
    public FfmpegCommand Command(string temporaryPath) =>
        (ConversionCatalog.Find(FunctionId) ?? throw new InvalidOperationException($"Unknown function {FunctionId}"))
            .Build(new CommandRequest(Sources, Options, temporaryPath, AudioTrack));
}
