using System.Globalization;

namespace SeekAndDecode.Core.Frames;

/// <summary>What Export frame as PNG writes (spec/50).</summary>
public enum FrameExportKind
{
    /// <summary>The current frame of one file (A, or B, or both as two files).</summary>
    OneFile,

    /// <summary>A and B scaled to A's height, placed left and right.</summary>
    SideBySide,

    /// <summary>The difference of A and B at A's size.</summary>
    Difference,
}

/// <summary>The PNG pixel format, chosen from the source: 16-bit for more than 8 bits, alpha kept when the source has it.</summary>
public enum PngPixelFormat
{
    Rgb24,
    Rgba,
    Rgb48,
    Rgba64,

    /// <summary>Alpha mask export (decision M4b-15): the alpha as grey, 8 or 16 bits.</summary>
    Gray8,
    Gray16,
}

public static class FrameExport
{
    /// <summary>
    /// spec/50: an 8-bit source gives an 8-bit PNG, 10/12/16-bit gives 16-bit; alpha is kept when the source has it (an unknown alpha is kept too:
    /// a NotchLC frame that is opaque simply comes out opaque).
    /// </summary>
    public static PngPixelFormat PixelFormatFor(int bitDepth, bool? hasAlpha)
    {
        var alpha = hasAlpha != false;
        return bitDepth > 8
            ? alpha ? PngPixelFormat.Rgba64 : PngPixelFormat.Rgb48
            : alpha ? PngPixelFormat.Rgba : PngPixelFormat.Rgb24;
    }

    /// <summary>Composites are 8-bit, RGBA if either side has alpha (spec/50).</summary>
    public static PngPixelFormat CompositePixelFormat(bool? alphaA, bool? alphaB) =>
        alphaA != false || alphaB != false ? PngPixelFormat.Rgba : PngPixelFormat.Rgb24;

    /// <summary>Alpha mask export (decision M4b-15): grey with the bit depth of the source; composites are 8-bit.</summary>
    public static PngPixelFormat AlphaMaskFormat(int bitDepth) => bitDepth > 8 ? PngPixelFormat.Gray16 : PngPixelFormat.Gray8;

    /// <summary><c>clip_f000150_alpha.png</c>: an alpha mask export is named apart from the picture of the same frame.</summary>
    public static string AlphaMaskName(string fileName) =>
        Path.GetFileNameWithoutExtension(fileName) + "_alpha" + Path.GetExtension(fileName);

    /// <summary>ffmpeg's name of the format.</summary>
    public static string FfmpegName(PngPixelFormat format) => format switch
    {
        PngPixelFormat.Rgba => "rgba",
        PngPixelFormat.Rgb48 => "rgb48be",
        PngPixelFormat.Rgba64 => "rgba64be",
        PngPixelFormat.Gray8 => "gray",
        PngPixelFormat.Gray16 => "gray16be",
        _ => "rgb24",
    };

    /// <summary><c>clip_f000150.png</c>: the source name without its extension and the 1-based frame number in 6 digits.</summary>
    public static string SingleName(string sourcePath, int frameNumber) =>
        string.Create(CultureInfo.InvariantCulture, $"{Path.GetFileNameWithoutExtension(sourcePath)}_f{frameNumber:000000}.png");

    /// <summary><c>A_vs_B_f000150-000152_sbs.png</c> or <c>..._diff.png</c>.</summary>
    public static string CompositeName(string sourceA, string sourceB, int frameA, int frameB, FrameExportKind kind) =>
        string.Create(
            CultureInfo.InvariantCulture,
            $"{Path.GetFileNameWithoutExtension(sourceA)}_vs_{Path.GetFileNameWithoutExtension(sourceB)}_f{frameA:000000}-{frameB:000000}_{(kind == FrameExportKind.Difference ? "diff" : "sbs")}.png");

    /// <summary>Never overwrite (spec/50): the name itself, or <c>name_2.png</c>, <c>name_3.png</c>... the first one free (decision R3-1).</summary>
    public static string FreeName(string fileName, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(exists);
        if (!exists(fileName))
        {
            return fileName;
        }

        var stem = Path.GetFileNameWithoutExtension(fileName);
        var extension = Path.GetExtension(fileName);
        for (var n = 2; ; n++)
        {
            var candidate = Conversion.OutputNaming.NumberedName(stem, n, extension);
            if (!exists(candidate))
            {
                return candidate;
            }
        }
    }

    /// <summary>Side by side: B scaled to A's height, keeping B's own proportions.</summary>
    public static PixelSize SideBySideSize(PixelSize a, PixelSize b) =>
        new(a.Width + Math.Max(1, (int)Math.Round((double)b.Width * a.Height / b.Height, MidpointRounding.AwayFromZero)), a.Height);

    /// <summary>The width of B inside a side by side composite.</summary>
    public static int SideBySideWidthOfB(PixelSize a, PixelSize b) => SideBySideSize(a, b).Width - a.Width;
}

/// <summary>
/// Custom export resolution with the aspect ratio locked to the source (spec/50): editing one side computes the other, rounded,
/// each side between 16 and 16384 pixels; upscaling is allowed.
/// </summary>
public static class LockedAspect
{
    public static PixelSize FromWidth(PixelSize source, int width)
    {
        var w = Math.Clamp(width, FrameGeometry.MinimumSide, FrameGeometry.MaximumSide);
        var h = (int)Math.Round((double)w * source.Height / source.Width, MidpointRounding.AwayFromZero);
        return new PixelSize(w, Math.Clamp(h, FrameGeometry.MinimumSide, FrameGeometry.MaximumSide));
    }

    public static PixelSize FromHeight(PixelSize source, int height)
    {
        var h = Math.Clamp(height, FrameGeometry.MinimumSide, FrameGeometry.MaximumSide);
        var w = (int)Math.Round((double)h * source.Width / source.Height, MidpointRounding.AwayFromZero);
        return new PixelSize(Math.Clamp(w, FrameGeometry.MinimumSide, FrameGeometry.MaximumSide), h);
    }
}
