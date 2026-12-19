using System.Globalization;
using System.Text.RegularExpressions;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Frames;

/// <summary>
/// Where ffmpeg starts reading to reach a frame, and how its output timestamps map back to the file's own.
/// Measured on the pinned build: without <c>-copyts</c>, output times are <c>file time - start time - seek</c>; with it, a seek on a file whose
/// start time is not 0 (MPEG-TS) drops every frame, so it is not used.
/// </summary>
public readonly record struct FrameSeek(double? SeekSeconds, double StartTime)
{
    /// <summary>Starts a little before the wanted time, so that rounding never skips the frame itself.</summary>
    public const double Margin = 0.0002;

    /// <summary>Seeks straight to a frame (ffmpeg goes to the keyframe before it and drops what comes earlier).</summary>
    public static FrameSeek To(double frameTime, double startTime)
    {
        var relative = frameTime - Margin - startTime;
        return new FrameSeek(relative > 0 ? Math.Round(relative, 6) : null, startTime);
    }

    /// <summary>The same frame, reached from further back: some containers (MPEG-TS) seek past the frame wanted.</summary>
    public FrameSeek EarlierBy(double seconds)
    {
        var earlier = (SeekSeconds ?? 0) - seconds;
        return this with { SeekSeconds = earlier > 0 ? Math.Round(earlier, 6) : null };
    }

    /// <summary>A file timestamp from the time of a frame that ffmpeg wrote.</summary>
    public double FileTime(double outputTime) => outputTime + (SeekSeconds ?? 0) + StartTime;

    /// <summary>The time in ffmpeg's output for a file timestamp: what <c>select</c> compares with.</summary>
    public double OutputTime(double fileTime) => fileTime - (SeekSeconds ?? 0) - StartTime;
}

/// <summary>Reads the lines that ffmpeg's <c>showinfo</c> filter writes on stderr: they say which frame each output frame is.</summary>
public static partial class ShowInfoLine
{
    /// <summary>"config in time_base: 1/12800": the unit of the pts that follow.</summary>
    public static bool TryParseTimeBase(string line, out long numerator, out long denominator)
    {
        numerator = 0;
        denominator = 0;
        var match = line is not null && line.Contains("showinfo", StringComparison.Ordinal) ? TimeBasePattern().Match(line) : Match.Empty;
        if (!match.Success
            || !long.TryParse(match.Groups[1].Value, NumberStyles.None, CultureInfo.InvariantCulture, out numerator)
            || !long.TryParse(match.Groups[2].Value, NumberStyles.None, CultureInfo.InvariantCulture, out denominator)
            || numerator <= 0 || denominator <= 0)
        {
            return false;
        }

        return true;
    }

    /// <summary>"n:   0 pts:    256 pts_time:0.02 ...": one frame passed. The pts is null when ffmpeg has none (NOPTS).</summary>
    public static bool TryParseFrame(string line, out long? pts)
    {
        pts = null;
        var match = line is not null && line.Contains("showinfo", StringComparison.Ordinal) ? FramePattern().Match(line) : Match.Empty;
        if (!match.Success)
        {
            return false;
        }

        if (long.TryParse(match.Groups[1].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var value))
        {
            pts = value;
        }

        return true;
    }

    [GeneratedRegex(@"config in time_base:\s*(\d+)/(\d+)")]
    private static partial Regex TimeBasePattern();

    [GeneratedRegex(@"\bn:\s*\d+\s+pts:\s*(-?\d+|NOPTS)")]
    private static partial Regex FramePattern();
}

/// <summary>The ffmpeg and ffprobe command lines of the Frame viewer, as argument arrays (never a shell string).</summary>
public static class FrameCommands
{
    /// <summary>The input: <c>file:</c> keeps a name from being read as a protocol or option, a % in an image name needs its own option.</summary>
    private static IEnumerable<string> Input(string path) => [.. FfmpegInput.LiteralOptions(path), "-i", "file:" + path];

    /// <summary>
    /// Every video packet of the first picture stream: presentation time, decoding time and flags, one line each, in decoding order.
    /// Reads the whole file but decodes nothing.
    /// </summary>
    public static IReadOnlyList<string> IndexArguments(string path) =>
        ["-v", "error", "-select_streams", "v:0", "-show_entries", "packet=pts_time,dts_time,flags", "-of", "csv=p=0", .. Input(path)];

    /// <summary>
    /// A decoder that runs on from a frame, writing raw BGRA frames of the given size to stdout and one showinfo line per frame to stderr.
    /// It stops only when stdout is no longer read or the process is ended, so stepping forward costs one frame.
    /// The first frame wanted is at <c>fromTime</c> (file time): earlier frames are dropped before conversion.
    /// </summary>
    public static IReadOnlyList<string> DecodeArguments(string path, FrameSeek seek, double fromTime, PixelSize size)
    {
        var filters = new List<string>();
        var threshold = seek.OutputTime(fromTime - FrameSeek.Margin);
        if (threshold > 0)
        {
            filters.Add(Select(threshold));
        }

        filters.Add("showinfo=checksum=0");
        filters.Add(Scale(size, "bicubic+accurate_rnd+full_chroma_int"));
        filters.Add("setsar=1");
        filters.Add("format=bgra");
        return
        [
            .. Head(),
            .. SeekOptions(seek, accurate: true),
            .. Input(path),
            "-map", "0:v:0", "-an", "-sn", "-dn",
            "-vf", string.Join(',', filters),
            "-fps_mode", "passthrough",
            "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1",
        ];
    }

