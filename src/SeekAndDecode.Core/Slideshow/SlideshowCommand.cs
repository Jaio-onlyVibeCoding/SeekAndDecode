using System.Globalization;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Slideshow;

/// <summary>
/// One ffmpeg command of a slideshow. The filter graph is kept apart: a long one goes to a file (<see cref="WithGraphFile"/>), because a
/// Windows command line holds at most 32767 characters.
/// </summary>
public sealed record SlideshowCommand(EquatableArray<string> Arguments, string FilterGraph, EquatableArray<string> Notes, double DurationSeconds, long? FrameCount)
{
    public const string GraphOption = "-filter_complex";

    /// <summary>ffmpeg reads an option's value from a file when its name starts with "/" (ffmpeg 7 and later).</summary>
    public const string GraphFileOption = "-/filter_complex";

    /// <summary>Above this the graph goes to a file: the limit of a Windows command line, with room for the exe path.</summary>
    public const int MaxCommandLine = 30_000;

    /// <summary>The command with the graph on the command line.</summary>
    public FfmpegCommand Inline => new(Arguments, Notes, DurationSeconds, FrameCount);

    public bool NeedsGraphFile => Inline.Preview.Length > MaxCommandLine;

    /// <summary>The same command reading the graph from <paramref name="path"/>.</summary>
    public FfmpegCommand WithGraphFile(string path)
    {
        var args = Arguments.ToList();
        var at = args.IndexOf(GraphOption);
        args[at] = GraphFileOption;
        args[at + 1] = path;
        return new(new EquatableArray<string>(args), Notes, DurationSeconds, FrameCount);
    }
}

/// <summary>
/// One step of a slideshow export: a command writing <see cref="OutputPath"/>. Only the last step writes the output; the others write a group
/// of a long list to an intermediate file, which the steps in <see cref="Consumes"/> read last (it can be deleted after that step).
/// The Cutter (spec/59) uses the same steps.
/// </summary>
public sealed record SlideshowStep(SlideshowCommand Command, string OutputPath, bool IsFinal, EquatableArray<string> Consumes);

/// <summary>
/// Turns a validated timeline into ffmpeg commands (spec/57): pure, no I/O. A list whose pictures need more memory than
/// <see cref="PixelBudget"/> in one graph is rendered in groups into lossless intermediate files, which are joined (in groups again if
/// needed) by the last step: measured in M5e, every input of one graph keeps about ten decoded frames (decision M5e-4).
/// </summary>
public static class SlideshowCommandBuilder
{
    /// <summary>PCM in .mov: 16 bits (decision M5e-5).</summary>
    public const string MovAudioCodec = "pcm_s16le";

    /// <summary>Source plus canvas pixels one graph may hold: at most about 2 GB of ffmpeg memory with 4K HAP (decision M5e-4).</summary>
    public const long PixelBudget = 40_000_000;

    /// <summary>Inputs one graph may hold at most, whatever their size (threads and handles grow with them).</summary>
    public const int MaxGroupSize = 25;

    /// <summary>A group file read again: already at the canvas size, it counts as the canvas only, and its decoder keeps few threads.</summary>
    private const long IntermediatePixels = -1;
    private const int IntermediateThreads = 2;

    /// <summary>The intermediate files: lossless FFV1 (every frame a key frame) and float PCM in Matroska.</summary>
    public const string IntermediateExtension = ".mkv";

    /// <summary>The single command of a list that fits one graph (tests and short lists); a long list needs <see cref="Plan"/>.</summary>
    public static SlideshowCommand Build(IReadOnlyList<SlideshowItem> items, SlideshowTimeline timeline, SlideshowOutput output, string outputPath)
    {
        var steps = Plan(items, timeline, output, outputPath, i => string.Create(CultureInfo.InvariantCulture, $"{outputPath}.group{i}{IntermediateExtension}"));
        return steps[^1].Command;
    }

