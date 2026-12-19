using SeekAndDecode.Core.Collections;

namespace SeekAndDecode.Core.Settings;

/// <summary>Accepted file types for import (spec/30): lower-case extensions without the dot.</summary>
public sealed record ImportSettings
{
    public static readonly EquatableArray<string> DefaultVideoExtensions = new(
    [
        "mp4", "m4v", "mov", "qt", "mkv", "webm", "avi", "wmv", "asf", "mxf", "mpg", "mpeg", "m2v", "m2ts", "mts", "ts",
        "vob", "flv", "f4v", "3gp", "3g2", "ogv", "dv", "divx", "rm", "rmvb", "y4m",
    ]);

    public static readonly EquatableArray<string> DefaultImageExtensions = new(
    [
        "png", "jpg", "jpeg", "jpe", "bmp", "tif", "tiff", "gif", "webp", "tga", "dpx", "exr", "psd", "heic", "heif", "avif",
        "jp2", "ico", "hdr", "ppm", "pgm", "pbm",
    ]);

    public static readonly EquatableArray<string> DefaultAudioExtensions = new(
    [
        "wav", "wave", "bwf", "rf64", "w64", "mp3", "mp2", "aac", "m4a", "flac", "ogg", "oga", "opus", "wma", "aif", "aiff",
        "aifc", "ac3", "eac3", "dts", "mka", "amr", "au", "caf",
    ]);

    public EquatableArray<string> VideoExtensions { get; init; } = DefaultVideoExtensions;

    public EquatableArray<string> ImageExtensions { get; init; } = DefaultImageExtensions;

    public EquatableArray<string> AudioExtensions { get; init; } = DefaultAudioExtensions;

    /// <summary>Most saved paths kept; older entries beyond this are dropped.</summary>
    public const int MaxSavedPaths = 50;

    /// <summary>Paths saved from File > Import path (spec/30), offered there in the "Saved paths" list. Paths only, never credentials.</summary>
    public EquatableArray<string> SavedPaths { get; init; }

    /// <summary>Trimmed, without empty entries or duplicates (case-insensitive, first kept), at most <see cref="MaxSavedPaths"/>.</summary>
    public static EquatableArray<string> NormalizeSavedPaths(IEnumerable<string?>? paths) =>
        new((paths ?? [])
            .Select(p => (p ?? "").Trim())
            .Where(p => p.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Take(MaxSavedPaths));

    /// <summary>Lower-case, dot-less, trimmed, without duplicates or empty entries.</summary>
    public static EquatableArray<string> NormalizeExtensions(IEnumerable<string>? extensions) =>
        new((extensions ?? [])
            .Select(e => (e ?? "").Trim().TrimStart('.', '*').ToLowerInvariant())
            .Where(e => e.Length > 0 && e.All(c => char.IsLetterOrDigit(c) || c is '_' or '-'))
            .Distinct(StringComparer.Ordinal));
}
