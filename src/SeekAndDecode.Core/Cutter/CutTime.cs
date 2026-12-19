using System.Globalization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Cutter;

/// <summary>A time typed in the Cutter: its seconds since the first frame, or why it is refused (shown on the field).</summary>
public readonly record struct CutTimeParse(double Seconds, string? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// Every time of the Cutter page (decision M5f-11): hh:mm:ss:ff, the frames at the video's rate, hundredths of a second for sound. Typed times
/// take the same form with ':' (or ';' or '.'), or digits alone filled from the right: 500 = 00:00:05:00, 40600 = 00:04:06:00. Pure.
/// </summary>
public static class CutTime
{
    public const string Help = "hh:mm:ss:ff, or digits filled from the right: 500 is 5 s, 40600 is 4 min 6 s";

    private const int MaxDigits = 8;
    private const int Hundredths = 100;

    /// <summary>The frames a second of the label (the rate rounded, 30 for 29.97) and the real rate; 100 and 100 for sound.</summary>
    public static (int Nominal, double PerSecond) Units(CutSource? source)
    {
        if (source is { Kind: MediaKind.Video })
        {
            var rate = source.Rate ?? FrameRate.Default;
            var fps = rate.Denominator > 0 && rate.Value is >= FrameRate.MinCustom and <= FrameRate.MaxCustom ? rate.Value : FrameRate.Default.Value;
            return (Math.Max(1, (int)Math.Round(fps, MidpointRounding.AwayFromZero)), fps);
        }

        return (Hundredths, Hundredths);
    }

    /// <summary>"00:01:02:12": seconds since the first frame on the nearest frame (or hundredth); "-" for a time that is not a number.</summary>
    public static string Format(double seconds, CutSource? source)
    {
        if (!double.IsFinite(seconds))
        {
            return "-";
        }

        var (nominal, perSecond) = Units(source);
        var frames = (long)Math.Round(Math.Max(0, seconds) * perSecond, MidpointRounding.AwayFromZero);
        var whole = frames / nominal;
        return string.Create(CultureInfo.InvariantCulture, $"{whole / 3600:00}:{whole % 3600 / 60:00}:{whole % 60:00}:{frames % nominal:00}");
    }

    /// <summary>Reads a typed time: hh:mm:ss:ff (fewer fields count from the right: 5:00 is 5 s), or up to 8 digits filled from the right.</summary>
    public static CutTimeParse Parse(string? text, CutSource? source)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0)
        {
            return Fail("Type a time: " + Help);
        }

        int[] fields;
        if (trimmed.All(char.IsAsciiDigit))
        {
            if (trimmed.Length > MaxDigits)
            {
                return Fail("At most 8 digits (hhmmssff)");
            }

            var padded = trimmed.PadLeft(MaxDigits, '0');
            fields = [Two(padded, 0), Two(padded, 2), Two(padded, 4), Two(padded, 6)];
        }
        else
        {
            var pieces = trimmed.Split(':', ';', '.');
            if (pieces.Length > 4 || pieces.Any(p => p.Length is 0 or > 2 || !p.All(char.IsAsciiDigit)))
            {
                return Fail("Type a time: " + Help);
            }

            fields = [.. Enumerable.Repeat(0, 4 - pieces.Length).Concat(pieces.Select(p => int.Parse(p, NumberStyles.None, CultureInfo.InvariantCulture)))];
        }

        var (nominal, perSecond) = Units(source);
        if (fields[1] > 59)
        {
            return Fail("Minutes go from 00 to 59");
        }

        if (fields[2] > 59)
        {
            return Fail("Seconds go from 00 to 59");
        }

        if (fields[3] >= nominal)
        {
            return Fail(string.Create(CultureInfo.InvariantCulture, $"Frames go from 00 to {nominal - 1:00} in this file"));
        }

        var frames = ((((fields[0] * 3600L) + (fields[1] * 60L) + fields[2]) * nominal) + fields[3]);
        return new CutTimeParse(frames / perSecond, null);
    }

    private static int Two(string text, int at) => ((text[at] - '0') * 10) + (text[at + 1] - '0');

    private static CutTimeParse Fail(string reason) => new(0, reason);
}
