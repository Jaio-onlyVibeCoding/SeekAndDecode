namespace SeekAndDecode.Core.Ltc;

/// <summary>What ends a segment of continuous LTC (spec/58 "Read tab").</summary>
public enum LtcSegmentEnd
{
    /// <summary>The next frame is not the one expected.</summary>
    Jump,

    /// <summary>More than 2 frames without a valid frame.</summary>
    NoSignal,

    DirectionChange,
    EndOfFile,
}

/// <summary>
/// A continuous part of the LTC: where it is in the file (samples), its first and last timecode, its direction and rate, and what ends it.
/// <paramref name="SamplesPerFrame"/> is measured over the segment; <paramref name="Rate"/> is the nominal rate it matches best.
/// </summary>
public sealed record LtcSegment(
    LtcDirection Direction,
    double StartSample,
    double EndSample,
    Timecode First,
    Timecode Last,
    long Frames,
    bool DropFrame,
    uint UserBits,
    double SamplesPerFrame,
    LtcRateInfo Rate,
    LtcSegmentEnd End)
{
    public double MeasuredFps(int sampleRate) => sampleRate / SamplesPerFrame;
}

/// <summary>
/// The timecode at sample 0 of the file: the frame running there and how far into it sample 0 lies (0 up to one frame; decision M5d2-1).
/// </summary>
public sealed record LtcStartOfFile(Timecode Label, LtcRateInfo Rate, double OffsetSamples, int SampleRate)
{
    public double OffsetMilliseconds => OffsetSamples * 1000 / SampleRate;
}

/// <summary>Everything one read found (spec/58 "Read tab").</summary>
public sealed record LtcReadResult(int SampleRate, long TotalSamples, IReadOnlyList<LtcSegment> Segments, int MoreSegments, LtcStartOfFile? Start, double Peak)
{
    public const int MaxSegments = 1000;

    /// <summary>The peak of the channel in dBFS (null for silence).</summary>
    public double? PeakDbfs => Peak > 0 ? 20 * Math.Log10(Peak) : null;

    public bool Found => Segments.Count > 0;
}

/// <summary>
/// Turns the frames of an <see cref="LtcReader"/> into segments, works out each segment's rate from the measured frame length (23.976 is
/// told from 24 and 29.97 from 30) and the frame numbers, and counts back from the first forward frame to sample 0. Bounded memory.
/// </summary>
public sealed class LtcAnalysis
{
    private static readonly LtcRateInfo Count24 = LtcRateInfo.Of(LtcFrameRate.Fps24);
    private static readonly LtcRateInfo Count25 = LtcRateInfo.Of(LtcFrameRate.Fps25);
    private static readonly LtcRateInfo Count30 = LtcRateInfo.Of(LtcFrameRate.Fps30);
    private static readonly LtcRateInfo CountDf = LtcRateInfo.Of(LtcFrameRate.Fps29_97Df);

    private readonly int _sampleRate;
    private readonly List<LtcSegment> _segments = [];
    private int _moreSegments;
    private LtcStartOfFile? _start;

    private LtcReadFrame _first;
    private LtcReadFrame _last;
    private long _frames;
    private long _steps;
    private int _maxFrame;
    private bool _open;

    /// <summary>A frame that did not follow the open segment, waiting for the next frame to tell a damaged frame from a jump.</summary>
    private LtcReadFrame? _held;

