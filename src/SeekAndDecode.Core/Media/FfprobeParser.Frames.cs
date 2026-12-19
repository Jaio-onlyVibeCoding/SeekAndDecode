using System.Globalization;
using System.Text.Json;
using SeekAndDecode.Core.Frames;

namespace SeekAndDecode.Core.Media;

public static partial class FfprobeParser
{
    /// <summary>Reads the first picture stream of the same ffprobe JSON as <see cref="Parse"/> for the Frame viewer. Null when there is no picture.</summary>
    public static FrameSourceInfo? ParseFrameSource(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return null;
        }

        try
        {
            using var document = JsonDocument.Parse(json);
            return ReadFrameSource(document.RootElement);
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static FrameSourceInfo? ReadFrameSource(JsonElement root)
    {
        if (root.ValueKind != JsonValueKind.Object || !root.TryGetProperty("streams", out var streams) || streams.ValueKind != JsonValueKind.Array)
        {
            return null;
        }

        var video = default(JsonElement);
        var hasAudio = false;
        foreach (var stream in streams.EnumerateArray())
        {
            var type = Text(stream, "codec_type");
            if (type == "video" && video.ValueKind == JsonValueKind.Undefined && !IsAttachedPicture(stream))
            {
                video = stream;
            }

            hasAudio |= type == "audio";
        }

        if (video.ValueKind == JsonValueKind.Undefined || PositiveInt(video, "width") is not { } width || PositiveInt(video, "height") is not { } height)
        {
            return null;
        }

        var format = root.TryGetProperty("format", out var f) && f.ValueKind == JsonValueKind.Object ? f : default;
        var (sarNumerator, sarDenominator) = ReadSampleAspect(Text(video, "sample_aspect_ratio"));
        var pixelFormat = Text(video, "pix_fmt");
        var decoderOnly = CodecNames.Video(Text(video, "codec_name"), Text(video, "codec_tag_string"), Text(video, "profile")) == "NotchLC";
        var startTime = double.TryParse(Text(format, "start_time"), NumberStyles.Float, CultureInfo.InvariantCulture, out var start) && double.IsFinite(start) ? start : 0;
        return new FrameSourceInfo
        {
            CodedWidth = width,
            CodedHeight = height,
            SampleAspectNumerator = sarNumerator,
            SampleAspectDenominator = sarDenominator,
            Rotation = ReadRotation(video),
            HasAlpha = decoderOnly ? null : HasAlphaChannel(pixelFormat) || TagIs(video, "alpha_mode", "1"),
            BitDepth = BitDepthOf(pixelFormat) ?? PositiveInt(video, "bits_per_raw_sample") ?? 8,
            StartTime = startTime,
            DurationSeconds = PositiveDouble(format, "duration") ?? PositiveDouble(video, "duration"),
            FrameRate = ParseRate(Text(video, "avg_frame_rate")) ?? ParseRate(Text(video, "r_frame_rate")),
            IsImage = !hasAudio && IsImageFormat(Text(format, "format_name")),
        };
    }

    /// <summary>"16:15" -> (16, 15); "0:1", "N/A" or anything unreadable -> square pixels.</summary>
    private static (int Numerator, int Denominator) ReadSampleAspect(string? text)
    {
        var parts = text?.Split(':');
        return parts is { Length: 2 }
            && int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var numerator)
            && int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var denominator)
            && numerator > 0 && denominator > 0
            ? (numerator, denominator)
            : (1, 1);
    }
}
