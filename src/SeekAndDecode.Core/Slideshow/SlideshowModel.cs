using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using System.Text.Json.Serialization;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Slideshow;

/// <summary>What a slideshow writes (spec/57 "Output settings").</summary>
public enum SlideshowOutputKind
{
    Video,
    Audio,
}

/// <summary>How a picture fills the canvas (spec/57).</summary>
public enum CanvasFill
{
    Fit,
    PixelPerfect,
    Stretch,
    ClipHorizontal,
    ClipVertical,
}

/// <summary>The picture of a crossfade (decision M5e-1); the sound is always a plain crossfade.</summary>
public enum CrossfadeShape
{
    Dissolve,
    DipToBackground,
}

/// <summary>Where fades, dips and gaps go when the background is transparent (decision M5e-3).</summary>
public enum FadeTarget
{
    Transparent,
    Black,
}

/// <summary>The formats of an audio export (spec/57).</summary>
public enum SlideshowAudioFormat
{
    Wav,
    Mp3,
    Aac,
}

/// <summary>The defaults of the whole sequence; an item's <see cref="SlideshowOverrides"/> replace any of them.</summary>
public sealed record SlideshowDefaults
{
    public const double DefaultImageSeconds = 5;

    public double ImageSeconds { get; init; } = DefaultImageSeconds;

    public double FadeInSeconds { get; init; }

    public double FadeOutSeconds { get; init; }

    public double CrossfadeSeconds { get; init; }

    public CrossfadeShape CrossfadeShape { get; init; } = CrossfadeShape.Dissolve;

    public double GapSeconds { get; init; }

    public CanvasFill Fill { get; init; } = CanvasFill.Fit;

    public FadeTarget FadesTo { get; init; } = FadeTarget.Transparent;
}

/// <summary>
/// An item's "Own settings" (spec/57): null = the sequence default. Crossfade, its shape and the gap belong to the join AFTER the item.
/// <see cref="LengthSeconds"/> is the image duration, or a shorter length for a video or an audio file (it plays from its start).
/// </summary>
public sealed record SlideshowOverrides
{
    public double? LengthSeconds { get; init; }

    public double? FadeInSeconds { get; init; }

    public double? FadeOutSeconds { get; init; }

    public double? CrossfadeSeconds { get; init; }

    public CrossfadeShape? CrossfadeShape { get; init; }

    public double? GapSeconds { get; init; }

    public CanvasFill? Fill { get; init; }

    public FadeTarget? FadesTo { get; init; }

    [JsonIgnore]
    public bool IsEmpty => this == new SlideshowOverrides();
}

/// <summary>One item of the sequence: a listed file, what its analysis found, and its own settings.</summary>
public sealed record SlideshowItem(string Path, MediaProbeState State, MediaInfo? Info, SlideshowOverrides? Own = null)
{
    public SlideshowOverrides Settings => Own ?? new SlideshowOverrides();

    /// <summary>The file's kind once it is analysed.</summary>
    public MediaKind? Kind => State == MediaProbeState.Done ? Info?.Kind : null;
}

/// <summary>The output of a slideshow (spec/57 "Output settings", defaults of decision M5e-1).</summary>
public sealed record SlideshowOutput
{
    public const int MinCanvas = 16;
    public const int MaxCanvas = 16384;
    public const int DefaultSampleRate = 48_000;

    public SlideshowOutputKind Kind { get; init; } = SlideshowOutputKind.Video;

    public int Width { get; init; } = 1920;

    public int Height { get; init; } = 1080;

    public FrameRate Rate { get; init; } = FrameRate.Default;

    /// <summary>The background colour; null = transparent (decision M5e-3).</summary>
    public Rgb? Background { get; init; } = new Rgb(0, 0, 0);

    /// <summary>A video function of the conversion catalog (spec/60): HAP, HAP Alpha, HAP Q, ProRes, MP4 H.264 / H.265.</summary>
    public string VideoFunction { get; init; } = HapFunction.Hap;

    /// <summary>The codec's own option (HAP chunks, ProRes profile, MP4 quality); the other fields are not used.</summary>
    public ConversionOptions CodecOptions { get; init; } = new();

    public bool EmbedAudio { get; init; } = true;

    public int SampleRate { get; init; } = DefaultSampleRate;

    public SlideshowAudioFormat AudioFormat { get; init; } = SlideshowAudioFormat.Wav;

    /// <summary>WAV bit depth: 16 (default) or 24.</summary>
    public int WavBits { get; init; } = 16;

    public int Mp3Kbps { get; init; } = 320;

    public int AacKbps { get; init; } = 256;

    /// <summary>Audio export: images and silent video give silence unless this is on (spec/57).</summary>
    public bool SkipItemsWithoutAudio { get; init; }

    [JsonIgnore]
    public bool IsTransparent => Background is null;

    /// <summary>The extension of the file written: the codec's for video, .wav / .mp3 / .m4a for audio.</summary>
    [JsonIgnore]
    public string Extension => Kind == SlideshowOutputKind.Audio
        ? AudioFormat switch { SlideshowAudioFormat.Mp3 => ".mp3", SlideshowAudioFormat.Aac => ".m4a", _ => ".wav" }
        : ConversionCatalog.Find(VideoFunction)?.Extension ?? ".mov";
}
