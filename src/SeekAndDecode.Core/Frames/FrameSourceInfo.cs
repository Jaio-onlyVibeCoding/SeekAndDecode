namespace SeekAndDecode.Core.Frames;

/// <summary>What the Frame viewer needs to know about the picture of one file before decoding it (spec/50 "Frame viewer").</summary>
public sealed record FrameSourceInfo
{
    /// <summary>Width as stored in the file.</summary>
    public int CodedWidth { get; init; }

    /// <summary>Height as stored in the file.</summary>
    public int CodedHeight { get; init; }

    /// <summary>Sample (pixel) aspect ratio; 1:1 when the file does not say.</summary>
    public int SampleAspectNumerator { get; init; } = 1;

    public int SampleAspectDenominator { get; init; } = 1;

    /// <summary>Rotation metadata in degrees (0, 90, 180, 270); ffmpeg applies it when decoding.</summary>
    public int Rotation { get; init; }

    /// <summary>True: the stream has an alpha channel. Null: it cannot be known (NotchLC, decision M4b-2).</summary>
    public bool? HasAlpha { get; init; }

    /// <summary>Bits per component; 8 when the file does not say.</summary>
    public int BitDepth { get; init; } = 8;

    /// <summary>The container start time in seconds: ffmpeg's -ss counts from here, and output timestamps start here.</summary>
    public double StartTime { get; init; }

    public double? DurationSeconds { get; init; }

    /// <summary>Average frames per second; null for a still image or when the file does not say.</summary>
    public double? FrameRate { get; init; }

    public bool IsImage { get; init; }

    /// <summary>The size shown on screen and written to an export: non-square pixels and rotation applied (decision 2).</summary>
    public PixelSize DisplaySize => FrameGeometry.DisplaySize(CodedWidth, CodedHeight, SampleAspectNumerator, SampleAspectDenominator, Rotation);

    /// <summary>The alpha view modes are offered (spec/50; decision M4b-2: also when not known).</summary>
    public bool AlphaModesAvailable => HasAlpha != false;
}

public readonly record struct PixelSize(int Width, int Height)
{
    public long Bytes => (long)Width * Height * 4;

    public override string ToString() => $"{Width}x{Height}";
}

public static class FrameGeometry
{
    public const int MinimumSide = 16;
    public const int MaximumSide = 16384;

    /// <summary>
    /// Non-square pixels widen or narrow the picture (ffmpeg's own convention, <c>iw*sar</c>), then a quarter turn swaps the sides.
    /// </summary>
    public static PixelSize DisplaySize(int codedWidth, int codedHeight, int sarNumerator, int sarDenominator, int rotation)
    {
        var width = Math.Max(1, codedWidth);
        var height = Math.Max(1, codedHeight);
        if (sarNumerator > 0 && sarDenominator > 0 && sarNumerator != sarDenominator)
        {
            width = Math.Max(1, (int)Math.Round((double)width * sarNumerator / sarDenominator, MidpointRounding.AwayFromZero));
        }

        return rotation is 90 or 270 ? new PixelSize(height, width) : new PixelSize(width, height);
    }

    /// <summary>Scales a size to fit inside a box keeping its proportions; never larger than the size itself, never below 1 pixel.</summary>
    public static PixelSize FitInside(PixelSize size, int maxWidth, int maxHeight)
    {
        var scale = Math.Min(1.0, Math.Min((double)maxWidth / size.Width, (double)maxHeight / size.Height));
        return new PixelSize(Math.Max(1, (int)Math.Round(size.Width * scale)), Math.Max(1, (int)Math.Round(size.Height * scale)));
    }
}