    /// <summary>The steps of the export; <paramref name="intermediatePath"/> names the n-th intermediate file (0, 1, ...).</summary>
    public static IReadOnlyList<SlideshowStep> Plan(IReadOnlyList<SlideshowItem> items, SlideshowTimeline timeline, SlideshowOutput output, string outputPath, Func<int, string> intermediatePath)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(timeline);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(intermediatePath);
        if (!timeline.CanExport)
        {
            throw new InvalidOperationException("The slideshow cannot be exported: " + timeline.Blocker);
        }

        var played = timeline.Played.ToList();
        var segments = played.Select(e => new GraphSegment(
            items[e.Index].Path, e.Kind!.Value, e.HasSound, e.Length!.Value, e.FadeIn, e.FadeOut, e.Fill, e.FadesTo, items[e.Index].Info?.HasAlpha == true,
            Pixels: (long)(items[e.Index].Info?.Width ?? 0) * (items[e.Index].Info?.Height ?? 0))).ToList();
        var joins = played.Take(played.Count - 1).Select(e => new GraphJoin(e.CrossfadeAfter, e.ShapeAfter, e.GapAfter)).ToList();
        return PlanSegments(segments, joins, timeline.TotalSeconds!.Value, timeline.OutputNotes, played.Any(e => e.HasSound), output, outputPath, intermediatePath);
    }

    /// <summary>
    /// The steps of an export of ready-made segments (Slideshow Builder, Cutter: spec/59 uses the same builder). <paramref name="hasSound"/>: some
    /// segment has sound; <paramref name="audioTracks"/>: sound tracks kept in a video output (Cutter "All tracks").
    /// </summary>
    public static IReadOnlyList<SlideshowStep> PlanSegments(IReadOnlyList<GraphSegment> segments, IReadOnlyList<GraphJoin> joins, double total, IEnumerable<string> outputNotes, bool hasSound,
        SlideshowOutput output, string outputPath, Func<int, string> intermediatePath, int audioTracks = 1)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(joins);
        ArgumentNullException.ThrowIfNull(output);
        ArgumentNullException.ThrowIfNull(intermediatePath);
        var notes = new List<string>(outputNotes);
        if (output.Kind == SlideshowOutputKind.Audio)
        {
            // Sound only: decoders of sound need little memory, one graph always.
            var sound = SegmentGraph.Build(segments, joins, null, output.SampleRate);
            var args = CommandParts.Start();
            args.AddRange(sound.InputArguments);
            args.AddRange([SlideshowCommand.GraphOption, sound.Graph, "-map", sound.AudioLabel!]);
            args.AddRange(AudioExport(output));
            args.AddRange(["-f", AudioMuxer(output.AudioFormat)]);
            args.Add(CommandParts.FilePrefix + outputPath);
            return [new SlideshowStep(new(new EquatableArray<string>(args), sound.Graph, new EquatableArray<string>(notes), total, null), outputPath, true, default)];
        }

        var function = SlideshowCodecs.Find(output.VideoFunction)!;
        var alpha = SlideshowCodecs.KeepsAlpha(output);
        var options = output.CodecOptions.Normalized();
        var canvas = new GraphCanvas(output.Width, output.Height, output.Rate, output.Background ?? (alpha ? null : new Rgb(0, 0, 0)), WorkingFormat(function, alpha));
        int? sampleRate = output.EmbedAudio && hasSound && SlideshowCodecs.CarriesAudio(output) ? output.SampleRate : null;
        var tracks = sampleRate is null ? 0 : Math.Max(1, audioTracks);

        var steps = new List<SlideshowStep>();
        var level = segments.ToList();
        var levelJoins = joins.ToList();
        var readFiles = new List<string>();
        var count = 0;
        while (true)
        {
            var groups = Groups(level, canvas);
            if (groups.Count == 1)
            {
                steps.Add(new SlideshowStep(Final(level, levelJoins, canvas, sampleRate, tracks, function, options, output, outputPath, notes, total), outputPath, true, new EquatableArray<string>(readFiles)));
                return steps;
            }

            notes.Add(string.Create(CultureInfo.InvariantCulture, $"Long list: rendered in {groups.Count} groups, then joined."));
            var nextLevel = new List<GraphSegment>();
            var nextJoins = new List<GraphJoin>();
            var nextFiles = new List<string>();
            foreach (var (from, to) in groups)
            {
                var part = level.GetRange(from, to - from);
                var inner = levelJoins.GetRange(from, to - from - 1);
                var before = from > 0 ? Dip(levelJoins[from - 1]) : 0;
                var after = to < level.Count ? Dip(levelJoins[to - 1]) : 0;
                var path = intermediatePath(count++);
                var length = part.Sum(s => s.Length) + inner.Sum(j => j.Gap - j.Crossfade);
                var consumed = readFiles.Where(f => part.Any(s => string.Equals(s.Path, f, StringComparison.Ordinal))).ToList();
                steps.Add(new SlideshowStep(Intermediate(part, inner, canvas, sampleRate, tracks, before, after, path, length), path, false, new EquatableArray<string>(consumed)));
                nextLevel.Add(new GraphSegment(path, MediaKind.Video, sampleRate is not null, length, Fill: CanvasFill.PixelPerfect, Pixels: IntermediatePixels, DecoderThreads: IntermediateThreads));
                nextFiles.Add(path);
                if (to < level.Count)
                {
                    // The dip halves are already in the groups: the join between them is a plain dissolve.
                    nextJoins.Add(levelJoins[to - 1] with { Shape = CrossfadeShape.Dissolve });
                }
            }

            level = nextLevel;
            levelJoins = nextJoins;
            readFiles = nextFiles;
        }
    }

    /// <summary>
    /// Consecutive groups within <see cref="PixelBudget"/> (each segment counts its picture plus the canvas) and <see cref="MaxGroupSize"/>;
    /// at least two segments a group, so every level is shorter than the one before.
    /// </summary>
    public static IReadOnlyList<(int From, int To)> Groups(IReadOnlyList<GraphSegment> segments, GraphCanvas canvas)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(canvas);
        var canvasPixels = (long)canvas.Width * canvas.Height;
        long Cost(GraphSegment s) => s.Pixels == IntermediatePixels ? canvasPixels : canvasPixels + (s.HasPicture ? (s.Pixels > 0 ? s.Pixels : canvasPixels) : 0);
        if (segments.Count <= MaxGroupSize && segments.Sum(Cost) <= PixelBudget)
        {
            return [(0, segments.Count)];
        }

        var groups = new List<(int, int)>();
        var start = 0;
        long used = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            var cost = Cost(segments[i]);
            var size = i - start;
            if (size >= 2 && (used + cost > PixelBudget || size >= MaxGroupSize))
            {
                groups.Add((start, i));
                start = i;
                used = 0;
            }

            used += cost;
        }

        groups.Add((start, segments.Count));
        if (groups.Count > 1 && groups[^1].Item2 - groups[^1].Item1 == 1)
        {
            // A single segment left at the end joins the group before it.
            var (from, _) = groups[^2];
            groups.RemoveRange(groups.Count - 2, 2);
            groups.Add((from, segments.Count));
        }

        return groups;
    }

    /// <summary>The format the segments are joined in: the encoder's input with alpha when the output keeps it (HAP takes RGBA).</summary>
    public static string WorkingFormat(ConversionFunction function, bool alpha) => function switch
    {
        HapFunction => "rgba",
        ProResFunction => alpha ? "yuva444p10le" : "yuv444p10le",
        _ => "yuv420p",
    };

    private static double Dip(GraphJoin join) => join is { Crossfade: > 0, Shape: CrossfadeShape.DipToBackground } ? join.Crossfade : 0;

    private static long Frames(double seconds, FrameRate rate) => (long)Math.Round(seconds * rate.Value, MidpointRounding.AwayFromZero);

    private static SlideshowCommand Intermediate(List<GraphSegment> segments, List<GraphJoin> joins, GraphCanvas canvas, int? sampleRate, int tracks, double before, double after, string path, double length)
    {
        var graph = SegmentGraph.Build(segments, joins, canvas, sampleRate, before, after, tracks);
        var args = CommandParts.Start();
        args.AddRange(graph.InputArguments);
        args.AddRange([SlideshowCommand.GraphOption, graph.Graph, "-map", graph.VideoLabel!, "-c:v", "ffv1", "-level", "3", "-g", "1", "-slices", "16"]);
        args.AddRange(sampleRate is null ? ["-an"] : [.. graph.AudioLabels.SelectMany(l => new[] { "-map", l }), "-c:a", "pcm_f32le"]);
        args.AddRange(["-f", "matroska", CommandParts.FilePrefix + path]);
        return new(new EquatableArray<string>(args), graph.Graph, default, length, Frames(length, canvas.Rate));
    }

    private static SlideshowCommand Final(List<GraphSegment> segments, List<GraphJoin> joins, GraphCanvas canvas, int? sampleRate, int tracks, ConversionFunction function, ConversionOptions options,
        SlideshowOutput output, string outputPath, List<string> notes, double total)
    {
        var graph = SegmentGraph.Build(segments, joins, canvas, sampleRate, audioTracks: tracks);
        var args = CommandParts.Start();
        args.AddRange(graph.InputArguments);
        args.AddRange([SlideshowCommand.GraphOption, graph.Graph, "-map", graph.VideoLabel!]);
        switch (function)
        {
            case HapFunction hap:
                var requested = options.RequestedHapChunks;
                args.AddRange(hap.EncoderArgs(requested));
                var used = HapChunks.Effective(requested, new PixelSize(output.Width, output.Height));
                if (requested > 1)
                {
                    notes.Add(used == requested
                        ? string.Create(CultureInfo.InvariantCulture, $"Chunks: {used}.")
                        : string.Create(CultureInfo.InvariantCulture, $"Chunks: {requested} requested, {used} used (the chunks must divide the picture evenly)."));
                }

                break;
            case ProResFunction:
                args.AddRange(ProResFunction.EncoderArgs(options.ProResProfile));
                break;
            case Mp4Function mp4:
                args.AddRange(mp4.VideoCodecArgs(options.Mp4Quality));
                break;
        }

        if (sampleRate is not null)
        {
            args.AddRange(graph.AudioLabels.SelectMany(l => new[] { "-map", l }));
            args.AddRange(function is Mp4Function
                ? ["-c:a", "aac", "-b:a", Mp4Settings.AudioKbps(options.Mp4Quality).ToString(CultureInfo.InvariantCulture) + "k"]
                : ["-c:a", MovAudioCodec]);
        }
        else
        {
            args.Add("-an");
        }

        if (function is Mp4Function)
        {
            args.AddRange(["-movflags", "+faststart"]);
        }

        args.AddRange(["-f", function is Mp4Function ? "mp4" : "mov", CommandParts.FilePrefix + outputPath]);
        return new(new EquatableArray<string>(args), graph.Graph, new EquatableArray<string>(notes), total, Frames(total, output.Rate));
    }

    private static IEnumerable<string> AudioExport(SlideshowOutput output) => output.AudioFormat switch
    {
        SlideshowAudioFormat.Mp3 => ["-c:a", "libmp3lame", "-b:a", Kbps(output.Mp3Kbps)],
        SlideshowAudioFormat.Aac => ["-c:a", "aac", "-b:a", Kbps(output.AacKbps)],
        _ => ["-c:a", output.WavBits >= 24 ? "pcm_s24le" : "pcm_s16le", "-rf64", "auto"],
    };

    private static string AudioMuxer(SlideshowAudioFormat format) => format switch
    {
        SlideshowAudioFormat.Mp3 => "mp3",
        SlideshowAudioFormat.Aac => "ipod",
        _ => "wav",
    };

    private static string Kbps(int kbps) => kbps.ToString(CultureInfo.InvariantCulture) + "k";
}
