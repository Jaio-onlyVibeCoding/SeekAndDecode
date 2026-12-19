using System.Globalization;
using System.Text.RegularExpressions;

namespace SeekAndDecode.Core.Media;

/// <summary>The names the app shows for ffprobe's codec identifiers (spec/30: HAP, HAP Alpha, HAP Q, ProRes 4444, DNxHR HQ, ...).</summary>
public static partial class CodecNames
{
    public static string? Video(string? codec, string? tag, string? profile)
    {
        if (string.IsNullOrEmpty(codec))
        {
            return null;
        }

        return codec switch
        {
            "hap" => Hap(tag),
            "prores" => ProRes(profile, tag),
            "dnxhd" => profile is not null && profile.StartsWith("DNXHR", StringComparison.OrdinalIgnoreCase)
                ? "DNxHR" + profile[5..].ToUpperInvariant()
                : "DNxHD",
            "h264" => "H.264",
            "hevc" => "HEVC",
            "av1" => "AV1",
            "vp8" => "VP8",
            "vp9" => "VP9",
            "notchlc" => "NotchLC",
            "mpeg1video" => "MPEG-1",
            "mpeg2video" => "MPEG-2",
            "mpeg4" => "MPEG-4",
            "mjpeg" => "JPEG",
            "rawvideo" => "Uncompressed",
            "qtrle" => "QuickTime RLE",
            "cfhd" => "CineForm",
            "ffv1" => "FFV1",
            "dxv" => "DXV",
            _ => codec.ToUpperInvariant(),
        };
    }

    public static string? Audio(string? codec)
    {
        if (string.IsNullOrEmpty(codec))
        {
            return null;
        }

        var pcm = PcmCodec().Match(codec);
        if (pcm.Success)
        {
            var bits = int.Parse(pcm.Groups[2].Value, CultureInfo.InvariantCulture);
            return pcm.Groups[1].Value == "f"
                ? string.Create(CultureInfo.InvariantCulture, $"PCM {bits}-bit float")
                : string.Create(CultureInfo.InvariantCulture, $"PCM {bits}-bit");
        }

        return codec switch
        {
            "ac3" => "AC-3",
            "eac3" => "E-AC-3",
            "truehd" => "TrueHD",
            "opus" => "Opus",
            "vorbis" => "Vorbis",
            _ => codec.ToUpperInvariant(),
        };
    }

    private static string Hap(string? tag) => tag switch
    {
        "Hap5" => "HAP Alpha",
        "HapY" => "HAP Q",
        "HapM" => "HAP Q Alpha",
        "HapA" => "HAP Alpha Only",
        _ => "HAP",
    };

    private static string ProRes(string? profile, string? tag) => (profile, tag) switch
    {
        ("Proxy", _) or (_, "apco") => "ProRes 422 Proxy",
        ("LT", _) or (_, "apcs") => "ProRes 422 LT",
        ("Standard", _) or (_, "apcn") => "ProRes 422",
        ("HQ", _) or (_, "apch") => "ProRes 422 HQ",
        ("XQ", _) or (_, "ap4x") => "ProRes 4444 XQ",
        ("4444", _) or (_, "ap4h") => "ProRes 4444",
        _ => "ProRes",
    };

    [GeneratedRegex("^pcm_([suf])([0-9]+)(?:le|be|p)*$")]
    private static partial Regex PcmCodec();
}
