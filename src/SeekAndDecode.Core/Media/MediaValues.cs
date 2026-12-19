using System.Globalization;

namespace SeekAndDecode.Core.Media;

/// <summary>A value that comes from the analysis: used by the columns, the highlight rules and the filter (spec/40, spec/30).</summary>
public enum MediaField
{
    VideoCodec,
    AudioCodec,
    Resolution,
    Width,
    Height,
    TotalPixels,
    AspectRatio,
    FrameRate,
    Bitrate,
    SampleRate,
    AlphaChannel,
    BitDepth,
    Interlaced,
    DurationSeconds,
    DurationFrames,

    /// <summary>Video, Image or Audio: what the streams say.</summary>
    Type,

    /// <summary>Filter only: the file has audio.</summary>
    HasAudio,

    /// <summary>Filter only: channels of the first audio track.</summary>
    AudioChannels,
}

/// <summary>How a field is compared.</summary>
public enum MediaValueKind
{
    Text,
    Number,
    YesNo,
}

/// <summary>One value ready to show and to compare. Empty text = not applicable or not reported.</summary>
public readonly record struct MediaValue(string Text, string Tip = "", double? Number = null, bool? Flag = null)
{
    public static MediaValue Empty { get; } = new("");

    public bool IsEmpty => Text.Length == 0;
}

/// <summary>Reads and formats the fields of <see cref="MediaInfo"/>. Texts are invariant: the app is English only.</summary>
public static class MediaValues
{
    /// <summary>In a column: the file may well have this value, but its metadata cannot tell.</summary>
    public const string NotKnownValue = "?";

    public const string AlphaNotKnownTip = "Not known from the metadata: the NotchLC decoder always reports an alpha channel, on files with transparency and on opaque ones";

    public const string DecoderDepthTip = "As reported by the decoder: the NotchLC file itself does not say";

    /// <summary>Further than 5% from every standard, naming one would mislead.</summary>
    private const double NearestAspectLimit = 0.05;

    private const double SameAspectLimit = 0.001;

    /// <summary>Common picture shapes, the wide form; 1.9:1 is DCI 4K (256:135).</summary>
    private static readonly (string Name, double Ratio)[] StandardAspects =
    [
        ("1:1", 1), ("5:4", 1.25), ("4:3", 4 / 3d), ("3:2", 1.5), ("16:10", 1.6), ("16:9", 16 / 9d),
        ("1.85:1", 1.85), ("1.9:1", 1.9), ("2:1", 2), ("21:9", 7 / 3d), ("2.39:1", 2.39),
    ];

    public static MediaValueKind KindOf(MediaField field) => field switch
    {
        MediaField.VideoCodec or MediaField.AudioCodec or MediaField.Resolution or MediaField.AspectRatio or MediaField.Type => MediaValueKind.Text,
        MediaField.AlphaChannel or MediaField.Interlaced or MediaField.HasAudio => MediaValueKind.YesNo,
        _ => MediaValueKind.Number,
    };

    public static string DisplayName(MediaField field) => field switch
    {
        MediaField.VideoCodec => "Video codec",
        MediaField.AudioCodec => "Audio codec",
        MediaField.Resolution => "Resolution",
        MediaField.Width => "Width (px)",
        MediaField.Height => "Height (px)",
        MediaField.TotalPixels => "Total pixels",
        MediaField.AspectRatio => "Aspect ratio",
        MediaField.FrameRate => "Frame rate",
        MediaField.Bitrate => "Bitrate",
        MediaField.SampleRate => "Sample rate",
        MediaField.AlphaChannel => "Alpha channel",
        MediaField.BitDepth => "Bit depth",
        MediaField.Interlaced => "Interlaced",
        MediaField.DurationSeconds => "Duration",
        MediaField.DurationFrames => "Duration (frames)",
        MediaField.HasAudio => "Audio",
        MediaField.AudioChannels => "Audio channels",
        MediaField.Type => "Type",
        _ => field.ToString(),
    };

    /// <summary>The metadata cannot tell this value, so a filter treats the file as unknown and counts it.</summary>
    public static bool IsNotKnown(MediaInfo info, MediaField field)
    {
        ArgumentNullException.ThrowIfNull(info);
        return field == MediaField.AlphaChannel && info.PixelFormatFromDecoderOnly;
    }

    public static MediaValue Read(MediaInfo info, MediaField field)
    {
        ArgumentNullException.ThrowIfNull(info);
        return field switch
        {
            MediaField.VideoCodec => OfText(info.VideoCodec),
            MediaField.AudioCodec => info.AudioCodec is null ? MediaValue.Empty : new MediaValue(info.AudioCodec, AudioTip(info)),
            MediaField.Resolution => info is { Width: { } w, Height: { } h } ? new MediaValue(Dimensions(w, h), CodedSizeTip(info)) : MediaValue.Empty,
            MediaField.Width => OfCount(info.Width, CodedSizeTip(info), grouped: false),
            MediaField.Height => OfCount(info.Height, CodedSizeTip(info), grouped: false),
            MediaField.TotalPixels => info is { Width: { } w, Height: { } h } ? OfCount((long)w * h, "", grouped: true) : MediaValue.Empty,
            MediaField.AspectRatio => info.AspectRatio is { } aspect ? new MediaValue(aspect, AspectTip(aspect)) : MediaValue.Empty,
            MediaField.FrameRate => FrameRate(info),
            MediaField.Bitrate => Bitrate(info),
            MediaField.SampleRate => info.SampleRate is { } rate
                ? new MediaValue(FormatSampleRate(rate), Invariant($"{rate:N0} Hz"), rate)
                : MediaValue.Empty,
            MediaField.AlphaChannel => IsNotKnown(info, field) ? new MediaValue(NotKnownValue, AlphaNotKnownTip) : OfFlag(info.HasAlpha),
            MediaField.BitDepth => OfCount(info.BitDepth, info.PixelFormatFromDecoderOnly ? DecoderDepthTip : "", grouped: false),
            MediaField.Interlaced => OfFlag(info.IsInterlaced),
            MediaField.DurationSeconds => info.DurationSeconds is { } seconds
                ? new MediaValue(FormatDuration(seconds), Invariant($"{seconds:0.000} seconds"), seconds)
                : MediaValue.Empty,
            MediaField.DurationFrames => Frames(info),
            MediaField.HasAudio => OfFlag(info.HasAudio),
            MediaField.AudioChannels => OfCount(info.AudioChannels, "", grouped: false),
            MediaField.Type => new MediaValue(info.Kind.ToString()),
            _ => MediaValue.Empty,
        };
    }

