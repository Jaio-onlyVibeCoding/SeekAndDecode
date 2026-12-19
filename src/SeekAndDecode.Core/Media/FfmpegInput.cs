namespace SeekAndDecode.Core.Media;

/// <summary>How ffmpeg and ffprobe must be told to read a file as it is named.</summary>
public static class FfmpegInput
{
    /// <summary>
    /// Image types ffmpeg reads as a numbered sequence, measured on the pinned build: <c>f%03d.png</c> next to <c>f001.png</c> reads <c>f001.png</c>, silently the wrong
    /// file, also with the <c>file:</c> prefix. Other types do not do it, and it is not given to them.
    /// </summary>
    private static readonly HashSet<string> SequenceImageExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".png", ".jpg", ".jpeg", ".bmp", ".tif", ".tiff", ".webp", ".tga", ".dpx", ".exr", ".jp2", ".hdr", ".ppm", ".pgm", ".pbm",
    };

    /// <summary>
    /// The options that go before the input so that this path means this one file. A % anywhere in the path counts, also in a folder name.
    /// The image reader is named too: ffprobe ignores <c>-pattern_type</c> when it picks another reader, ffmpeg stops with "Option pattern_type not found" (measured).
    /// </summary>
    public static IReadOnlyList<string> LiteralOptions(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path.Contains('%', StringComparison.Ordinal) && SequenceImageExtensions.Contains(Path.GetExtension(path)) ? ["-f", "image2", "-pattern_type", "none"] : [];
    }
}
