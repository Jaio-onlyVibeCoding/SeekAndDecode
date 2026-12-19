using System.Globalization;

namespace SeekAndDecode.Core.Ltc;

/// <summary>A timecode label hh:mm:ss:ff (spec/58). As a duration, the hours may be 24.</summary>
public readonly record struct Timecode(int Hours, int Minutes, int Seconds, int Frames)
{
    public static Timecode Zero => default;

    /// <summary>"01:00:00:00"; drop-frame rates write ';' before the frames ("01:00:00;00").</summary>
    public string Format(LtcRateInfo rate) =>
        string.Create(CultureInfo.InvariantCulture, $"{Hours:00}:{Minutes:00}:{Seconds:00}{(rate.DropFrame ? ';' : ':')}{Frames:00}");

    public override string ToString() =>
        string.Create(CultureInfo.InvariantCulture, $"{Hours:00}:{Minutes:00}:{Seconds:00}:{Frames:00}");
}

/// <summary>A parsed timecode field: the value, or the reason it is refused (shown next to the field).</summary>
public readonly record struct TimecodeParse(Timecode Value, string? Error)
{
    public bool IsValid => Error is null;
}

/// <summary>
/// Reads the timecode fields of the Timecoder (spec/58, decision M5d-3): "hh:mm:ss:ff" with ':' or ';' (also before the frames at a
/// non drop-frame rate), or up to 8 digits filled from the right ("1000000" = 01:00:00:00, "500" = 00:00:05:00).
/// </summary>
public static class TimecodeParser
{
    private const int MaxDigits = 8;

    /// <summary>A timecode of the day: hours 0-23; at a drop-frame rate the labels DF skips are refused.</summary>
    public static TimecodeParse ParseTimecode(string? text, LtcRateInfo rate) => Parse(text, rate, isDuration: false);

    /// <summary>
    /// A duration: like a timecode, but 24:00:00:00 is allowed (exactly 24 hours, the maximum). At 29.97 DF it is counted like a DF label,
    /// so the frame numbers DF skips are refused there too.
    /// </summary>
    public static TimecodeParse ParseDuration(string? text, LtcRateInfo rate) => Parse(text, rate, isDuration: true);

    private static TimecodeParse Parse(string? text, LtcRateInfo rate, bool isDuration)
    {
        var trimmed = (text ?? "").Trim();
        if (trimmed.Length == 0)
        {
            return Fail("Write a timecode as hh:mm:ss:ff");
        }

        int[] parts;
        if (trimmed.All(char.IsAsciiDigit))
        {
            if (trimmed.Length > MaxDigits)
            {
                return Fail("At most 8 digits (hhmmssff)");
            }

            var padded = trimmed.PadLeft(MaxDigits, '0');
            parts = [Two(padded, 0), Two(padded, 2), Two(padded, 4), Two(padded, 6)];
        }
        else
        {
            var pieces = trimmed.Split(':', ';');
            var semicolonBeforeFrames = trimmed.IndexOf(';', StringComparison.Ordinal) is var at && (at < 0 || at == trimmed.LastIndexOfAny([':', ';']));
            if (pieces.Length != 4 || pieces.Any(p => p.Length is 0 or > 2 || !p.All(char.IsAsciiDigit)) || !semicolonBeforeFrames
                || trimmed.Count(c => c == ';') > 1)
            {
                return Fail("Write a timecode as hh:mm:ss:ff");
            }

            parts = [.. pieces.Select(p => int.Parse(p, NumberStyles.None, CultureInfo.InvariantCulture))];
        }

        var value = new Timecode(parts[0], parts[1], parts[2], parts[3]);
        if (value.Minutes > 59)
        {
            return Fail("Minutes go from 00 to 59");
        }

        if (value.Seconds > 59)
        {
            return Fail("Seconds go from 00 to 59");
        }

        if (value.Frames >= rate.FramesPerSecond)
        {
            return Fail(string.Create(CultureInfo.InvariantCulture, $"Frames go from 00 to {rate.FramesPerSecond - 1:00} at {rate.Label}"));
        }

        if (value.Hours > 23 && !(isDuration && value == new Timecode(24, 0, 0, 0)))
        {
            return Fail(isDuration ? "At most 24:00:00:00" : "Hours go from 00 to 23");
        }

        if (rate.IsDroppedLabel(value.Minutes, value.Seconds, value.Frames))
        {
            return Fail(string.Create(CultureInfo.InvariantCulture, $"{value.Format(rate)} does not exist in drop-frame: frames 00 and 01 are skipped at the start of every minute except 00, 10, 20, 30, 40, 50"));
        }

        return new TimecodeParse(value, null);
    }

    private static int Two(string text, int at) => ((text[at] - '0') * 10) + (text[at + 1] - '0');

    private static TimecodeParse Fail(string reason) => new(Timecode.Zero, reason);
}
