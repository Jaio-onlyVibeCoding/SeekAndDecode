using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Slideshow;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Cutter;

/// <summary>The export settings of the Cutter page (spec/59); serialisable.</summary>
public sealed record CutExport
{
    public const string DefaultSuffix = "_cut";

    /// <summary>"Each part as its own file" (name_part01...): one job per part.</summary>
    public bool EachPart { get; init; }

    /// <summary>A video exported as sound only.</summary>
    public bool AudioOnly { get; init; }

    /// <summary>Every audio track instead of the first, when the output can carry them (video outputs).</summary>
    public bool AllAudioTracks { get; init; }

    /// <summary>The source's own format when the catalog can write it (decision M5f-1).</summary>
    public bool SameAsSource { get; init; } = true;

    /// <summary>
    /// The format chosen when <see cref="SameAsSource"/> is off: the Slideshow Output card's fields (decision M5f-1). Its size, rate and
    /// background are not used: the Cutter takes them from the source.
    /// </summary>
    public SlideshowOutput Format { get; init; } = new() { VideoFunction = ProResFunction.ProRes };
}

/// <summary>The output format of a cut (decision M5f-1): pure.</summary>
public static class CutFormats
{
    /// <summary>The output is sound only: an audio source, or a video with "Audio only".</summary>
    public static bool IsAudioOutput(CutSource source, CutExport export)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(export);
        return source.Kind == MediaKind.Audio || export.AudioOnly;
    }

    /// <summary>The source's own format in the catalog: HAP kinds, ProRes profiles, H.264, HEVC, WAV, MP3, AAC; otherwise ProRes (HQ, 4444 with alpha) or WAV.</summary>
    public static SlideshowOutput SameAsSource(CutSource source, bool audioOutput)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (audioOutput)
        {
            var codec = source.AudioCodec ?? "";
            return new SlideshowOutput
            {
                Kind = SlideshowOutputKind.Audio,
                AudioFormat = codec switch
                {
                    "MP3" => SlideshowAudioFormat.Mp3,
                    "AAC" => SlideshowAudioFormat.Aac,
                    _ => SlideshowAudioFormat.Wav,
                },
                WavBits = codec.Contains("24", StringComparison.Ordinal) || codec.Contains("32", StringComparison.Ordinal) ? 24 : 16,
            };
        }

        var video = source.VideoCodec ?? "";
        var (function, profile) = video switch
        {
            "HAP" => (HapFunction.Hap, (ProResProfile?)null),
            "HAP Alpha" or "HAP Q Alpha" or "HAP Alpha Only" => (HapFunction.HapAlpha, null),
            "HAP Q" => (HapFunction.HapQ, null),
            "H.264" => (Mp4Function.H264, null),
            "HEVC" => (Mp4Function.H265, null),
            "ProRes 422 Proxy" => (ProResFunction.ProRes, ProResProfile.Proxy),
            "ProRes 422 LT" => (ProResFunction.ProRes, ProResProfile.Lt),
            "ProRes 422" => (ProResFunction.ProRes, ProResProfile.Standard),
            "ProRes 4444 XQ" => (ProResFunction.ProRes, ProResProfile.Xq),
            "ProRes 4444" => (ProResFunction.ProRes, ProResProfile.P4444),
            _ => (ProResFunction.ProRes, source.HasAlpha ? ProResProfile.P4444 : ProResProfile.Hq),
        };
        return new SlideshowOutput { VideoFunction = function, CodecOptions = new ConversionOptions { ProResProfile = profile ?? ProResProfile.Hq } };
    }

    /// <summary>
    /// The output the export writes: the chosen or the source's format, at the source's size (rounded up to the codec's steps), rate and
    /// sample rate; transparent when the source and the codec both have alpha, black otherwise.
    /// </summary>
    public static SlideshowOutput Effective(CutSource source, CutExport export)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(export);
        var audio = IsAudioOutput(source, export);
        var chosen = export.SameAsSource ? SameAsSource(source, audio) : export.Format with { Kind = audio ? SlideshowOutputKind.Audio : SlideshowOutputKind.Video };
        var sampleRate = source.SampleRate is { } rate and > 0 ? rate : SlideshowOutput.DefaultSampleRate;
        if (audio)
        {
            return chosen with { Kind = SlideshowOutputKind.Audio, SampleRate = sampleRate };
        }

        var output = chosen with
        {
            Kind = SlideshowOutputKind.Video,
            Rate = source.Rate ?? FrameRate.Default,
            EmbedAudio = source.HasAudio,
            SampleRate = sampleRate,
        };
        var (x, y) = SlideshowCodecs.SizeStep(output);
        var (w, h) = SlideshowCodecs.Fit(Math.Max(source.Width, SlideshowOutput.MinCanvas), Math.Max(source.Height, SlideshowOutput.MinCanvas), x, y);
        return output with { Width = w, Height = h, Background = source.HasAlpha && SlideshowCodecs.KeepsAlpha(output) ? null : new Rgb(0, 0, 0) };
    }

    /// <summary>The extension of the file written.</summary>
    public static string Extension(CutSource source, CutExport export)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(export);
        return Effective(source, export).Extension;
    }

    /// <summary>Several audio tracks can be kept: a video output (not WAV, MP3 or AAC files).</summary>
    public static bool CanKeepAllTracks(CutSource source, CutExport export) =>
        source is { AudioTracks: > 1 } && !IsAudioOutput(source, export);
}
