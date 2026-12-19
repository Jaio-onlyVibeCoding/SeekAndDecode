using System.Globalization;
using System.Text.RegularExpressions;

namespace SeekAndDecode.Core.Frames;

/// <summary>hh:mm:ss.mmm, the timecode of the Frame viewer (spec/50).</summary>
public static class Timecode
{
    public static string Format(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0)
        {
            seconds = 0;
        }

        var milliseconds = (long)Math.Round(seconds * 1000, MidpointRounding.AwayFromZero);
        var hours = milliseconds / 3_600_000;
        var minutes = milliseconds / 60_000 % 60;
        var secs = milliseconds / 1000 % 60;
        var ms = milliseconds % 1000;
        return string.Create(CultureInfo.InvariantCulture, $"{hours:00}:{minutes:00}:{secs:00}.{ms:000}");
    }
}

public enum FrameStep
{
    First,
    Previous,
    Next,
    Last,
}

public enum GoToKind
{
    Invalid,
    Frame,
    Time,
}

/// <summary>What the Go to field asks for: a 1-based frame number or seconds since the first frame.</summary>
public readonly record struct GoToTarget(GoToKind Kind, long FrameNumber, double Seconds, string Error)
{
    public bool IsValid => Kind != GoToKind.Invalid;
}

/// <summary>
/// The Go to field (spec/50, decision M4b-5): a time as <c>hh:mm:ss.mmm</c> / <c>mm:ss.mmm</c>, as digits <c>hhmmss</c> read from the right
/// (<c>5</c> = 5 s, <c>250</c> = 2:50, <c>013000</c> = 1:30:00, an optional <c>.mmm</c> after them), or a frame number after an f (<c>f250</c>, <c>f2000</c>, also <c>f2,000</c> or <c>f2.000</c>).
/// </summary>
public static partial class GoToParser
{
    public const string InvalidTip = "Type a time (hh:mm:ss, hhmmss, or seconds like 5; 250 is 2:50) or a frame number after f (f250).";

    public static GoToTarget Parse(string? text)
    {
        var input = (text ?? "").Trim();
        if (input.Length == 0)
        {
            return Invalid();
        }

        var frame = FramePattern().Match(input);
        if (frame.Success)
        {
            var digits = frame.Groups["n"].Value.Replace(",", "", StringComparison.Ordinal).Replace(".", "", StringComparison.Ordinal);
            // A number too long for a long is still a frame number: it goes to the last frame.
            return new GoToTarget(GoToKind.Frame, long.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out var number) ? number : long.MaxValue, 0, "");
        }

        var compact = CompactPattern().Match(input);
        if (compact.Success)
        {
            var digits = compact.Groups["d"].Value.PadLeft(6, '0');
            var hours = int.Parse(digits[..2], CultureInfo.InvariantCulture);
            var minutes = int.Parse(digits[2..4], CultureInfo.InvariantCulture);
            var seconds = int.Parse(digits[4..], CultureInfo.InvariantCulture);
            // Seconds alone may pass 59 (75 is 1:15); with minutes in front they may not.
            var withMinutes = compact.Groups["d"].Value.Length > 2;
            if ((withMinutes && seconds >= 60) || (compact.Groups["d"].Value.Length > 4 && minutes >= 60))
            {
                return Invalid();
            }

            return Time(hours, minutes, seconds, compact.Groups["f"]);
        }

        var match = TimecodePattern().Match(input);
        if (!match.Success)
        {
            return Invalid();
        }

        var h = match.Groups["h"].Success ? int.Parse(match.Groups["h"].Value, CultureInfo.InvariantCulture) : 0;
        var m = int.Parse(match.Groups["m"].Value, CultureInfo.InvariantCulture);
        var s = int.Parse(match.Groups["s"].Value, CultureInfo.InvariantCulture);
        if (s >= 60 || (match.Groups["h"].Success && m >= 60))
        {
            return Invalid();
        }

        return Time(h, m, s, match.Groups["f"]);
    }

    private static GoToTarget Time(int hours, int minutes, int seconds, Group fraction)
    {
        var part = fraction.Success ? int.Parse(fraction.Value, CultureInfo.InvariantCulture) / Math.Pow(10, fraction.Value.Length) : 0;
        return new GoToTarget(GoToKind.Time, 0, (hours * 3600.0) + (minutes * 60.0) + seconds + part, "");
    }

    /// <summary>
    /// The 0-based frame to show. Out of range clamps to the first or last known frame (spec/50). A time past the indexed part of an index
    /// still being read gives null: the caller goes there by time (decision M4b-4).
    /// </summary>
    public static int? Resolve(GoToTarget target, FrameIndex index)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (!target.IsValid || index.Count == 0)
        {
            return null;
        }

        if (target.Kind == GoToKind.Frame)
        {
            var wanted = Math.Max(1, target.FrameNumber) - 1;
            if (wanted >= index.Count && !index.IsComplete)
            {
                return null;
            }

            return (int)Math.Min(wanted, index.Count - 1);
        }

        return index.FrameShownAt(index.TimeOf(0) + target.Seconds);
    }

    private static GoToTarget Invalid() => new(GoToKind.Invalid, 0, 0, InvalidTip);

    [GeneratedRegex(@"^(?:(?<h>\d{1,3}):)?(?<m>\d{1,4}):(?<s>\d{1,2})(?:[.,](?<f>\d{1,3}))?$")]
    private static partial Regex TimecodePattern();

    /// <summary>f250, f 250, F2000; a comma or a dot may separate thousands (F2,000, f2.000), the same one throughout.</summary>
    [GeneratedRegex(@"^[fF]\s*(?<n>\d{1,3}(?:,\d{3})+|\d{1,3}(?:\.\d{3})+|\d+)$")]
    private static partial Regex FramePattern();

    /// <summary>Up to six digits read as hhmmss from the right, with optional milliseconds.</summary>
    [GeneratedRegex(@"^(?<d>\d{1,6})(?:[.](?<f>\d{1,3}))?$")]
    private static partial Regex CompactPattern();
}