    /// <summary>Timeline preview while dragging (spec/50): the keyframe near a time, small and fast.</summary>
    public static IReadOnlyList<string> PreviewArguments(string path, FrameSeek seek, PixelSize size) =>
    [
        .. Head(),
        .. SeekOptions(seek, accurate: false),
        .. Input(path),
        "-map", "0:v:0", "-an", "-sn", "-dn",
        "-frames:v", "1",
        "-vf", "showinfo=checksum=0," + Scale(size, "fast_bilinear") + ",setsar=1,format=bgra",
        "-f", "rawvideo", "-pix_fmt", "bgra", "pipe:1",
    ];

    /// <summary>One frame as PNG at a size, in a pixel format; ffmpeg never overwrites (<c>-n</c>). Alpha mask: the alpha alone as grey (decision M4b-15).</summary>
    public static IReadOnlyList<string> ExportArguments(string path, FrameSeek seek, double frameTime, PixelSize size, PngPixelFormat format, string output, bool alphaMask = false)
    {
        var filters = new List<string>();
        var threshold = seek.OutputTime(frameTime - FrameSeek.Margin);
        if (threshold > 0)
        {
            filters.Add(Select(threshold));
        }

        filters.Add("showinfo=checksum=0");
        filters.Add(Scale(size, ExportScaleFlags));
        filters.Add("setsar=1");
        if (alphaMask)
        {
            // An opaque or unknown source gets an opaque alpha: the mask is then white.
            filters.Add(format == PngPixelFormat.Gray16 ? "format=gbrap16le" : "format=gbrap");
            filters.Add("alphaextract");
        }

        filters.Add("format=" + FrameExport.FfmpegName(format));
        return
        [
            .. Head(),
            "-n",
            .. SeekOptions(seek, accurate: true),
            .. Input(path),
            "-map", "0:v:0", "-an", "-sn", "-dn",
            "-vf", string.Join(',', filters),
            "-frames:v", "1", "-fps_mode", "passthrough",
            "-c:v", "png", "-f", "image2", "-update", "1", output,
        ];
    }

    /// <summary>One side of a composite export: the file, how it is reached, the time of its frame and its displayed size.</summary>
    public sealed record CompositeSide(string Path, FrameSeek Seek, double FrameTime, PixelSize Size);

    /// <summary>
    /// Side by side (A and B at A's height) or difference (B scaled to A's size) as one PNG (spec/50), optionally scaled to <paramref name="output"/>.
    /// </summary>
    public static IReadOnlyList<string> CompositeArguments(
        CompositeSide a, CompositeSide b, FrameExportKind kind, PixelSize output, PngPixelFormat format, string file, bool alphaMask = false)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);
        var alpha = !alphaMask && format is PngPixelFormat.Rgba or PngPixelFormat.Rgba64;
        // Alpha mask: each side becomes its alpha as grey before it is placed or compared.
        var work = alphaMask ? "gbrap,alphaextract" : alpha ? "gbrap" : "gbrp";
        string graph;
        PixelSize natural;
        if (kind == FrameExportKind.Difference)
        {
            natural = a.Size;
            graph = $"{Side(0, a, a.Size, work)}[a];{Side(1, b, a.Size, work)}[b];[a][b]blend=all_mode=difference{(alpha ? ":c3_mode=lighten" : "")}[c]";
        }
        else
        {
            natural = FrameExport.SideBySideSize(a.Size, b.Size);
            var bSize = new PixelSize(FrameExport.SideBySideWidthOfB(a.Size, b.Size), a.Size.Height);
            graph = $"{Side(0, a, a.Size, work)}[a];{Side(1, b, bSize, work)}[b];[a][b]hstack=inputs=2[c]";
        }

        graph += ";[c]" + (output == natural ? "" : Scale(output, ExportScaleFlags) + ",") + "setsar=1,format=" + FrameExport.FfmpegName(format) + "[o]";
        return
        [
            .. Head(),
            "-n",
            .. SeekOptions(a.Seek, accurate: true),
            .. Input(a.Path),
            .. SeekOptions(b.Seek, accurate: true),
            .. Input(b.Path),
            "-filter_complex", graph,
            "-map", "[o]",
            "-frames:v", "1", "-fps_mode", "passthrough",
            "-c:v", "png", "-f", "image2", "-update", "1", file,
        ];
    }

    private const string ExportScaleFlags = "lanczos+accurate_rnd+full_chroma_int";

    private static string Side(int input, CompositeSide side, PixelSize size, string work)
    {
        var threshold = side.Seek.OutputTime(side.FrameTime - FrameSeek.Margin);
        var select = threshold > 0 ? Select(threshold) + "," : "";
        return $"[{input}:v:0]{select}trim=end_frame=1,setpts=0,{Scale(size, ExportScaleFlags)},setsar=1,format={work}";
    }

    private static string[] Head() => ["-hide_banner", "-nostdin", "-nostats", "-loglevel", "info"];

    private static IEnumerable<string> SeekOptions(FrameSeek seek, bool accurate)
    {
        if (seek.SeekSeconds is { } seconds)
        {
            yield return "-ss";
            yield return seconds.ToString("0.000000", CultureInfo.InvariantCulture);
            if (!accurate)
            {
                yield return "-noaccurate_seek";
            }
        }
    }

    private static string Select(double outputTime) => "select=gte(t\\," + outputTime.ToString("0.000000", CultureInfo.InvariantCulture) + ")";

    private static string Scale(PixelSize size, string flags) =>
        string.Create(CultureInfo.InvariantCulture, $"scale={size.Width}:{size.Height}:flags={flags}");
}
