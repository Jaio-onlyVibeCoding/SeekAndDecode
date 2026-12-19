using System.Globalization;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Cutter;

/// <summary>Turns a cut into ffmpeg steps (spec/59): pure, argument arrays only. Every part is decoded and encoded again (decision M5f-10).</summary>
public static class CutCommandBuilder
{
    /// <summary>Seconds read before each mark and dropped by the filters (see <see cref="GraphSegment.Preroll"/>).</summary>
    public const double SeekPreroll = 1;

    /// <param name="source">The file cut.</param>
    /// <param name="timeline">Its validated timeline.</param>
    /// <param name="export">The export settings.</param>
    /// <param name="only">"Each part as its own file": the part this job writes; null = the joined result.</param>
    /// <param name="outputPath">The (temporary) file written.</param>
    /// <param name="intermediatePath">Names the n-th intermediate file (groups of many parts).</param>
    public static IReadOnlyList<SlideshowStep> Plan(CutSource source, CutTimeline timeline, CutExport export, int? only, string outputPath, Func<int, string> intermediatePath)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(export);
        ArgumentNullException.ThrowIfNull(intermediatePath);
        if (!timeline.CanExport)
        {
            throw new InvalidOperationException("The cut cannot be exported: " + timeline.Blocker);
        }

        var output = CutFormats.Effective(source, export);
        var (segments, joins) = timeline.Graph(source, alphaTarget: output.Background is null && output.Kind == SlideshowOutputKind.Video, only);
        segments = [.. segments.Select(s => s with { Seek = s.Seek + source.SeekOffset, Preroll = SeekPreroll })];
        var total = only is { } i ? timeline.Entries[i].Length : timeline.TotalSeconds;
        var notes = new List<string>();
        if (output.Kind == SlideshowOutputKind.Video)
        {
            if (source.IsVariableFrameRate)
            {
                notes.Add($"Variable frame rate: the result has a constant {output.Rate.Label} fps.");
            }

            if (output.Width != source.Width || output.Height != source.Height)
            {
                notes.Add(string.Create(CultureInfo.InvariantCulture,
                    $"{source.Width} x {source.Height} padded to {output.Width} x {output.Height} for {SlideshowCodecs.Find(output.VideoFunction)?.Label} (pixels kept 1:1, centred)."));
            }
        }

        return SlideshowCommandBuilder.PlanSegments(segments, joins, total, notes, source.HasAudio, output, outputPath, intermediatePath, Tracks(source, export));
    }

    /// <summary>Sound tracks the output keeps: all of them when asked and the output can carry them, else the first.</summary>
    public static int Tracks(CutSource source, CutExport export) =>
        export.AllAudioTracks && CutFormats.CanKeepAllTracks(source, export) ? source.AudioTracks : 1;
}
