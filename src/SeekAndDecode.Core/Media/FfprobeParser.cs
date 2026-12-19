using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Media;

/// <summary>Result of reading ffprobe's JSON: the values, or the reason why there are none.</summary>
/// <param name="Info">The values read, or null.</param>
/// <param name="Error">Why there are no values.</param>
/// <param name="TimedOut">The file gave no answer in time: it may be fine and only slow, so it is not called unreadable.</param>
/// <param name="NotAnalysed">The analysis of network disks is switched off: nobody looked at the file.</param>
/// <param name="FromCache">The answer was saved earlier: ffprobe did not run, so this says nothing about the speed of the disk.</param>
public sealed record MediaParseResult(MediaInfo? Info, string? Error, bool TimedOut = false, bool NotAnalysed = false, bool FromCache = false);

/// <summary>
/// Turns the JSON of <c>ffprobe -show_format -show_streams</c> into <see cref="MediaInfo"/> (spec/40, spec/70 "Probing correctness").
/// Pure and tested with fixtures from real files. Never throws for bad input.
/// </summary>
public static partial class FfprobeParser
{
    private const double MaxPlausibleFrameRate = 1000;
    private const double VariableFrameRateTolerance = 0.01;
    private const int MaxReadableRatioTerm = 64;

    public static MediaParseResult Parse(string? json, long? fileSize = null)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return new MediaParseResult(null, "ffprobe returned nothing.");
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return ParseDocument(document.RootElement, fileSize);
        }
        catch (JsonException)
        {
            return new MediaParseResult(null, "ffprobe returned data that cannot be read.");
        }
    }

    private static MediaParseResult ParseDocument(JsonElement root, long? fileSize)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            return new MediaParseResult(null, "ffprobe returned data that cannot be read.");
        }

        var format = root.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.Object ? f : default;
        var video = default(JsonElement);
        var audio = new List<JsonElement>();
        if (root.TryGetProperty("streams", out var streams) && streams.ValueKind == JsonValueKind.Array)
        {
            foreach (var stream in streams.EnumerateArray())
            {
                var type = Text(stream, "codec_type");
                if (type == "video" && video.ValueKind == JsonValueKind.Undefined && !IsAttachedPicture(stream))
                {
                    video = stream;
                }
                else if (type == "audio")
                {
                    audio.Add(stream);
                }
            }
        }

        var hasVideo = video.ValueKind != JsonValueKind.Undefined;
        if (!hasVideo && audio.Count == 0)
        {
            return new MediaParseResult(null, "No video or audio found in this file.");
        }

        var isImage = hasVideo && audio.Count == 0 && IsImageFormat(Text(format, "format_name"));
        var kind = isImage ? MediaKind.Image : hasVideo ? MediaKind.Video : MediaKind.Audio;
        var info = new MediaInfo { Kind = kind };
        if (hasVideo)
        {
            info = ReadPicture(info, video);
        }

        info = ReadAudio(info, audio);
        return new MediaParseResult(isImage ? info : ReadTiming(info, format, video, audio, fileSize), null);
    }

    private static MediaInfo ReadPicture(MediaInfo info, JsonElement video)
    {
        var codedWidth = PositiveInt(video, "width");
        var codedHeight = PositiveInt(video, "height");
        var rotation = ReadRotation(video);
        var swap = rotation is 90 or 270;
        var pixelFormat = Text(video, "pix_fmt");
        var codec = CodecNames.Video(Text(video, "codec_name"), Text(video, "codec_tag_string"), Text(video, "profile"));
        var decoderOnly = codec == "NotchLC";
        return info with
        {
            VideoCodec = codec,
            PixelFormatFromDecoderOnly = decoderOnly,
            CodedWidth = codedWidth,
            CodedHeight = codedHeight,
            Width = swap ? codedHeight : codedWidth,
            Height = swap ? codedWidth : codedHeight,
            Rotation = rotation,
            AspectRatio = ReadAspectRatio(Text(video, "display_aspect_ratio"), codedWidth, codedHeight, swap),
            HasAlpha = decoderOnly ? null : HasAlphaChannel(pixelFormat) || TagIs(video, "alpha_mode", "1"),
            BitDepth = BitDepthOf(pixelFormat) ?? PositiveInt(video, "bits_per_raw_sample"),
            IsInterlaced = Text(video, "field_order") switch
            {
                "progressive" => false,
                "tt" or "bb" or "tb" or "bt" => true,
                _ => null,
            },
        };
    }

    private static MediaInfo ReadAudio(MediaInfo info, List<JsonElement> audio)
    {
        if (audio.Count == 0)
        {
            return info;
        }

        var first = audio[0];
        info = info with
        {
            HasAudio = true,
            AudioCodec = CodecNames.Audio(Text(first, "codec_name")),
            SampleRate = PositiveInt(first, "sample_rate"),
            AudioChannels = PositiveInt(first, "channels"),
            OtherAudioTracks = new EquatableArray<string>(audio.Skip(1).Select(DescribeTrack)),
        };
        return info.Kind == MediaKind.Audio
            ? info with { BitDepth = PositiveInt(first, "bits_per_raw_sample") ?? PositiveInt(first, "bits_per_sample") }
            : info;
    }

    private static MediaInfo ReadTiming(MediaInfo info, JsonElement format, JsonElement video, List<JsonElement> audio, long? fileSize)
    {
        var hasVideo = video.ValueKind != JsonValueKind.Undefined;
        var duration = PositiveDouble(format, "duration")
            ?? (hasVideo ? PositiveDouble(video, "duration") : null)
            ?? (audio.Count > 0 ? PositiveDouble(audio[0], "duration") : null);
        info = info with { DurationSeconds = duration };
        info = ReadBitrate(info, format, duration, fileSize);
        return hasVideo ? ReadFrames(info, video, duration) : info;
    }

    private static MediaInfo ReadBitrate(MediaInfo info, JsonElement format, double? duration, long? fileSize)
    {
        if (PositiveLong(format, "bit_rate") is { } bitrate)
        {
            return info with { Bitrate = bitrate };
        }

        var size = PositiveLong(format, "size") ?? fileSize;
        return size is > 0 && duration is > 0
            ? info with { Bitrate = (long)Math.Round(size.Value * 8 / duration.Value), BitrateEstimated = true }
            : info;
    }

    private static MediaInfo ReadFrames(MediaInfo info, JsonElement video, double? duration)
    {
        var averageText = Text(video, "avg_frame_rate");
        var nominalText = Text(video, "r_frame_rate");
        var average = ParseRate(averageText);
        var rawNominal = ParseRate(nominalText, MaxPlausibleFrameRate * MaxPlausibleFrameRate);
        var nominal = rawNominal <= MaxPlausibleFrameRate ? rawNominal : null;
        var rate = average ?? nominal;

        // Interlaced files commonly report the field rate as the nominal rate (50 for 25 fps): that is not variable frame rate
        var isFieldRate = info.IsInterlaced == true && average is > 0 && rawNominal is > 0 && Differs(rawNominal.Value, average.Value * 2) == false;
        var isVariable = average is > 0 && rawNominal is > 0 && Differs(average.Value, rawNominal.Value) && !isFieldRate;

        var frames = PositiveLong(video, "nb_frames");
        var estimated = false;
        if (frames is null && duration is > 0 && rate is > 0)
        {
            var computed = (long)Math.Round(duration.Value * rate.Value);
            if (computed > 0)
            {
                frames = computed;
                estimated = true;
            }
        }

        return info with
        {
            FrameRate = rate,
            FrameRateFraction = rate is null ? null : average is null ? nominalText : averageText,
            IsVariableFrameRate = isVariable,
            NominalFrameRate = isVariable ? nominal : null,
            DurationFrames = frames,
            FramesEstimated = estimated,
        };
    }

    private static bool Differs(double first, double second) => Math.Abs(first - second) > VariableFrameRateTolerance * Math.Max(first, second);

    private static string DescribeTrack(JsonElement track)
    {
        var parts = new List<string> { CodecNames.Audio(Text(track, "codec_name")) ?? "Unknown codec" };
        if (PositiveInt(track, "sample_rate") is { } rate)
        {
            parts.Add(MediaValues.FormatSampleRate(rate));
        }

        if (PositiveInt(track, "channels") is { } channels)
        {
            parts.Add(channels.ToString(CultureInfo.InvariantCulture) + " ch");
        }

        if (track.TryGetProperty("tags", out var tags) && Text(tags, "language") is { Length: > 0 } language && language != "und")
        {
            parts.Add(language);
        }

        return string.Join(", ", parts);
    }

    private static bool IsAttachedPicture(JsonElement stream) =>
        stream.TryGetProperty("disposition", out var disposition)
        && disposition.ValueKind == JsonValueKind.Object
        && disposition.TryGetProperty("attached_pic", out var flag)
        && flag.ValueKind == JsonValueKind.Number
        && flag.TryGetInt32(out var value)
        && value != 0;

    /// <summary>Still pictures come through ffmpeg's image readers: "png_pipe", "tiff_pipe", "image2".</summary>
    private static bool IsImageFormat(string? formatName) =>
        formatName is not null
        && formatName.Split(',').Any(n => n == "image2" || n.EndsWith("_pipe", StringComparison.Ordinal));

    private static int ReadRotation(JsonElement video)
    {
        double? degrees = null;
        if (video.TryGetProperty("side_data_list", out var sideData) && sideData.ValueKind == JsonValueKind.Array)
        {
            foreach (var item in sideData.EnumerateArray())
            {
                if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("rotation", out var rotation))
                {
                    degrees = ToDouble(rotation);
                    break;
                }
            }
        }

        if (degrees is null && video.TryGetProperty("tags", out var tags))
        {
            degrees = tags.ValueKind == JsonValueKind.Object && tags.TryGetProperty("rotate", out var rotate) ? ToDouble(rotate) : null;
        }

        if (degrees is null)
        {
            return 0;
        }

        // Display matrix rotation may be negative and not exact: keep the nearest quarter turn
        var quarterTurns = (int)Math.Round(degrees.Value / 90);
        return ((quarterTurns % 4) + 4) % 4 * 90;
    }

    private static string? ReadAspectRatio(string? declared, int? width, int? height, bool swap)
    {
        var (first, second) = (0L, 0L);
        if (declared is not null)
        {
            var parts = declared.Split(':');
            if (parts.Length == 2
                && long.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var a)
                && long.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var b))
            {
                (first, second) = (a, b);
            }
        }

        if ((first <= 0 || second <= 0) && width is > 0 && height is > 0)
        {
            (first, second) = (width.Value, height.Value);
        }

        if (first <= 0 || second <= 0)
        {
            return null;
        }

        if (swap)
        {
            (first, second) = (second, first);
        }

        var divisor = GreatestCommonDivisor(first, second);
        first /= divisor;
        second /= divisor;
        return first > MaxReadableRatioTerm || second > MaxReadableRatioTerm
            ? ((double)first / second).ToString("0.00", CultureInfo.InvariantCulture) + ":1"
            : string.Create(CultureInfo.InvariantCulture, $"{first}:{second}");
    }

    private static long GreatestCommonDivisor(long a, long b)
    {
        while (b != 0)
        {
            (a, b) = (b, a % b);
        }

        return a;
    }

    /// <summary>"30000/1001" or "25"; "0/0" and implausible container time bases (90000/1) are not a rate.</summary>
    private static double? ParseRate(string? text) => ParseRate(text, MaxPlausibleFrameRate);

    /// <summary>A nominal rate such as 90000/1 is no frame rate to show, but it does say the rate is not constant: <paramref name="limit"/> tells them apart.</summary>
    private static double? ParseRate(string? text, double limit)
    {
        if (string.IsNullOrEmpty(text))
        {
            return null;
        }

        var slash = text.IndexOf('/', StringComparison.Ordinal);
        double value;
        if (slash < 0)
        {
            if (!double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                return null;
            }
        }
        else
        {
            if (!double.TryParse(text.AsSpan(0, slash), NumberStyles.Float, CultureInfo.InvariantCulture, out var top)
                || !double.TryParse(text.AsSpan(slash + 1), NumberStyles.Float, CultureInfo.InvariantCulture, out var bottom)
                || bottom <= 0)
            {
                return null;
            }

            value = top / bottom;
        }

        return value > 0 && value <= limit ? value : null;
    }

    private static bool HasAlphaChannel(string? pixelFormat) =>
        pixelFormat is not null && AlphaFormat().IsMatch(pixelFormat);

    /// <summary>Bits per component from a pixel format name such as yuv420p10le, gbrp, rgba64be, gray12le, p010le.</summary>
    private static int? BitDepthOf(string? pixelFormat)
    {
        if (string.IsNullOrEmpty(pixelFormat))
        {
            return null;
        }

        var name = pixelFormat.EndsWith("le", StringComparison.Ordinal) || pixelFormat.EndsWith("be", StringComparison.Ordinal)
            ? pixelFormat[..^2]
            : pixelFormat;
        var planar = PlanarFormat().Match(name);
        if (planar.Success)
        {
            return planar.Groups[1].Length == 0 ? 8 : int.Parse(planar.Groups[1].Value, CultureInfo.InvariantCulture);
        }

        return name switch
        {
            "rgb24" or "bgr24" or "rgba" or "bgra" or "argb" or "abgr" or "rgb0" or "bgr0" or "0rgb" or "0bgr" => 8,
            "pal8" or "gray" or "gray8" or "ya8" or "nv12" or "nv21" or "nv16" or "nv24" or "yuyv422" or "uyvy422" => 8,
            "rgb48" or "bgr48" or "rgba64" or "bgra64" or "gray16" or "ya16" or "p016" or "p216" or "p416" => 16,
            "gray9" => 9,
            "gray10" or "p010" or "p210" or "p410" or "y210" or "x2rgb10" or "x2bgr10" => 10,
            "gray12" or "p012" => 12,
            "gray14" => 14,
            "grayf32" or "gbrpf32" or "gbrapf32" or "rgbf32" or "rgbaf32" => 32,
            "gbrpf16" or "gbrapf16" or "rgbf16" or "rgbaf16" or "grayf16" => 16,
            "monow" or "monob" => 1,
            _ => null,
        };
    }

    private static bool TagIs(JsonElement stream, string tag, string value) =>
        stream.TryGetProperty("tags", out var tags) && Text(tags, tag) == value;

    private static string? Text(JsonElement element, string property)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(property, out var value))
        {
            return null;
        }

        var text = value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            _ => null,
        };
        return text is null or "N/A" or "unknown" ? null : text;
    }

    private static double? ToDouble(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number => value.GetDouble(),
        JsonValueKind.String when double.TryParse(value.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null,
    };

    private static double? PositiveDouble(JsonElement element, string property) =>
        double.TryParse(Text(element, property), NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && value > 0 && double.IsFinite(value)
            ? value
            : null;

    private static long? PositiveLong(JsonElement element, string property) =>
        long.TryParse(Text(element, property), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;

    private static int? PositiveInt(JsonElement element, string property) =>
        int.TryParse(Text(element, property), NumberStyles.None, CultureInfo.InvariantCulture, out var value) && value > 0 ? value : null;

    [GeneratedRegex("^(yuva|gbrap|rgba|bgra|argb|abgr|ya[0-9]|ayuv)")]
    private static partial Regex AlphaFormat();

    [GeneratedRegex("^(?:yuva?j?[0-9]{3}|gbra?)p([0-9]*)$")]
    private static partial Regex PlanarFormat();
}
