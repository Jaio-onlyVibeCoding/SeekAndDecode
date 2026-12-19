using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Settings;

/// <summary>A named preset of the Slideshow Builder (decision M5e-5): the Sequence and Output settings, not the items nor the folder.</summary>
public sealed record SlideshowPreset(string Name, SlideshowDefaults Sequence, SlideshowOutput Output);

/// <summary>
/// The Slideshow Builder page (spec/57 "Settings"): the sequence defaults and the output are remembered, so is the output folder;
/// the file name is always proposed again. Named presets are listed in Settings > Slideshow.
/// </summary>
public sealed record SlideshowSettings
{
    public const int MaxFolderLength = 1024;
    public const int MaxPresetNameLength = 60;
    public const int MaxPresets = 50;

    /// <summary>The longest time a field takes (a day); lengths, fades, crossfades and gaps are kept between 0 and this.</summary>
    public const double MaxSeconds = 86_400;

    public static readonly IReadOnlyList<int> SampleRates = [44_100, 48_000, 96_000];
    public static readonly IReadOnlyList<int> WavBitDepths = [16, 24];
    public static readonly IReadOnlyList<int> Mp3Rates = [128, 192, 256, 320];
    public static readonly IReadOnlyList<int> AacRates = [128, 192, 256, 320];

    public SlideshowDefaults Sequence { get; init; } = new();

    public SlideshowOutput Output { get; init; } = new();

    public string OutputFolder { get; init; } = "";

    public EquatableArray<SlideshowPreset> Presets { get; init; }

    /// <summary>Values from an old or damaged file: unknown choices get the defaults, numbers are kept in range, presets are cleaned.</summary>
    public SlideshowSettings Normalized() => this with
    {
        Sequence = Normalize(Sequence),
        Output = Normalize(Output),
        OutputFolder = OutputFolder is null ? "" : OutputFolder.Length > MaxFolderLength ? OutputFolder[..MaxFolderLength] : OutputFolder,
        Presets = NormalizePresets(Presets),
    };

    public static EquatableArray<SlideshowPreset> NormalizePresets(IEnumerable<SlideshowPreset>? presets) => new(
        (presets ?? [])
            .Where(p => p is not null && !string.IsNullOrWhiteSpace(p.Name))
            .Select(p => new SlideshowPreset(CutName(p.Name), Normalize(p.Sequence), Normalize(p.Output)))
            .DistinctBy(p => p.Name, StringComparer.OrdinalIgnoreCase)
            .Take(MaxPresets));

    /// <summary>A preset name as kept: trimmed and at most <see cref="MaxPresetNameLength"/> characters.</summary>
    public static string CutName(string? name)
    {
        var trimmed = (name ?? "").Trim();
        return trimmed.Length > MaxPresetNameLength ? trimmed[..MaxPresetNameLength].TrimEnd() : trimmed;
    }

    public static SlideshowDefaults Normalize(SlideshowDefaults? sequence)
    {
        var s = sequence ?? new SlideshowDefaults();
        return s with
        {
            ImageSeconds = Seconds(s.ImageSeconds, SlideshowDefaults.DefaultImageSeconds),
            FadeInSeconds = Seconds(s.FadeInSeconds, 0),
            FadeOutSeconds = Seconds(s.FadeOutSeconds, 0),
            CrossfadeSeconds = Seconds(s.CrossfadeSeconds, 0),
            CrossfadeShape = Enum.IsDefined(s.CrossfadeShape) ? s.CrossfadeShape : CrossfadeShape.Dissolve,
            GapSeconds = Seconds(s.GapSeconds, 0),
            Fill = Enum.IsDefined(s.Fill) ? s.Fill : CanvasFill.Fit,
            FadesTo = Enum.IsDefined(s.FadesTo) ? s.FadesTo : FadeTarget.Transparent,
        };
    }

    public static SlideshowOutput Normalize(SlideshowOutput? output)
    {
        var o = output ?? new SlideshowOutput();
        var defaults = new SlideshowOutput();
        var rate = o.Rate.Denominator > 0 && o.Rate.Numerator > 0 && o.Rate.Value is >= FrameRate.MinCustom and <= FrameRate.MaxCustom ? o.Rate : FrameRate.Default;
        return o with
        {
            Kind = Enum.IsDefined(o.Kind) ? o.Kind : SlideshowOutputKind.Video,
            Width = Math.Clamp(o.Width, SlideshowOutput.MinCanvas, SlideshowOutput.MaxCanvas),
            Height = Math.Clamp(o.Height, SlideshowOutput.MinCanvas, SlideshowOutput.MaxCanvas),
            Rate = rate,
            VideoFunction = SlideshowCodecs.Find(o.VideoFunction)?.Id ?? defaults.VideoFunction,
            CodecOptions = (o.CodecOptions ?? new ConversionOptions()).Normalized(),
            SampleRate = SampleRates.Contains(o.SampleRate) ? o.SampleRate : SlideshowOutput.DefaultSampleRate,
            AudioFormat = Enum.IsDefined(o.AudioFormat) ? o.AudioFormat : SlideshowAudioFormat.Wav,
            WavBits = WavBitDepths.Contains(o.WavBits) ? o.WavBits : defaults.WavBits,
            Mp3Kbps = Mp3Rates.Contains(o.Mp3Kbps) ? o.Mp3Kbps : defaults.Mp3Kbps,
            AacKbps = AacRates.Contains(o.AacKbps) ? o.AacKbps : defaults.AacKbps,
        };
    }

    private static double Seconds(double value, double fallback) => double.IsFinite(value) ? Math.Clamp(value, 0, MaxSeconds) : fallback;
}
