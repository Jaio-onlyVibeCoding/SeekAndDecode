using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Queue;

/// <summary>
/// A Cutter export (spec/59): the file, its parts, joins and export settings as they were when it was added, so a later change on the page does
/// not change a queued job. With "Each part as its own file" every part is a job of its own (<see cref="PartIndex"/>). Immutable.
/// </summary>
public sealed record CutJob(
    CutSource Source,
    EquatableArray<CutPart> Parts,
    CutJoins Joins,
    CutExport Export,
    string OutputPath,
    int? PartIndex = null,
    bool MayReplaceOutput = false) : IRenderJob
{
    /// <summary>The tag of the converted child row under the source (spec/59, spec/30).</summary>
    public const string RowTag = "Cut";

    public JobKind Kind => JobKind.Cut;

    public EquatableArray<string> InputPaths => new([Source.Path]);

    /// <summary>The parts placed in time; lengths on whole frames of a video output.</summary>
    public CutTimeline Timeline => CutTimelineBuilder.Build(Source, Parts, Joins, OutputRate, Export.EachPart);

    /// <summary>Seconds of output, for the estimated time.</summary>
    public double? WorkSeconds => PartIndex is { } i && i < Parts.Count ? Timeline.Entries[i].Length : Timeline.TotalSeconds;

    /// <summary>Video outputs are made of whole frames at the source's rate; sound keeps the marks as they are.</summary>
    private Conversion.FrameRate? OutputRate =>
        !CutFormats.IsAudioOutput(Source, Export) ? Source.Rate ?? Conversion.FrameRate.Default : null;

    /// <summary>Every step of the export, the last one writing <paramref name="temporaryPath"/>.</summary>
    public IReadOnlyList<SlideshowStep> Steps(string temporaryPath, Func<int, string> intermediatePath) =>
        CutCommandBuilder.Plan(Source, Timeline, Export, PartIndex, temporaryPath, intermediatePath);
}
