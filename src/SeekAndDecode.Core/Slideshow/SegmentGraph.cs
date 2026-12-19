using System.Globalization;
using System.Text;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Slideshow;

/// <summary>
/// One piece of the output (spec/57, reused by the Cutter, spec/59): a file read from <see cref="Seek"/> for <see cref="Length"/> seconds,
/// or nothing (<see cref="Path"/> null: the background and silence). <see cref="Pixels"/> is the size of its picture (0 = not known), for the
/// memory of a long list; <see cref="DecoderThreads"/> limits the threads (and frames) its decoder keeps. <see cref="Preroll"/> (Cutter): the input
/// is read from that many seconds before <see cref="Seek"/> and the filters drop them, so a demuxer that seeks by decoding times (MPEG-TS with
/// B-frames lands on the key frame after the mark) still gives the frame at the mark first. Fades are those the piece really gets (the timeline already removed
/// those a crossfade replaces).
/// </summary>
public sealed record GraphSegment(
    string? Path,
    MediaKind Kind,
    bool HasSound,
    double Length,
    double FadeIn = 0,
    double FadeOut = 0,
    CanvasFill Fill = CanvasFill.Fit,
    FadeTarget FadesTo = FadeTarget.Transparent,
    bool SourceHasAlpha = false,
    double Seek = 0,
    long Pixels = 0,
    int? DecoderThreads = null,
    double Preroll = 0)
{
    /// <summary>The segment shows a picture of its own (a video or an image); an audio file or a pause shows the background.</summary>
    public bool HasPicture => Path is not null && Kind is MediaKind.Video or MediaKind.Image;
}

/// <summary>What happens between two segments: a cut (all zero), a gap of background and silence, or a crossfade.</summary>
public sealed record GraphJoin(double Crossfade = 0, CrossfadeShape Shape = CrossfadeShape.Dissolve, double Gap = 0);

/// <summary>
/// The picture of the output. <see cref="Background"/> null = transparent, only when the codec keeps alpha (the caller turns a transparent
/// background into black for the others). <see cref="PixelFormat"/> is the format every segment is brought to, so they can be joined.
/// </summary>
public sealed record GraphCanvas(int Width, int Height, FrameRate Rate, Rgb? Background, string PixelFormat);

/// <summary>The ffmpeg inputs and the filter graph; the graph ends in <see cref="VideoLabel"/> and / or <see cref="AudioLabel"/>.</summary>
public sealed record SegmentGraphResult(IReadOnlyList<string> InputArguments, string Graph, string? VideoLabel, string? AudioLabel)
{
    /// <summary>Every sound track of the output in order (the first is <see cref="AudioLabel"/>); empty without sound.</summary>
    public IReadOnlyList<string> AudioLabels { get; init; } = AudioLabel is null ? [] : [AudioLabel];
}

/// <summary>
/// The segment and transition filter graph builder (spec/57 "Rules", spec/59): pure, argument strings only. Every segment is brought to
/// the canvas size, rate, pixel format, 48 kHz-style sample rate and stereo, and to its exact length (a short stream is extended with its
/// last frame or silence), so cuts, gaps and crossfades keep picture and sound in sync.
/// </summary>
public static class SegmentGraph
{
    public const string VideoOut = "[vout]";
    public const string AudioOut = "[aout]";