    /// <summary>"00:04:31": rounded to the second, the hours can pass 99.</summary>
    public static string FormatDuration(double seconds)
    {
        var total = (long)Math.Round(Math.Max(0, seconds), MidpointRounding.AwayFromZero);
        return Invariant($"{total / 3600:00}:{total % 3600 / 60:00}:{total % 60:00}");
    }

    /// <summary>"1.556:1, nearest standard 16:10"; only the decimal when the ratio is a standard or none is close.</summary>
    public static string AspectTip(string? aspect)
    {
        var parts = (aspect ?? "").Split(':');
        if (parts.Length != 2
            || !double.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var width)
            || !double.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out var height)
            || width <= 0 || height <= 0)
        {
            return "";
        }

        var ratio = width / height;
        var decimalForm = Invariant($"{ratio:0.000}:1");
        var portrait = ratio < 1;
        var wide = portrait ? 1 / ratio : ratio;
        var nearest = StandardAspects.MinBy(s => Math.Abs(s.Ratio - wide));
        var distance = Math.Abs(nearest.Ratio - wide) / nearest.Ratio;
        if (distance > NearestAspectLimit || distance < SameAspectLimit)
        {
            return decimalForm;
        }

        var name = portrait ? string.Join(':', nearest.Name.Split(':').Reverse()) : nearest.Name;
        return $"{decimalForm}, nearest standard {name}";
    }

    public static string FormatSampleRate(int hertz) =>
        Invariant($"{hertz / 1000d:0.###} kHz");

    private static string Dimensions(int width, int height) => Invariant($"{width}x{height}");

    private static MediaValue OfText(string? text) => text is null ? MediaValue.Empty : new MediaValue(text);

    private static MediaValue OfFlag(bool? flag) => flag is null ? MediaValue.Empty : new MediaValue(flag.Value ? "Yes" : "No", "", null, flag);

    private static MediaValue OfCount(long? value, string tip, bool grouped) =>
        value is null ? MediaValue.Empty : new MediaValue(grouped ? Invariant($"{value:N0}") : Invariant($"{value}"), tip, value);

    private static MediaValue FrameRate(MediaInfo info)
    {
        if (info.FrameRate is not { } rate)
        {
            return MediaValue.Empty;
        }

        var tip = info.FrameRateFraction ?? "";
        if (info.IsVariableFrameRate)
        {
            tip = Invariant($"Variable frame rate: {rate:0.###} on average, nominal {info.NominalFrameRate:0.###}");
        }

        return new MediaValue(Invariant($"{rate:0.###}"), tip, rate);
    }

    private static MediaValue Bitrate(MediaInfo info)
    {
        if (info.Bitrate is not { } bits)
        {
            return MediaValue.Empty;
        }

        var text = bits switch
        {
            // NotchLC passes 1 Gb/s: without decimals the value fits the column; the exact one is in the tooltip
            >= 1_000_000_000 => Invariant($"{bits / 1_000_000d:0} Mb/s"),
            >= 1_000_000 => Invariant($"{bits / 1_000_000d:0.##} Mb/s"),
            _ => Invariant($"{bits / 1000d:0.#} kb/s"),
        };
        var exact = Invariant($"{bits:N0} bits per second");
        return info.BitrateEstimated
            ? new MediaValue("~" + text, exact + ", estimated from the file size and the duration (the file does not say)", bits)
            : new MediaValue(text, exact, bits);
    }

    private static MediaValue Frames(MediaInfo info)
    {
        if (info.DurationFrames is not { } frames)
        {
            return MediaValue.Empty;
        }

        return info.FramesEstimated
            ? new MediaValue(Invariant($"~{frames}"), "Estimated from the duration and the frame rate (the file has no frame count)", frames)
            : new MediaValue(Invariant($"{frames}"), "", frames);
    }

    private static string CodedSizeTip(MediaInfo info) =>
        info is { Rotation: not 0, CodedWidth: { } w, CodedHeight: { } h }
            ? Invariant($"Displayed size. Stored as {w}x{h}, rotated {info.Rotation} degrees")
            : "";

    private static string AudioTip(MediaInfo info)
    {
        var first = new List<string>();
        if (info.SampleRate is { } rate)
        {
            first.Add(FormatSampleRate(rate));
        }

        if (info.AudioChannels is { } channels)
        {
            first.Add(Invariant($"{channels} ch"));
        }

        var tip = string.Join(", ", first);
        if (info.OtherAudioTracks.Count > 0)
        {
            tip += (tip.Length > 0 ? Environment.NewLine : "") + "Other audio tracks:" + Environment.NewLine + string.Join(Environment.NewLine, info.OtherAudioTracks);
        }

        return tip;
    }

    private static string Invariant(FormattableString text) => text.ToString(CultureInfo.InvariantCulture);
}