    public LtcAnalysis(int sampleRate)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 1);
        _sampleRate = sampleRate;
    }

    /// <summary>Frames read so far (for progress text).</summary>
    public long FramesRead { get; private set; }

    public void Add(LtcReadFrame frame)
    {
        FramesRead++;
        if (_held is { } held)
        {
            // A frame that did not follow waits for the next one: when that one carries on the segment, the held frame was a damaged
            // frame and is dropped; otherwise it was a real jump and starts its own segment
            _held = null;
            if (_open && Step(frame) is { } step && step <= 3 && frame.Direction == _last.Direction && FollowsLast(frame, step))
            {
                Extend(frame, step);
                return;
            }

            Close(LtcSegmentEnd.Jump);
            Begin(held);
        }

        if (!_open)
        {
            Begin(frame);
            return;
        }

        if (frame.Direction != _last.Direction)
        {
            Close(LtcSegmentEnd.DirectionChange);
            Begin(frame);
            return;
        }

        var next = Step(frame);
        if (next > 3)
        {
            Close(LtcSegmentEnd.NoSignal);
            Begin(frame);
            return;
        }

        if (!FollowsLast(frame, next))
        {
            _held = frame;
            return;
        }

        Extend(frame, next);
    }

    private int Step(LtcReadFrame frame) => Math.Max(1, (int)Math.Round((frame.StartSample - _last.StartSample) / Period()));

    private bool FollowsLast(LtcReadFrame frame, int step) =>
        Follows(_last.Label, frame.Label, frame.DropFrame, Math.Max(_maxFrame, frame.Label.Frames), frame.Direction == LtcDirection.Forward ? step : -step);

    private void Extend(LtcReadFrame frame, int step)
    {
        _maxFrame = Math.Max(_maxFrame, frame.Label.Frames);
        _steps += step;
        _frames++;
        _last = frame;
    }

    public LtcReadResult Finish(long totalSamples, double peak)
    {
        if (_held is { } held)
        {
            _held = null;
            Close(LtcSegmentEnd.Jump);
            Begin(held);
        }

        if (_open)
        {
            Close(LtcSegmentEnd.EndOfFile);
        }

        return new LtcReadResult(_sampleRate, totalSamples, _segments, _moreSegments, _start, peak);
    }

    /// <summary>The nominal rate of a segment: the frame numbers say how many frames a second count, the measured length picks among them.</summary>
    public static LtcRateInfo MatchRate(double measuredFps, bool dropFrame, int maxFrame)
    {
        if (dropFrame)
        {
            return CountDf;
        }

        LtcFrameRate[] candidates = maxFrame >= 25 ? [LtcFrameRate.Fps29_97Ndf, LtcFrameRate.Fps30]
            : maxFrame == 24 ? [LtcFrameRate.Fps25]
            : [LtcFrameRate.Fps23_976, LtcFrameRate.Fps24, LtcFrameRate.Fps25, LtcFrameRate.Fps29_97Ndf, LtcFrameRate.Fps30];
        return candidates.Select(LtcRateInfo.Of).MinBy(r => Math.Abs(((double)r.Numerator / r.Denominator) - measuredFps))!;
    }

    /// <summary>True when <paramref name="next"/> is <paramref name="step"/> frames after (or before) <paramref name="previous"/>.</summary>
    public static bool Follows(Timecode previous, Timecode next, bool dropFrame, int maxFrame, int step)
    {
        LtcRateInfo[] counts = dropFrame ? [CountDf] : maxFrame >= 25 ? [Count30] : maxFrame == 24 ? [Count25, Count30] : [Count24, Count25, Count30];
        foreach (var count in counts)
        {
            if (previous.Frames >= count.FramesPerSecond || next.Frames >= count.FramesPerSecond)
            {
                continue;
            }

            if (dropFrame && (count.IsDroppedLabel(previous.Minutes, previous.Seconds, previous.Frames) || count.IsDroppedLabel(next.Minutes, next.Seconds, next.Frames)))
            {
                continue;
            }

            var day = count.FramesPerDay;
            var expected = (((count.FrameNumber(previous.Hours, previous.Minutes, previous.Seconds, previous.Frames) + step) % day) + day) % day;
            if (count.LabelOf(expected) == next)
            {
                return true;
            }
        }

        return false;
    }

    private void Begin(LtcReadFrame frame)
    {
        _first = frame;
        _last = frame;
        _frames = 1;
        _steps = 0;
        _maxFrame = frame.Label.Frames;
        _open = true;
    }

    private double Period() => _steps > 0 ? (_last.StartSample - _first.StartSample) / _steps : Math.Max(1, _last.EndSample - _last.StartSample);

    private void Close(LtcSegmentEnd end)
    {
        _open = false;
        var period = Period();
        var rate = MatchRate(_sampleRate / period, _first.DropFrame, _maxFrame);
        var segment = new LtcSegment(_first.Direction, _first.StartSample, _last.StartSample + period, _first.Label, _last.Label, _frames,
            _first.DropFrame, _first.UserBits, period, rate, end);
        if (_start is null && segment.Direction == LtcDirection.Forward)
        {
            _start = CountBack(segment);
        }

        if (_segments.Count < LtcReadResult.MaxSegments)
        {
            _segments.Add(segment);
        }
        else
        {
            _moreSegments++;
        }
    }

    /// <summary>From the first forward frame back to sample 0 (decision M5d2-1).</summary>
    private LtcStartOfFile CountBack(LtcSegment segment)
    {
        var rate = segment.Rate;

        // The exact rational rate (spec/58), unless the LTC really runs at another speed (varispeed, more than 0.5 % off): a short segment
        // measures its frame length roughly, and the error would grow with every frame counted back
        var exact = (double)_sampleRate * rate.Denominator / rate.Numerator;
        var perFrame = Math.Abs(segment.SamplesPerFrame - exact) / exact < 0.005 ? exact : segment.SamplesPerFrame;
        var framesBefore = segment.StartSample / perFrame;
        var whole = Math.Round(framesBefore);
        if (Math.Abs(framesBefore - whole) * perFrame < 0.05)
        {
            framesBefore = whole;
        }

        var back = (long)Math.Ceiling(framesBefore);
        var day = rate.FramesPerDay;
        var first = rate.FrameNumber(segment.First.Hours, segment.First.Minutes, segment.First.Seconds, segment.First.Frames);
        var label = rate.LabelOf((((first - back) % day) + day) % day);
        var offset = (back - framesBefore) * perFrame;
        return new LtcStartOfFile(label, rate, offset, _sampleRate);
    }
}
