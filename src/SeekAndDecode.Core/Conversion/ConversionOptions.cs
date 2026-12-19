using System.Globalization;
using System.Text.Json.Serialization;

namespace SeekAndDecode.Core.Conversion;

/// <summary>Where a function sits in the catalog (spec/65: grouped like Shutter Encoder's functions).</summary>
public enum FunctionCategory
{
    Audio,
    Image,
    EditingCodecs,
    OutputCodecs,
}

/// <summary>
/// The pluggable option groups (spec/65 rule 2): a function lists the groups it supports and the Render Queue panel shows their controls.
/// Output naming and parallel jobs belong to every job and are not listed here.
/// </summary>
public enum OptionGroup
{
    HapChunks,
    Mp4Quality,
    ProResProfile,

    /// <summary>Duration and frame rate when an image becomes a video.</summary>
    ImageToVideo,

    /// <summary>Frame rate of a video made from a video: the same as the source or another one (decision R2-8).</summary>
    VideoFrameRate,

    /// <summary>Shown only when a file has more than one audio track (decision M5-3).</summary>
    AudioTracks,
}

/// <summary>MP4 quality: exactly two levels (spec/60, decision 4).</summary>
public enum Mp4Quality
{
    Standard,
    Low,
}

/// <summary>ProRes profiles; the value is prores_ks' <c>-profile:v</c> number.</summary>
public enum ProResProfile
{
    Proxy = 0,
    Lt = 1,
    Standard = 2,
    Hq = 3,
    P4444 = 4,
    Xq = 5,
}

/// <summary>Audio tracks kept in a video output (decision M5-3).</summary>
public enum VideoAudioTracks
{
    First,
    All,
}

/// <summary>Audio tracks written to WAV (decision M5-3).</summary>
public enum WavAudioTracks
{
    First,

    /// <summary>One multichannel WAV, channels in track order.</summary>
    AllInOne,

    /// <summary>One WAV per track, names ending in _a1, _a2...</summary>
    OnePerTrack,
}

/// <summary>
/// The option values of a conversion (spec/65 rule 5: serialisable and versioned, so presets can be saved later).
/// Out-of-range values are brought back by <see cref="Normalized"/>, never refused.
/// </summary>
public sealed record ConversionOptions
{
    public const int CurrentVersion = 1;
    public const int MinHapChunks = 1;
    public const int MaxHapChunks = 64;
    public const int DefaultHapChunks = 4;
    public const double MinImageDurationSeconds = 0.1;
    public const double MaxImageDurationSeconds = 3600;

    public int Version { get; init; } = CurrentVersion;

    /// <summary>Off: one chunk (ffmpeg's own default).</summary>
    public bool HapChunksEnabled { get; init; }

    public int HapChunkCount { get; init; } = DefaultHapChunks;

    public Mp4Quality Mp4Quality { get; init; } = Mp4Quality.Standard;

    public ProResProfile ProResProfile { get; init; } = ProResProfile.Hq;

    public double ImageDurationSeconds { get; init; } = 1;

    /// <summary>A preset label ("25", "29.97") or a custom value; see <see cref="FrameRate.TryParse"/>.</summary>
    public string ImageFrameRate { get; init; } = "25";

    /// <summary>
    /// Frame rate of a video output made from a video (decision R2-8): "" keeps the source rate; otherwise a preset label or a custom
    /// value (<see cref="FrameRate.TryParse"/>): frames are dropped or repeated, the duration stays the same.
    /// </summary>
    public string VideoFrameRate { get; init; } = "";

    public VideoAudioTracks VideoAudioTracks { get; init; } = VideoAudioTracks.First;

    public WavAudioTracks WavAudioTracks { get; init; } = WavAudioTracks.First;

    /// <summary>The chunk count ffmpeg is asked for.</summary>
    [JsonIgnore]
    public int RequestedHapChunks => HapChunksEnabled ? Math.Clamp(HapChunkCount, MinHapChunks, MaxHapChunks) : 1;

    /// <summary>The image frame rate; 25 when the text is not a valid rate.</summary>
    [JsonIgnore]
    public FrameRate ImageRate => FrameRate.TryParse(ImageFrameRate, out var rate) ? rate : FrameRate.Default;

    /// <summary>The frame rate asked for video sources; null keeps the source rate (also for a text that is not a valid rate).</summary>
    [JsonIgnore]
    public FrameRate? VideoRate => FrameRate.TryParse(VideoFrameRate, out var rate) ? rate : null;