    /// <param name="segments">The pieces in play order.</param>
    /// <param name="joins">One join between each two segments.</param>
    /// <param name="canvas">Null for an audio-only output.</param>
    /// <param name="sampleRate">Null for an output without sound.</param>
    /// <param name="dipBefore">A dip of a crossfade before the first segment that is joined later (a group of a long list): its second half is applied here.</param>
    /// <param name="dipAfter">The same after the last segment: its first half is applied here.</param>
    /// <param name="audioTracks">Sound tracks read from every input and written (Cutter "All tracks", spec/59); every input with sound must have them all.</param>
    public static SegmentGraphResult Build(IReadOnlyList<GraphSegment> segments, IReadOnlyList<GraphJoin> joins, GraphCanvas? canvas, int? sampleRate, double dipBefore = 0, double dipAfter = 0, int audioTracks = 1)
    {
        ArgumentNullException.ThrowIfNull(segments);
        ArgumentNullException.ThrowIfNull(joins);
        if (segments.Count == 0)
        {
            throw new ArgumentException("No segment.", nameof(segments));
        }

        if (joins.Count != segments.Count - 1)
        {
            throw new ArgumentException("One join between each two segments.", nameof(joins));
        }

        if (canvas is null && sampleRate is null)
        {
            throw new ArgumentException("Neither picture nor sound.", nameof(canvas));
        }

        var inputs = new List<string>();
        var inputIndex = new int?[segments.Count];
        var next = 0;
        for (var i = 0; i < segments.Count; i++)
        {
            var s = segments[i];
            var readsPicture = canvas is not null && s.HasPicture;
            var readsSound = sampleRate is not null && s.HasSound && s.Path is not null;
            if (!readsPicture && !readsSound)
            {
                continue;
            }

            if (s.Kind == MediaKind.Image)
            {
                inputs.AddRange(["-loop", "1", "-framerate", canvas!.Rate.Argument, "-t", Num(s.Length)]);
            }
            else
            {
                var preroll = Math.Clamp(s.Preroll, 0, s.Seek);
                if (s.Seek - preroll > 0)
                {
                    inputs.AddRange(["-ss", Num(s.Seek - preroll)]);
                }

                inputs.AddRange(["-t", Num(s.Length + preroll)]);
            }

            if (s.DecoderThreads is { } threads)
            {
                inputs.AddRange(["-threads", threads.ToString(CultureInfo.InvariantCulture)]);
            }

            inputs.AddRange(FfmpegInput.LiteralOptions(s.Path!));
            inputs.Add("-i");
            inputs.Add(CommandParts.FilePrefix + s.Path);
            inputIndex[i] = next++;
        }

        var chains = new List<string>();
        string? video = null;
        var audio = new List<string>();
        if (canvas is not null)
        {
            var labels = new string[segments.Count];
            for (var i = 0; i < segments.Count; i++)
            {
                var dipIn = i == 0 ? dipBefore : joins[i - 1] is { Crossfade: > 0, Shape: CrossfadeShape.DipToBackground } before ? before.Crossfade : 0;
                var dipOut = i == joins.Count ? dipAfter : joins[i] is { Crossfade: > 0, Shape: CrossfadeShape.DipToBackground } after ? after.Crossfade : 0;
                labels[i] = $"[v{i}]";
                chains.Add(PictureChain(segments[i], inputIndex[i], canvas, dipIn, dipOut) + labels[i]);
            }

            video = Join(chains, labels, joins, segments, "v", i => GapPicture(canvas, joins[i].Gap, segments[i].FadesTo), ",settb=" + canvas.Rate.Denominator.ToString(CultureInfo.InvariantCulture) + "/" + canvas.Rate.Numerator.ToString(CultureInfo.InvariantCulture));
        }

        for (var track = 0; sampleRate is { } rate && track < Math.Max(1, audioTracks); track++)
        {
            // Track 0 keeps the names "a0", "a1"...; the others "a1_0"..., so the labels never meet.
            var kind = track == 0 ? "a" : string.Create(CultureInfo.InvariantCulture, $"a{track}_");
            var labels = new string[segments.Count];
            for (var i = 0; i < segments.Count; i++)
            {
                labels[i] = $"[{kind}{i}]";
                chains.Add(SoundChain(segments[i], inputIndex[i], rate, track) + labels[i]);
            }

            audio.Add(Join(chains, labels, joins, segments, kind, i => Silence(rate, joins[i].Gap), ""));
        }

        // The outputs get fixed names so the command can map them.
        if (video is not null)
        {
            chains.Add(video + "null" + VideoOut);
        }

        var audioLabels = new List<string>();
        for (var t = 0; t < audio.Count; t++)
        {
            var label = t == 0 ? AudioOut : string.Create(CultureInfo.InvariantCulture, $"[aout{t}]");
            chains.Add(audio[t] + "anull" + label);
            audioLabels.Add(label);
        }

        return new SegmentGraphResult(inputs, string.Join(";\n", chains), video is null ? null : VideoOut, audio.Count == 0 ? null : AudioOut) { AudioLabels = audioLabels };
    }

    /// <summary>Seconds as ffmpeg reads them: invariant, up to microseconds, no exponent.</summary>
    public static string Num(double seconds) => seconds.ToString("0.######", CultureInfo.InvariantCulture);

    /// <summary>Whole frames in a time (the timeline puts video times on frames already; this only removes the decimals ffmpeg would round).</summary>
    public static string Frames(double seconds, FrameRate rate) =>
        Math.Max(1, Math.Round(seconds * rate.Numerator / rate.Denominator, MidpointRounding.AwayFromZero)).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>Whole samples in a time.</summary>
    public static string Samples(double seconds, int sampleRate) =>
        Math.Max(1, Math.Round(seconds * sampleRate, MidpointRounding.AwayFromZero)).ToString("0", CultureInfo.InvariantCulture);

    /// <summary>A colour for ffmpeg: 0xRRGGBB, or transparent black.</summary>
    public static string Colour(Rgb? colour) => colour is { } c ? string.Create(CultureInfo.InvariantCulture, $"0x{c.R:X2}{c.G:X2}{c.B:X2}") : "0x000000@0";

