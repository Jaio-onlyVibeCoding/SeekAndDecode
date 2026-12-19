using SeekAndDecode.Core.Frames;

namespace SeekAndDecode.Core.Cutter;

/// <summary>
/// The parts math of spec/59: pure, every operation returns a new list. Times are seconds since the first frame of the file.
/// A kept part may overlap another (that section plays twice, the table warns: decision M5f-5); a new part goes in time order (M5f-5).
/// </summary>
public static class CutParts
{
    /// <summary>A piece shorter than this (half a millisecond) left by a removal is dropped: it holds no frame and no audible sound.</summary>
    public const double MinimumLength = 0.0005;

    /// <summary>
    /// Adds a KEEP part from <paramref name="a"/> to <paramref name="b"/> (either order), within the file. It goes after the last part that starts
    /// at or before it, also when the parts were reordered (decision M5f-5). Nothing changes for an empty range.
    /// </summary>
    public static IReadOnlyList<CutPart> Keep(IReadOnlyList<CutPart> parts, double a, double b, double? duration)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var (start, end) = Range(a, b, duration);
        if (end - start < MinimumLength)
        {
            return parts;
        }

        var list = parts.ToList();
        var at = list.FindLastIndex(p => p.Start <= start) + 1;
        list.Insert(at, new CutPart(start, end));
        return list;
    }

    /// <summary>
    /// "Remove this part": takes the range out of every part (a middle section splits a part in two, both pieces keep its place). With no part yet,
    /// the whole file is the part it is removed from. The join after a split part stays after its second piece.
    /// </summary>
    public static IReadOnlyList<CutPart> Remove(IReadOnlyList<CutPart> parts, double a, double b, double? duration)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var (start, end) = Range(a, b, duration);
        if (end - start < MinimumLength)
        {
            return parts;
        }

        IReadOnlyList<CutPart> from = parts;
        if (parts.Count == 0)
        {
            if (duration is not { } whole || whole <= 0)
            {
                return parts;
            }

            from = [new CutPart(0, whole)];
        }

        var list = new List<CutPart>();
        foreach (var p in from)
        {
            if (end <= p.Start || start >= p.End)
            {
                list.Add(p);
                continue;
            }

            var head = p with { End = Math.Min(start, p.End), JoinAfter = null };
            var tail = p with { Start = Math.Max(end, p.Start) };
            var keepHead = head.Length >= MinimumLength;
            var keepTail = tail.Length >= MinimumLength;
            if (keepHead)
            {
                list.Add(keepTail ? head : head with { JoinAfter = p.JoinAfter });
            }

            if (keepTail)
            {
                list.Add(tail);
            }
        }

        return list;
    }

    /// <summary>The list without the part at <paramref name="index"/>.</summary>
    public static IReadOnlyList<CutPart> Delete(IReadOnlyList<CutPart> parts, int index)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (index < 0 || index >= parts.Count)
        {
            return parts;
        }

        var list = parts.ToList();
        list.RemoveAt(index);
        return list;
    }

    /// <summary>The part at <paramref name="from"/> moved to <paramref name="to"/> (drag, Alt+arrows); out-of-range moves change nothing.</summary>
    public static IReadOnlyList<CutPart> Move(IReadOnlyList<CutPart> parts, int from, int to)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (from < 0 || from >= parts.Count || to < 0 || to >= parts.Count || from == to)
        {
            return parts;
        }

        var list = parts.ToList();
        var part = list[from];
        list.RemoveAt(from);
        list.Insert(to, part);
        return list;
    }

    /// <summary>The part at <paramref name="index"/> with new times (typed in the table), kept within the file and in order.</summary>
    public static IReadOnlyList<CutPart> Change(IReadOnlyList<CutPart> parts, int index, double start, double end, double? duration)
    {
        ArgumentNullException.ThrowIfNull(parts);
        if (index < 0 || index >= parts.Count)
        {
            return parts;
        }

        var (s, e) = Range(start, end, duration);
        var list = parts.ToList();
        list[index] = list[index] with { Start = s, End = e };
        return list;
    }

    /// <summary>The parts this one overlaps (1-based numbers, for the table's warning).</summary>
    public static IReadOnlyList<int> Overlaps(IReadOnlyList<CutPart> parts, int index)
    {
        ArgumentNullException.ThrowIfNull(parts);
        var p = parts[index];
        return [.. Enumerable.Range(0, parts.Count)
            .Where(i => i != index && parts[i].Start < p.End - MinimumLength && p.Start < parts[i].End - MinimumLength)
            .Select(i => i + 1)];
    }

    /// <summary>The parts are in source order (the default; a new part then also keeps it).</summary>
    public static bool InSourceOrder(IReadOnlyList<CutPart> parts)
    {
        ArgumentNullException.ThrowIfNull(parts);
        for (var i = 1; i < parts.Count; i++)
        {
            if (parts[i].Start < parts[i - 1].Start)
            {
                return false;
            }
        }

        return true;
    }

    /// <summary>
    /// The end of a part whose Out mark is on frame <paramref name="frame"/>: that frame is kept, so the part ends where the next frame starts
    /// (the file's end after the last frame). Seconds since the first frame.
    /// </summary>
    public static double EndAfterFrame(FrameIndex index, int frame, double? duration)
    {
        ArgumentNullException.ThrowIfNull(index);
        if (index.Count == 0)
        {
            return duration ?? 0;
        }

        frame = Math.Clamp(frame, 0, index.Count - 1);
        if (frame + 1 < index.Count)
        {
            return index.TimecodeOf(frame + 1);
        }

        // The last frame of the file: up to its end; the last frame read so far (or no duration): one frame length after it.
        if (index.IsComplete && duration is { } d && d > index.TimecodeOf(frame))
        {
            return d;
        }

        return index.Count > 1 ? index.TimecodeOf(frame) + (index.TimecodeOf(frame) - index.TimecodeOf(frame - 1)) : index.TimecodeOf(frame);
    }

    private static (double Start, double End) Range(double a, double b, double? duration)
    {
        var start = Math.Max(0, Math.Min(a, b));
        var end = Math.Max(a, b);
        if (duration is { } d && d > 0)
        {
            start = Math.Min(start, d);
            end = Math.Min(end, d);
        }

        return (start, Math.Max(start, end));
    }

    /// <summary>
    /// A field of the parts table typed in (decision M5f-11): a new start keeps the end, a new end keeps the start, a new length keeps the start and
    /// moves the end. Returns the part with its join, or why the time is refused (nothing changes then). An end at most
    /// <paramref name="tolerance"/> past the file (the end of the file as shown, rounded to the nearest frame or hundredth) is the end of the file.
    /// </summary>
    public static (CutPart? Part, string? Error) Edit(CutPart part, CutPartField field, double seconds, double? duration, double tolerance = 0)
    {
        ArgumentNullException.ThrowIfNull(part);
        var (start, end) = field switch
        {
            CutPartField.Start => (seconds, part.End),
            CutPartField.End => (part.Start, seconds),
            CutPartField.Length => (part.Start, part.Start + seconds),
            _ => (part.Start, part.End),
        };

        if (duration is { } length && end > length && end <= length + Math.Max(0, tolerance) + 1e-9)
        {
            end = length;
        }

        if (!double.IsFinite(seconds) || seconds < 0)
        {
            return (null, "Type a time of 0 or more.");
        }

        if (end - start < MinimumLength)
        {
            return (null, field switch
            {
                CutPartField.Start => "The start must come before the end of the part.",
                CutPartField.End => "The end must come after the start of the part.",
                _ => "The length must be more than 0.",
            });
        }

        if (duration is { } d && end > d + 1e-6)
        {
            return (null, "The part would end after the end of the file.");
        }

        return (part with { Start = start, End = end }, null);
    }
}

/// <summary>The time fields of a row of the parts table.</summary>
public enum CutPartField
{
    None,
    Start,
    End,
    Length,
}
