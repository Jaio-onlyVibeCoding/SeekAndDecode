using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Media;

/// <summary>
/// What the analysis of one file found (spec/40, spec/70). A value that the file does not have or that ffprobe does not report is null,
/// never 0: the list shows it empty.
/// </summary>
public sealed record MediaInfo
{
    /// <summary>What the streams say the file is: audio with cover art is audio, an .mp4 without video is audio.</summary>
    public MediaKind Kind { get; init; }

    /// <summary>Display name, e.g. "H.264", "HAP Q", "ProRes 4444", "DNxHR HQ".</summary>
    public string? VideoCodec { get; init; }

    /// <summary>Display name of the first audio track, e.g. "AAC", "PCM 16-bit".</summary>
    public string? AudioCodec { get; init; }

    /// <summary>Displayed width: rotation already applied (decision 2).</summary>
    public int? Width { get; init; }

    /// <summary>Displayed height: rotation already applied (decision 2).</summary>
    public int? Height { get; init; }

    /// <summary>Width as stored in the file.</summary>
    public int? CodedWidth { get; init; }

    /// <summary>Height as stored in the file.</summary>
    public int? CodedHeight { get; init; }

    /// <summary>Rotation metadata in degrees (0, 90, 180, 270).</summary>
    public int Rotation { get; init; }

    /// <summary>Displayed aspect ratio, e.g. "16:9" or "1.78:1".</summary>
    public string? AspectRatio { get; init; }

    /// <summary>Average frame rate in frames per second.</summary>
    public double? FrameRate { get; init; }

    /// <summary>The frame rate as ffprobe wrote it, e.g. "30000/1001".</summary>
    public string? FrameRateFraction { get; init; }

    /// <summary>The average and the nominal frame rate differ.</summary>
    public bool IsVariableFrameRate { get; init; }

    /// <summary>Nominal (highest) frame rate of a variable frame rate file.</summary>
    public double? NominalFrameRate { get; init; }

    /// <summary>Bits per second of the whole file.</summary>
    public long? Bitrate { get; init; }

    /// <summary>The container has no bitrate: derived from size and duration.</summary>
    public bool BitrateEstimated { get; init; }

    /// <summary>Sample rate of the first audio track in Hz.</summary>
    public int? SampleRate { get; init; }

    /// <summary>Channels of the first audio track.</summary>
    public int? AudioChannels { get; init; }

    public bool HasAudio { get; init; }

    /// <summary>A short description of each audio track after the first one.</summary>
    public EquatableArray<string> OtherAudioTracks { get; init; }

    /// <summary>Null when the file has no picture, or when <see cref="PixelFormatFromDecoderOnly"/> says it cannot be known.</summary>
    public bool? HasAlpha { get; init; }

    /// <summary>
    /// The pixel format comes from the decoder and says nothing about this file: the ffmpeg NotchLC decoder always
    /// reports 12 bit with alpha, on files with real transparency and on opaque ones alike.
    /// </summary>
    public bool PixelFormatFromDecoderOnly { get; init; }

    /// <summary>Bits per component of the picture; for audio-only files the bits per sample when the format has them.</summary>
    public int? BitDepth { get; init; }

    /// <summary>Null when the file does not say.</summary>
    public bool? IsInterlaced { get; init; }

    public double? DurationSeconds { get; init; }

    public long? DurationFrames { get; init; }

    /// <summary>The file has no frame count: round(duration x frame rate).</summary>
    public bool FramesEstimated { get; init; }
}
