using System.Globalization;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Cutter;

/// <summary>The texts and names of the Cutter page (spec/59): pure, tested without the UI.</summary>
public static class CutterPage
{
    public const string SendTip = "Open this file in the Cutter";
    public const string NoSoundOrVideoTip = "The Cutter cuts video and audio files, not images";

    /// <summary>"Send to Cutter" in the Actions column and the right click menu of the Files page: video and audio files.</summary>
    public static Tools.ToolAction Send(MediaKind kind) => kind == MediaKind.Image ? new(false, NoSoundOrVideoTip) : new(true, SendTip);

    public const string ReplacesSource = "The output would replace the file being cut: choose another name or folder.";
    public const string NotReadable = "This file cannot be cut: it is not a finished analysis of a video or an audio file.";

    /// <summary>The cursor or a mark: hh:mm:ss:ff, frames at the file's rate for a video, hundredths for sound (<see cref="CutTime"/>). Seconds since the first frame.</summary>
    public static string Time(double seconds, CutSource? source) => CutTime.Format(seconds, source);

    /// <summary>A length of the parts table: as <see cref="Time"/>.</summary>
    public static string Length(double seconds, CutSource? source) => Time(Math.Max(0, seconds), source);

    /// <summary>"clip_cut": the name proposed for a file and a suffix (decision M5f-7).</summary>
    public static string ProposedName(string sourcePath, string? suffix) =>
        Path.GetFileNameWithoutExtension(sourcePath ?? "") + (suffix ?? "").Trim();

    /// <summary>The written name: the typed name and the extension (a typed extension that is the same is not doubled), "_part01"... for each part.</summary>
    public static string FileName(string name, string extension, int? part = null)
    {
        ArgumentNullException.ThrowIfNull(extension);
        var trimmed = (name ?? "").Trim();
        if (trimmed.EndsWith(extension, StringComparison.OrdinalIgnoreCase))
        {
            trimmed = trimmed[..^extension.Length];
        }

        var partText = part is { } p ? string.Create(CultureInfo.InvariantCulture, $"_part{p + 1:00}") : "";
        return trimmed + partText + extension;
    }

    /// <summary>The folder written to: the source's folder or the chosen one; null when none is chosen.</summary>
    public static string? Folder(string sourcePath, bool saveInSourceFolder, string? chosen)
    {
        var folder = saveInSourceFolder ? Path.GetDirectoryName(sourcePath) : chosen?.Trim();
        return string.IsNullOrWhiteSpace(folder) ? null : folder;
    }

    /// <summary>Every output path: one, or one per part with "Each part as its own file".</summary>
    public static IReadOnlyList<string> OutputPaths(string folder, string name, string extension, int parts, bool eachPart)
    {
        ArgumentNullException.ThrowIfNull(folder);
        return eachPart
            ? [.. Enumerable.Range(0, Math.Max(0, parts)).Select(i => Path.Combine(folder, FileName(name, extension, i)))]
            : [Path.Combine(folder, FileName(name, extension))];
    }

    /// <summary>Why an output cannot be written at one of these paths: it is the file being cut (never replaced, also with Allow overwriting on).</summary>
    public static string? ReplacesTheSource(string sourcePath, IEnumerable<string> outputPaths) =>
        (outputPaths ?? []).Any(p => PathKey.AreEqual(p, sourcePath)) ? ReplacesSource : null;

    /// <summary>"3 parts  ·  total 00:01:23:10" (each part: "3 files  ·  00:01:23:10 in all").</summary>
    public static string Summary(CutTimeline timeline, CutSource source)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var count = timeline.Entries.Count;
        if (count == 0)
        {
            return "";
        }

        var total = Time(timeline.TotalSeconds, source);
        return timeline.EachPart
            ? string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "file" : "files")}  ·  {total} in all")
            : string.Create(CultureInfo.InvariantCulture, $"{count} {(count == 1 ? "part" : "parts")}  ·  total {total}");
    }

    /// <summary>The join of a table row: "Default", or the part's own join.</summary>
    public static string JoinLabel(CutJoinKind kind) => kind switch
    {
        CutJoinKind.Crossfade => "Crossfade",
        CutJoinKind.FadeOutIn => "Fade out + fade in",
        _ => "Cut",
    };

    /// <summary>The seconds of a step key: a frame (or 10 ms for sound), one second with Shift (decision M5f-8).</summary>
    public static double AudioStep(bool shift) => shift ? 1 : 0.01;

    /// <summary>Where a step of the cursor lands on a file without frames, kept inside the file.</summary>
    public static double Step(double position, double step, int direction, double? duration)
    {
        var to = position + (direction * step);
        return Math.Clamp(Math.Round(to, 6), 0, duration is { } d && d > 0 ? d : double.MaxValue);
    }

    public const string PreviewTip = "Play the kept parts in order in mpv, straight from the file (nothing is rendered). Joins play as plain cuts: crossfades and fades are not shown.";

    /// <summary>
    /// "Preview in player" (decision M5f-3): an mpv EDL that plays <paramref name="parts"/> of the file in order, each as (seconds where it starts in the file's own timestamps, which is what mpv's EDL reads: the
    /// container start time plus ffmpeg's seek; length). Each path is given with its length in bytes (<c>%n%</c>), so commas, semicolons and any
    /// character in a name are safe.
    /// </summary>
    public static string PreviewUrl(string path, IEnumerable<(double Seek, double Length)> parts)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        ArgumentNullException.ThrowIfNull(parts);
        var file = string.Create(CultureInfo.InvariantCulture, $"%{System.Text.Encoding.UTF8.GetByteCount(path)}%{path}");
        return "edl://" + string.Join(";", parts.Where(p => p.Length > 0).Select(p =>
            string.Create(CultureInfo.InvariantCulture, $"{file},start={Math.Max(0, p.Seek):0.######},length={p.Length:0.######}")));
    }
}
