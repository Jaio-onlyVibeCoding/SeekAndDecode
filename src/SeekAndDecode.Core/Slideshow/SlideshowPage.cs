using System.Globalization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Renaming;

namespace SeekAndDecode.Core.Slideshow;

/// <summary>A canvas size offered on the Slideshow page; <see cref="Width"/> 0 is "Custom".</summary>
public sealed record CanvasPreset(int Width, int Height, string Label)
{
    public bool IsCustom => Width == 0;
}

/// <summary>What the Slideshow Builder page shows and checks (spec/57): times, kinds, canvas presets, the output file name. Pure, no I/O.</summary>
public static class SlideshowPage
{
    public const string DefaultFileName = "slideshow";

    public static readonly IReadOnlyList<CanvasPreset> CanvasPresets =
    [
        new(1280, 720, "1280 x 720 (HD)"),
        new(1920, 1080, "1920 x 1080 (Full HD)"),
        new(2560, 1440, "2560 x 1440 (QHD)"),
        new(3840, 2160, "3840 x 2160 (4K UHD)"),
        new(4096, 2160, "4096 x 2160 (DCI 4K)"),
        new(1080, 1920, "1080 x 1920 (vertical)"),
        new(1080, 1080, "1080 x 1080 (square)"),
        new(0, 0, "Custom"),
    ];

    /// <summary>The preset of a size, or Custom.</summary>
    public static CanvasPreset PresetOf(int width, int height) =>
        CanvasPresets.FirstOrDefault(p => p.Width == width && p.Height == height) ?? CanvasPresets[^1];

    /// <summary>
    /// "00:01:23:10": a time of the output as hh:mm:ss:ff at the output frame rate (decision M5e-7); "-" when it is not known.
    /// Frames are counted at the real rate and shown with the whole-number base (non-drop: 29.97 counts 30 a second, 23.976 counts 24).
    /// </summary>
    public static string Time(double? seconds, FrameRate rate)
    {
        if (seconds is not { } value || !double.IsFinite(value))
        {
            return "-";
        }

        var fps = rate.Denominator > 0 && rate.Value is >= FrameRate.MinCustom and <= FrameRate.MaxCustom ? rate.Value : FrameRate.Default.Value;
        long nominal = Math.Max(1, (int)Math.Round(fps, MidpointRounding.AwayFromZero));
        var frames = (long)Math.Round(Math.Max(0, value) * fps, MidpointRounding.AwayFromZero);
        var whole = frames / nominal;
        return string.Create(CultureInfo.InvariantCulture, $"{whole / 3600:00}:{whole % 3600 / 60:00}:{whole % 60:00}:{frames % nominal:00}");
    }

    /// <summary>
    /// The join after an item as used in the output (spec/57 "the row shows the times used"), for the row's tooltip; null when the item has no join after it.
    /// </summary>
    public static string? JoinText(TimelineEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.CrossfadeAfter > 0)
        {
            var shape = entry.ShapeAfter == CrossfadeShape.DipToBackground ? "dip to background" : "dissolve";
            return $"Join after it: crossfade {SlideshowTimelineBuilder.Seconds(entry.CrossfadeAfter)} ({shape}).";
        }

        return entry.GapAfter > 0 ? $"Join after it: gap {SlideshowTimelineBuilder.Seconds(entry.GapAfter)}." : null;
    }

    /// <summary>
    /// A note when the crossfade or gap used after an item is not the one typed, because times go to whole frames
    /// ("Crossfade 0.48 s used (typed 0.5 s): whole frames"); null when they are the same.
    /// </summary>
    public static string? RoundingNote(TimelineEntry entry, double typedCrossfade, double typedGap)
    {
        ArgumentNullException.ThrowIfNull(entry);
        const double Tolerance = 1e-9;
        if (entry.CrossfadeAfter > 0 && Math.Abs(entry.CrossfadeAfter - typedCrossfade) > Tolerance)
        {
            return $"Crossfade {SlideshowTimelineBuilder.Seconds(entry.CrossfadeAfter)} used (typed {SlideshowTimelineBuilder.Seconds(typedCrossfade)}): whole frames";
        }

        return entry.GapAfter > 0 && typedGap > 0 && Math.Abs(entry.GapAfter - typedGap) > Tolerance
            ? $"Gap {SlideshowTimelineBuilder.Seconds(entry.GapAfter)} used (typed {SlideshowTimelineBuilder.Seconds(typedGap)}): whole frames"
            : null;
    }

    /// <summary>The Type column: Video, Image, Audio, or what is known before the analysis.</summary>
    public static string KindLabel(SlideshowItem item)
    {
        ArgumentNullException.ThrowIfNull(item);
        return item.State switch
        {
            MediaProbeState.Done => item.Info?.Kind switch
            {
                MediaKind.Video => "Video",
                MediaKind.Image => "Image",
                MediaKind.Audio => "Audio",
                _ => "?",
            },
            MediaProbeState.Pending => "Analysing...",
            MediaProbeState.Failed or MediaProbeState.TimedOut => "Unreadable",
            _ => "Not analysed",
        };
    }

    /// <summary>Why the typed name (without extension) cannot be the output's name, or null.</summary>
    public static string? ValidateFileName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        return trimmed.Length == 0 ? "Type a file name" : RenamePlanner.ValidateName(trimmed);
    }

    /// <summary>The name of the file written: the typed name and the extension of the output (a typed extension that is the same is not doubled).</summary>
    public static string FileName(string name, SlideshowOutput output)
    {
        ArgumentNullException.ThrowIfNull(output);
        var trimmed = (name ?? "").Trim();
        var extension = output.Extension;
        return trimmed.EndsWith(extension, StringComparison.OrdinalIgnoreCase) ? trimmed : trimmed + extension;
    }

    /// <summary>
    /// Why the output cannot be written at <paramref name="outputPath"/>: it is one of the slideshow's own files, which must never be replaced
    /// (CLAUDE.md, decision R2-1: never the source of a running job, also with Allow overwriting files on). Null when it is another file.
    /// </summary>
    public static string? ReplacesAnItem(IEnumerable<string> itemPaths, string outputPath)
    {
        ArgumentNullException.ThrowIfNull(itemPaths);
        ArgumentNullException.ThrowIfNull(outputPath);
        return itemPaths.Any(p => Paths.PathKey.AreEqual(p, outputPath))
            ? $"The output {Path.GetFileName(outputPath)} is a file of this slideshow: choose another name or folder"
            : null;
    }

    /// <summary>"12 items · total 00:01:23:10": the summary under the table, times as hh:mm:ss:ff at the output rate.</summary>
    public static string Summary(SlideshowTimeline timeline, FrameRate rate)
    {
        ArgumentNullException.ThrowIfNull(timeline);
        var count = timeline.Entries.Count;
        var skipped = timeline.Entries.Count(e => e.Skipped);
        var items = count == 1 ? "1 item" : string.Create(CultureInfo.InvariantCulture, $"{count} items");
        var skippedText = skipped > 0 ? string.Create(CultureInfo.InvariantCulture, $" ({skipped} skipped)") : "";
        return $"{items}{skippedText}  ·  total {Time(timeline.TotalSeconds, rate)}";
    }
}