    public ConversionOptions Normalized() => this with
    {
        Version = CurrentVersion,
        HapChunkCount = Math.Clamp(HapChunkCount, MinHapChunks, MaxHapChunks),
        Mp4Quality = Enum.IsDefined(Mp4Quality) ? Mp4Quality : Mp4Quality.Standard,
        ProResProfile = Enum.IsDefined(ProResProfile) ? ProResProfile : ProResProfile.Hq,
        ImageDurationSeconds = double.IsFinite(ImageDurationSeconds)
            ? Math.Clamp(ImageDurationSeconds, MinImageDurationSeconds, MaxImageDurationSeconds)
            : 1,
        ImageFrameRate = ImageRate.Label,
        VideoFrameRate = VideoRate?.Label ?? "",
        VideoAudioTracks = Enum.IsDefined(VideoAudioTracks) ? VideoAudioTracks : VideoAudioTracks.First,
        WavAudioTracks = Enum.IsDefined(WavAudioTracks) ? WavAudioTracks : WavAudioTracks.First,
    };

    /// <summary>Frames of an image turned into video: round(duration x fps), at least 1 (spec/60).</summary>
    public long ImageFrameCount()
    {
        var normal = Normalized();
        return Math.Max(1, (long)Math.Round(normal.ImageDurationSeconds * normal.ImageRate.Value, MidpointRounding.AwayFromZero));
    }
}

/// <summary>MP4 mapping (spec/60, decision 4), kept as named constants.</summary>
public static class Mp4Settings
{
    public const int StandardCrf = 23;
    public const int StandardAudioKbps = 192;
    public const int LowCrf = 28;
    public const int LowAudioKbps = 128;
    public const string Preset = "medium";

    public static int Crf(Mp4Quality quality) => quality == Mp4Quality.Low ? LowCrf : StandardCrf;

    public static int AudioKbps(Mp4Quality quality) => quality == Mp4Quality.Low ? LowAudioKbps : StandardAudioKbps;

    /// <summary>H.265 (libx265) levels: about the quality of the H.264 levels in smaller files (decision M5e-2).</summary>
    public const int H265StandardCrf = 28;
    public const int H265LowCrf = 32;

    public static int H265Crf(Mp4Quality quality) => quality == Mp4Quality.Low ? H265LowCrf : H265StandardCrf;
}

/// <summary>An exact frame rate: NTSC rates are fractions (24000/1001), never rounded decimals (spec/60).</summary>
public readonly record struct FrameRate(int Numerator, int Denominator)
{
    public const double MinCustom = 1;
    public const double MaxCustom = 240;

    public static readonly FrameRate Default = new(25, 1);

    /// <summary>The presets offered for image to video, 25 being the default.</summary>
    public static readonly IReadOnlyList<FrameRate> Presets =
    [
        new(24000, 1001), new(24, 1), new(25, 1), new(30000, 1001), new(30, 1), new(50, 1), new(60000, 1001), new(60, 1),
    ];

    [JsonIgnore]
    public double Value => (double)Numerator / Denominator;

    /// <summary>"23.976", "25", "12.5": what the panel shows and the settings keep.</summary>
    [JsonIgnore]
    public string Label => Denominator == 1001
        ? Math.Round(Value, 3).ToString("0.###", CultureInfo.InvariantCulture)
        : Value.ToString("0.###", CultureInfo.InvariantCulture);

    /// <summary>What ffmpeg gets: "25", "24000/1001", "25/2".</summary>
    [JsonIgnore]
    public string Argument => Denominator == 1
        ? Numerator.ToString(CultureInfo.InvariantCulture)
        : string.Create(CultureInfo.InvariantCulture, $"{Numerator}/{Denominator}");

    /// <summary>
    /// A preset label (23.976, 29.97 and 59.94 become the NTSC fractions), a decimal with up to 3 decimals (dot or comma),
    /// or a fraction "n/d"; between 1 and 240 fps.
    /// </summary>
    public static bool TryParse(string? text, out FrameRate rate)
    {
        rate = Default;
        var input = (text ?? "").Trim().Replace(',', '.');
        if (input.Length == 0)
        {
            return false;
        }

        var preset = Presets.FirstOrDefault(p => p.Label == input || p.Argument == input);
        if (preset != default)
        {
            rate = preset;
            return true;
        }

        FrameRate candidate;
        var slash = input.IndexOf('/', StringComparison.Ordinal);
        if (slash > 0)
        {
            if (!int.TryParse(input[..slash], NumberStyles.None, CultureInfo.InvariantCulture, out var n)
                || !int.TryParse(input[(slash + 1)..], NumberStyles.None, CultureInfo.InvariantCulture, out var d) || d == 0)
            {
                return false;
            }

            candidate = Reduce(n, d);
        }
        else
        {
            if (!decimal.TryParse(input, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var value)
                || decimal.Round(value, 3) != value || value > 100_000)
            {
                return false;
            }

            candidate = Reduce((int)(value * 1000), 1000);
        }

        if (candidate.Value < MinCustom || candidate.Value > MaxCustom)
        {
            return false;
        }

        rate = candidate;
        return true;
    }

    private static FrameRate Reduce(int numerator, int denominator)
    {
        var gcd = Gcd(numerator, denominator);
        return gcd == 0 ? new FrameRate(numerator, denominator) : new FrameRate(numerator / gcd, denominator / gcd);
    }

    private static int Gcd(int a, int b) => b == 0 ? a : Gcd(b, a % b);
}
