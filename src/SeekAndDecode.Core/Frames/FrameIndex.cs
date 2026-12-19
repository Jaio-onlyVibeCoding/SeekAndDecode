using System.Globalization;

namespace SeekAndDecode.Core.Frames;

/// <summary>
/// The frames of a file in presentation order, from their real timestamps (spec/50: frame numbers and timecodes come from them, also with variable frame rate).
/// Immutable: the reader hands out a new one as it goes (decision M4b-4). Times are absolute file timestamps in seconds.
/// </summary>
public sealed class FrameIndex
{
    /// <summary>A decoded frame belongs to an indexed time within this distance (ffprobe prints microseconds).</summary>
    public const double MatchTolerance = 0.0002;

    private readonly double[] _times;

    /// <param name="times">Frame timestamps in presentation order.</param>
    /// <param name="isComplete">The whole file has been read.</param>
    public FrameIndex(IReadOnlyList<double> times, bool isComplete)
    {
        ArgumentNullException.ThrowIfNull(times);
        _times = [.. times];
        IsComplete = isComplete;
    }

    /// <summary>An index that knows nothing yet: the viewer still opens (decision M4b-4).</summary>
    public static FrameIndex Empty { get; } = new([], false);

    /// <summary>A still image: one frame at the start.</summary>
    public static FrameIndex SingleFrame(double time) => new([time], true);

    /// <summary>Frames known for sure: no frame read later can come before the last of them.</summary>
    public int Count => _times.Length;

    /// <summary>The whole file has been read: <see cref="Count"/> is the real total and Last can be used.</summary>
    public bool IsComplete { get; }

    public double TimeOf(int index) => _times[index];

    /// <summary>Seconds since the first frame: what the timecode shows.</summary>
    public double TimecodeOf(int index) => _times[index] - _times[0];

    /// <summary>The frame whose timestamp is this one (within <see cref="MatchTolerance"/>), or null.</summary>
    public int? Find(double time)
    {
        var nearest = Nearest(time);
        return nearest >= 0 && Math.Abs(_times[nearest] - time) <= MatchTolerance ? nearest : null;
    }

    /// <summary>
    /// The frame on screen at this absolute time: the last one starting at or before it; the first frame for a time before the start.
    /// Null when the time is past the indexed part of an index still being read.
    /// </summary>
    public int? FrameShownAt(double time)
    {
        if (_times.Length == 0)
        {
            return null;
        }

        var position = Array.BinarySearch(_times, time + MatchTolerance);
        var index = position >= 0 ? position : ~position - 1;
        if (index >= _times.Length - 1 && !IsComplete && time > _times[^1] + MatchTolerance)
        {
            return null;
        }

        return Math.Max(0, index);
    }

    private int Nearest(double time)
    {
        if (_times.Length == 0)
        {
            return -1;
        }

        var position = Array.BinarySearch(_times, time);
        if (position >= 0)
        {
            return position;
        }

        var after = ~position;
        if (after == 0)
        {
            return 0;
        }

        if (after >= _times.Length)
        {
            return _times.Length - 1;
        }

        return time - _times[after - 1] <= _times[after] - time ? after - 1 : after;
    }

    public override string ToString() => string.Create(CultureInfo.InvariantCulture, $"{Count} frames{(IsComplete ? "" : " so far")}");
}

/// <summary>
/// Builds a <see cref="FrameIndex"/> from ffprobe packet lines (<c>pts_time,dts_time,flags</c>), which arrive in decoding order.
/// Not thread safe: one reader feeds it, snapshots are immutable.
/// </summary>
public sealed class FrameIndexBuilder
{
    /// <summary>When a file has no decoding timestamps, a frame further back than this many packets is taken as settled.</summary>
    private const int ReorderWindow = 64;

    private readonly List<double> _times = [];
    private double _lastDecodeTime = double.NegativeInfinity;
    private bool _decodeTimesMissing;

    public int Count => _times.Count;

    /// <summary>Reads one line; false when it is not a packet line or the packet is not a frame that is shown.</summary>
    public bool Add(string line)
    {
        ArgumentNullException.ThrowIfNull(line);
        var fields = line.Trim().Split(',');
        if (fields.Length < 2)
        {
            return false;
        }

        var presentation = ParseTime(fields[0]);
        var decode = ParseTime(fields[1]);
        var flags = fields.Length > 2 ? fields[2] : "";

        // Packets the demuxer marks to discard (edit lists, pre-roll) are never shown.
        if (flags.Contains('D', StringComparison.Ordinal))
        {
            return false;
        }

        if (decode is { } dts)
        {
            _lastDecodeTime = Math.Max(_lastDecodeTime, dts);
        }
        else
        {
            _decodeTimesMissing = true;
        }

        if ((presentation ?? decode) is not { } time)
        {
            return false;
        }

        // Packets come nearly sorted (B-frames swap a few): insert from the end.
        var at = _times.Count;
        while (at > 0 && _times[at - 1] > time)
        {
            at--;
        }

        _times.Insert(at, time);

        return true;
    }

    /// <summary>What is known now. Before the end, only the frames that no later packet can come before.</summary>
    public FrameIndex Snapshot(bool complete)
    {
        if (complete)
        {
            return new FrameIndex(_times, true);
        }

        int settled;
        if (_decodeTimesMissing)
        {
            settled = Math.Max(0, _times.Count - ReorderWindow);
        }
        else
        {
            // A packet is never shown before it is decoded, and decoding times only grow: everything before the last one read is final.
            var position = _times.BinarySearch(_lastDecodeTime);
            settled = position >= 0 ? position : ~position;
        }

        var known = _times.GetRange(0, settled);
        return new FrameIndex(known, false);
    }

    private static double? ParseTime(string text) =>
        double.TryParse(text, NumberStyles.Float, CultureInfo.InvariantCulture, out var value) && double.IsFinite(value) ? value : null;
}