    private static string PictureChain(GraphSegment s, int? input, GraphCanvas canvas, double dipIn, double dipOut)
    {
        var filters = new List<string>();
        var prefix = new StringBuilder();
        var size = string.Create(CultureInfo.InvariantCulture, $"{canvas.Width}:{canvas.Height}");
        if (s.HasPicture && input is { } index)
        {
            var stream = s.Kind == MediaKind.Image ? "v:0" : "V:0";
            var fill = Fill(s.Fill, canvas);
            var bars = canvas.Background is null || !s.SourceHasAlpha;
            fill.InsertRange(0, Lead(s, "trim", "setpts"));
            if (bars)
            {
                // Bars by padding: transparent with alpha, the background colour otherwise (the picture has no alpha to flatten).
                prefix.Append(CultureInfo.InvariantCulture, $"[{index}:{stream}]");
                filters.AddRange(fill);
                filters.Add("format=" + canvas.PixelFormat);
                if (s.Fill != CanvasFill.Stretch)
                {
                    filters.Add(string.Create(CultureInfo.InvariantCulture, $"pad={size}:(ow-iw)/2:(oh-ih)/2:color={Colour(canvas.Background)}"));
                }
            }
            else
            {
                // A transparent picture on a coloured background: laid over a canvas of that colour, which also makes the bars.
                var picture = $"[p{index}]";
                var under = $"[c{index}]";
                prefix.Append(CultureInfo.InvariantCulture, $"[{index}:{stream}]");
                prefix.Append(string.Join(',', fill.Append("format=rgba")));
                prefix.Append(picture).Append(";\n");
                prefix.Append(CultureInfo.InvariantCulture, $"color=c={Colour(canvas.Background)}:s={canvas.Width}x{canvas.Height}:r={canvas.Rate.Argument}");
                prefix.Append(under).Append(";\n").Append(under).Append(picture);
                filters.Add("overlay=x=(W-w)/2:y=(H-h)/2:eof_action=repeat");
                filters.Add("format=" + canvas.PixelFormat);
            }
        }
        else
        {
            // An audio file or a pause in a video: the background colour for its length.
            prefix.Append(CultureInfo.InvariantCulture, $"color=c={Colour(canvas.Background)}:s={canvas.Width}x{canvas.Height}:r={canvas.Rate.Argument},");
            filters.Add("format=" + canvas.PixelFormat);
        }

        // The exact rate and length: a stream shorter than it said is extended with its last frame.
        filters.Add("fps=" + canvas.Rate.Argument);
        filters.Add("tpad=stop_mode=clone:stop_duration=" + Num(s.Length));
        filters.Add("trim=end_frame=" + Frames(s.Length, canvas.Rate));
        filters.Add("setpts=PTS-STARTPTS");
        filters.Add("setsar=1");
        AddPictureFades(filters, s.FadeIn, s.FadeOut, s.Length, Target(canvas, s.FadesTo), dipIn, dipOut);
        return prefix + string.Join(',', filters);
    }

    /// <summary>The filters that drop the preroll read before the mark (none without one).</summary>
    private static List<string> Lead(GraphSegment s, string trim, string setpts)
    {
        var preroll = Math.Clamp(s.Preroll, 0, s.Seek);
        return preroll > 0 ? [$"{trim}=start={Num(preroll)}", $"{setpts}=PTS-STARTPTS"] : [];
    }

    private static List<string> Fill(CanvasFill fill, GraphCanvas canvas)
    {
        var w = canvas.Width.ToString(CultureInfo.InvariantCulture);
        var h = canvas.Height.ToString(CultureInfo.InvariantCulture);
        var crop = $"crop=w='min(iw,{w})':h='min(ih,{h})'";
        return fill switch
        {
            CanvasFill.Stretch => [$"scale={w}:{h}"],
            CanvasFill.Fit => [$"scale={w}:{h}:force_original_aspect_ratio=decrease"],
            CanvasFill.ClipHorizontal => [$"scale=-1:{h}", crop],
            CanvasFill.ClipVertical => [$"scale={w}:-1", crop],
            _ => [crop],
        };
    }

    /// <summary>The fade option of a target: the alpha goes down, or a colour.</summary>
    private static string Target(GraphCanvas canvas, FadeTarget fadesTo) => canvas.Background is { } colour
        ? "color=" + Colour(colour)
        : fadesTo == FadeTarget.Transparent ? "alpha=1" : "color=0x000000";

