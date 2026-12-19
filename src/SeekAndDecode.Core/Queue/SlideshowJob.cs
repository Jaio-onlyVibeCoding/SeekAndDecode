using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Queue;

/// <summary>
/// A Slideshow Builder export (spec/57): the items, the sequence defaults and the output settings as they were when it was added, so a
/// later change on the page does not change a queued job. Immutable.
/// </summary>
public sealed record SlideshowJob(
    EquatableArray<SlideshowItem> Items,
    SlideshowDefaults Defaults,
    SlideshowOutput Output,
    string OutputPath,
    bool MayReplaceOutput = false) : IRenderJob
{
    public JobKind Kind => JobKind.Slideshow;

    public SlideshowTimeline Timeline => SlideshowTimelineBuilder.Build(Items, Defaults, Output);

    /// <summary>The files read, each once, in play order.</summary>
    public EquatableArray<string> InputPaths => new(Timeline.Played.Select(e => Items[e.Index].Path).Distinct(StringComparer.OrdinalIgnoreCase));

    /// <summary>Seconds of output, for the estimated time.</summary>
    public double? WorkSeconds => Timeline.TotalSeconds;

    /// <summary>The command of a list that fits one graph, writing to <paramref name="temporaryPath"/>.</summary>
    public SlideshowCommand Command(string temporaryPath) => SlideshowCommandBuilder.Build(Items, Timeline, Output, temporaryPath);

    /// <summary>
    /// Why ffmpeg could not be started for this export, or null: even with the filter graph in a file, the inputs stay on the command line, so a
    /// sound export (always one graph) of hundreds of files with long paths can pass the Windows limit (decision M5e-7: blocked with the reason).
    /// The temporary names are the ones the runner uses, with a few characters of room for a numbered name.
    /// </summary>
    public string? CommandTooLong()
    {
        if (!Timeline.CanExport)
        {
            return null;
        }

        const int Room = 8;
        var temporary = Conversion.OutputNaming.TemporaryPath(OutputPath, _ => false);
        var graph = Conversion.OutputNaming.TemporaryPath(OutputPath + ".graph", _ => false);
        var longest = Steps(temporary, n => Conversion.OutputNaming.TemporaryPath(
                OutputPath + string.Create(System.Globalization.CultureInfo.InvariantCulture, $".group{n}{SlideshowCommandBuilder.IntermediateExtension}"), _ => false))
            .Max(s => (s.Command.NeedsGraphFile ? s.Command.WithGraphFile(graph) : s.Command.Inline).Preview.Length + Room);
        return longest > SlideshowCommand.MaxCommandLine
            ? string.Create(System.Globalization.CultureInfo.InvariantCulture,
                $"Too many files or paths too long for one export: the ffmpeg command would need {longest:N0} characters, Windows allows about {SlideshowCommand.MaxCommandLine:N0}. Split the list into two slideshows, or move the files to a folder with a shorter path")
            : null;
    }

    /// <summary>Every step of the export (a long list renders groups first), the last one writing <paramref name="temporaryPath"/>.</summary>
    public IReadOnlyList<SlideshowStep> Steps(string temporaryPath, Func<int, string> intermediatePath) =>
        SlideshowCommandBuilder.Plan(Items, Timeline, Output, temporaryPath, intermediatePath);
}