public static class FrameStepper
{
    /// <summary>The 0-based frame a button or key leads to; stays inside 0..count-1.</summary>
    public static int Target(FrameStep step, int current, int count)
    {
        if (count <= 0)
        {
            return 0;
        }

        var last = count - 1;
        return step switch
        {
            FrameStep.First => 0,
            FrameStep.Previous => Math.Clamp(current - 1, 0, last),
            FrameStep.Next => Math.Clamp(current + 1, 0, last),
            FrameStep.Last => last,
            _ => Math.Clamp(current, 0, last),
        };
    }
}

/// <summary>Where one side of A/B is with respect to its own file.</summary>
public enum SideState
{
    InFile,
    BeforeStart,
    EndOfFile,
}

/// <summary>One side of a linked A/B position: the frame shown and whether the shared position is outside this file.</summary>
public readonly record struct SidePosition(int Frame, SideState State);

/// <summary>One side of A/B linked by time: the frame to show (null: go by time) and whether the shared time is past this file's end.</summary>
public readonly record struct TimedSide(int? Frame, bool Ended);

/// <summary>
/// A/B navigation linked by frame number (spec/50): one shared position p, A shows frame p and B frame p + offset.
/// The position runs over both files; a file that ends earlier stays on its last frame and says "end of file".
/// </summary>
public static class LinkedFrames
{
    public static int FirstPosition(int countA, int countB, int offset) => Math.Min(0, -offset);

    public static int LastPosition(int countA, int countB, int offset) => Math.Max(countA - 1, countB - 1 - offset);

    public static int Step(FrameStep step, int position, int countA, int countB, int offset)
    {
        var first = FirstPosition(countA, countB, offset);
        var last = Math.Max(first, LastPosition(countA, countB, offset));
        return step switch
        {
            FrameStep.First => first,
            FrameStep.Previous => Math.Clamp(position - 1, first, last),
            FrameStep.Next => Math.Clamp(position + 1, first, last),
            FrameStep.Last => last,
            _ => Math.Clamp(position, first, last),
        };
    }

    public static SidePosition SideA(int position, int countA) => Side(position, countA);

    public static SidePosition SideB(int position, int countB, int offset) => Side(position + offset, countB);

    /// <summary>Locking again keeps both sides where they are: the offset becomes their present distance.</summary>
    public static int OffsetFor(int frameA, int frameB) => frameB - frameA;

    /// <summary>
    /// Linked by time (decision M4b-10): the frame of a file on screen <paramref name="seconds"/> after its first frame, the same moment as
    /// the longer file. Past its end it stays on its last frame and has ended. Frame is null while the index being read does not reach that
    /// time yet: the file then goes there by time.
    /// </summary>
    public static TimedSide AtTime(double seconds, FrameIndex index, double duration)
    {
        ArgumentNullException.ThrowIfNull(index);
        seconds = Math.Max(0, seconds);
        var lastKnown = index.IsComplete && index.Count > 0 ? index.TimecodeOf(index.Count - 1) : (double?)null;
        var ended = duration > 0 && seconds >= duration - EndTolerance && (lastKnown is null || seconds > lastKnown + FrameIndex.MatchTolerance);
        if (index.Count == 0)
        {
            return new TimedSide(null, ended);
        }

        if (ended && index.IsComplete)
        {
            return new TimedSide(index.Count - 1, true);
        }

        var frame = index.FrameShownAt(index.TimeOf(0) + seconds);
        // The last indexed frame of an index still being read may be followed by others.
        return frame is { } f && (index.IsComplete || f < index.Count - 1) ? new TimedSide(f, ended) : new TimedSide(null, ended);
    }

    private const double EndTolerance = 1e-6;

    private static SidePosition Side(int wanted, int count)
    {
        if (count <= 0)
        {
            return new SidePosition(0, SideState.InFile);
        }

        return wanted < 0
            ? new SidePosition(0, SideState.BeforeStart)
            : wanted >= count
                ? new SidePosition(count - 1, SideState.EndOfFile)
                : new SidePosition(wanted, SideState.InFile);
    }
}