    private static void AddPictureFades(List<string> filters, double fadeIn, double fadeOut, double length, string target, double dipIn, double dipOut)
    {
        if (fadeIn > 0)
        {
            filters.Add($"fade=t=in:st=0:d={Num(fadeIn)}:{target}");
        }

        if (fadeOut > 0)
        {
            filters.Add($"fade=t=out:st={Num(length - fadeOut)}:d={Num(fadeOut)}:{target}");
        }

        // Dip to background (decision M5e-1): the first half of the crossfade takes the picture out, the second brings the next one in.
        if (dipIn > 0)
        {
            filters.Add($"fade=t=in:st={Num(dipIn / 2)}:d={Num(dipIn / 2)}:{target}");
        }

        if (dipOut > 0)
        {
            filters.Add($"fade=t=out:st={Num(length - dipOut)}:d={Num(dipOut / 2)}:{target}");
        }
    }

    private static string GapPicture(GraphCanvas canvas, double gap, FadeTarget fadesTo)
    {
        var colour = canvas.Background is null && fadesTo == FadeTarget.Black ? "0x000000" : Colour(canvas.Background);
        return $"color=c={colour}:s={canvas.Width}x{canvas.Height}:r={canvas.Rate.Argument},format={canvas.PixelFormat},trim=end_frame={Frames(gap, canvas.Rate)},setsar=1";
    }

    private static string SoundChain(GraphSegment s, int? input, int rate, int track)
    {
        var r = rate.ToString(CultureInfo.InvariantCulture);
        var filters = new List<string>();
        string head;
        if (s.HasSound && input is { } index)
        {
            head = string.Create(CultureInfo.InvariantCulture, $"[{index}:a:{track}]");
            filters.AddRange(Lead(s, "atrim", "asetpts"));
            filters.Add($"aresample={r}");
            filters.Add("aformat=sample_fmts=fltp:channel_layouts=stereo");
            filters.Add("apad=whole_len=" + Samples(s.Length, rate));
        }
        else
        {
            head = $"anullsrc=r={r}:cl=stereo";
        }

        filters.Add("atrim=end_sample=" + Samples(s.Length, rate));
        filters.Add("asetpts=PTS-STARTPTS");
        if (s.FadeIn > 0)
        {
            filters.Add($"afade=t=in:st=0:d={Num(s.FadeIn)}");
        }

        if (s.FadeOut > 0)
        {
            filters.Add($"afade=t=out:st={Num(s.Length - s.FadeOut)}:d={Num(s.FadeOut)}");
        }

        return head + (head.StartsWith('[') ? "" : ",") + string.Join(',', filters);
    }

    private static string Silence(int rate, double gap) =>
        string.Create(CultureInfo.InvariantCulture, $"anullsrc=r={rate}:cl=stereo,atrim=end_sample={Samples(gap, rate)},asetpts=PTS-STARTPTS");

    /// <summary>
    /// Joins the segment streams in order: runs of cuts and gaps become one concat, a crossfade mixes the run so far with the next segment
    /// (xfade at the run's length minus the crossfade; acrossfade takes the end of the run by itself). A video concat gives its frames a
    /// microsecond time base, which xfade refuses: <paramref name="afterConcat"/> puts them back on the frame time base. Returns the label of the result.
    /// </summary>
    private static string Join(List<string> chains, string[] labels, IReadOnlyList<GraphJoin> joins, IReadOnlyList<GraphSegment> segments, string kind, Func<int, string> gapSource, string afterConcat)
    {
        var isVideo = kind == "v";
        var run = new List<string> { labels[0] };
        var runLength = segments[0].Length;
        var count = 0;
        string Flush()
        {
            if (run.Count == 1)
            {
                return run[0];
            }

            var label = $"[{kind}c{count++}]";
            chains.Add(string.Concat(run) + string.Create(CultureInfo.InvariantCulture, $"concat=n={run.Count}:v={(isVideo ? 1 : 0)}:a={(isVideo ? 0 : 1)}") + afterConcat + label);
            return label;
        }

        for (var i = 0; i < joins.Count; i++)
        {
            var join = joins[i];
            var nextLabel = labels[i + 1];
            if (join.Crossfade > 0)
            {
                var first = Flush();
                var label = $"[{kind}x{i}]";
                chains.Add(isVideo
                    ? $"{first}{nextLabel}xfade=transition=fade:duration={Num(join.Crossfade)}:offset={Num(runLength - join.Crossfade)}{label}"
                    : $"{first}{nextLabel}acrossfade=d={Num(join.Crossfade)}:c1=tri:c2=tri{label}");
                run = [label];
                runLength += segments[i + 1].Length - join.Crossfade;
                continue;
            }

            if (join.Gap > 0)
            {
                var gapLabel = $"[{kind}g{i}]";
                chains.Add(gapSource(i) + gapLabel);
                run.Add(gapLabel);
                runLength += join.Gap;
            }

            run.Add(nextLabel);
            runLength += segments[i + 1].Length;
        }

        return Flush();
    }
}
