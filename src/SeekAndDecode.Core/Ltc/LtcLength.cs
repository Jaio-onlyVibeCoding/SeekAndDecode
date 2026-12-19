using System.Globalization;
using SeekAndDecode.Core.Renaming;

namespace SeekAndDecode.Core.Ltc;

/// <summary>How the length of the timecode is given on the Timecoder page (spec/58): a duration or the last frame.</summary>
public enum LtcLengthMode
{
    Duration,
    End,
}

/// <summary>
/// The frames a Timecoder file holds: <see cref="FrameCount"/> frames from <see cref="StartFrame"/> (frame number since 00:00:00:00).
/// The count may pass midnight: the labels then wrap to 00:00:00:00 (spec/58).
/// </summary>
public sealed record LtcSpan(LtcRateInfo Rate, long StartFrame, long FrameCount)
{
    public Timecode Start => Rate.LabelOf(StartFrame);

    /// <summary>The LAST frame included (spec/58).</summary>
    public Timecode End => Rate.LabelOf(StartFrame + FrameCount - 1);

    /// <summary>The length as hh:mm:ss:ff counted like the rate's timecode (decision M5d-3); 24 hours is 24:00:00:00.</summary>
    public Timecode Duration => FrameCount >= Rate.FramesPerDay ? new Timecode(24, 0, 0, 0) : Rate.LabelOf(FrameCount);

    /// <summary>The label of the i-th frame of the file (0-based).</summary>
    public Timecode LabelAt(long index) => Rate.LabelOf(StartFrame + index);
}

/// <summary>The span from the page's fields, or the reason each field is refused (the active length field only).</summary>
public sealed record LtcSpanResult(LtcSpan? Span, string? StartError, string? LengthError)
{
    public bool IsValid => Span is not null;
}

/// <summary>Turns the start and the length fields of the Timecoder into a span (spec/58, decision M5d-3).</summary>
public static class LtcSpans
{
    public static LtcSpanResult Resolve(LtcFrameRate frameRate, string? start, LtcLengthMode mode, string? duration, string? end)
    {
        var rate = LtcRateInfo.Of(frameRate);
        var startParse = TimecodeParser.ParseTimecode(start, rate);
        var lengthError = (string?)null;
        long count = 0;
        if (mode == LtcLengthMode.Duration)
        {
            var parse = TimecodeParser.ParseDuration(duration, rate);
            lengthError = parse.Error;
            if (parse.IsValid)
            {
                var value = parse.Value;
                count = rate.FrameNumber(value.Hours, value.Minutes, value.Seconds, value.Frames);
                if (count < 1)
                {
                    lengthError = "At least 1 frame (00:00:00:01)";
                }
            }
        }
        else
        {
            var parse = TimecodeParser.ParseTimecode(end, rate);
            lengthError = parse.Error;
            if (parse.IsValid && startParse.IsValid)
            {
                var endFrame = FrameOf(rate, parse.Value);
                var startFrame = FrameOf(rate, startParse.Value);
                var day = rate.FramesPerDay;
                count = ((((endFrame - startFrame) % day) + day) % day) + 1;
            }
        }

        if (!startParse.IsValid || lengthError is not null)
        {
            return new LtcSpanResult(null, startParse.Error, lengthError);
        }

        return new LtcSpanResult(new LtcSpan(rate, FrameOf(rate, startParse.Value), count), null, null);
    }

    private static long FrameOf(LtcRateInfo rate, Timecode value) => rate.FrameNumber(value.Hours, value.Minutes, value.Seconds, value.Frames);
}

/// <summary>The proposed output name of the Timecoder and the check of a typed one (spec/58, decision M5d-3).</summary>
public static class LtcFileName
{
    public const string Extension = ".wav";

    /// <summary>"LTC_25fps_00-00-00-00_10m00s.wav", "LTC_2997DF_01-00-00-00_1h00m00s.wav", "LTC_24fps_00-00-00-00_00m05s12f.wav".</summary>
    public static string Propose(LtcSpan span)
    {
        ArgumentNullException.ThrowIfNull(span);
        var start = span.Start;
        var length = span.Duration;
        var hours = length.Hours > 0 ? string.Create(CultureInfo.InvariantCulture, $"{length.Hours}h") : "";
        var frames = length.Frames > 0 ? string.Create(CultureInfo.InvariantCulture, $"{length.Frames:00}f") : "";
        return string.Create(
            CultureInfo.InvariantCulture,
            $"LTC_{span.Rate.NameToken}_{start.Hours:00}-{start.Minutes:00}-{start.Seconds:00}-{start.Frames:00}_{hours}{length.Minutes:00}m{length.Seconds:00}s{frames}{Extension}");
    }

    /// <summary>The name written to disk: the typed name, with ".wav" added when it does not end with it (spec/58: always .wav).</summary>
    public static string Final(string? typed)
    {
        var name = (typed ?? "").Trim();
        return name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name[..^Extension.Length] + Extension : name + Extension;
    }

    /// <summary>Why the typed name cannot be used, or null; characters are flagged, never replaced (spec/58).</summary>
    public static string? Validate(string? typed)
    {
        var name = (typed ?? "").Trim();
        var stem = name.EndsWith(Extension, StringComparison.OrdinalIgnoreCase) ? name[..^Extension.Length] : name;
        return string.IsNullOrWhiteSpace(stem) ? "The name is empty" : RenamePlanner.ValidateName(Final(name)) ?? RenamePlanner.ValidateName(stem);
    }
}

/// <summary>
/// A batch of Timecoder files (decision M5d-7): <c>count</c> files of the same length, each starting <c>offset</c> after the start of the
/// previous one (labels wrap at midnight).
/// </summary>
public sealed record LtcBatchResult(IReadOnlyList<LtcSpan>? Spans, string? CountError, string? OffsetError, string? Warning)
{
    public bool IsValid => Spans is not null;
}

public static class LtcBatch
{
    public const int MaxFiles = 100;

    /// <summary>The spans of the batch from the first file; count 1 is the first file alone (the offset is then not read).</summary>
    public static LtcBatchResult Plan(LtcSpan first, int count, string? offset)
    {
        ArgumentNullException.ThrowIfNull(first);
        if (count is < 1 or > MaxFiles)
        {
            return new LtcBatchResult(null, $"From 1 to {MaxFiles} files", null, null);
        }

        if (count == 1)
        {
            return new LtcBatchResult([first], null, null, null);
        }

        var parse = TimecodeParser.ParseDuration(offset, first.Rate);
        if (!parse.IsValid)
        {
            return new LtcBatchResult(null, null, parse.Error, null);
        }

        var value = parse.Value;
        var step = first.Rate.FrameNumber(value.Hours, value.Minutes, value.Seconds, value.Frames);
        if (step < 1)
        {
            return new LtcBatchResult(null, null, "At least 1 frame (00:00:00:01)", null);
        }

        var day = first.Rate.FramesPerDay;
        var spans = Enumerable.Range(0, count).Select(i => first with { StartFrame = (first.StartFrame + (i * step)) % day }).ToList();
        var warning = step < first.FrameCount ? "The offset is shorter than the length: the files overlap" : null;
        return new LtcBatchResult(spans, null, null, warning);
    }

    /// <summary>
    /// The names of the batch: each file's proposal, or the typed name with _01, _02 ... (_001 from 100 files) before ".wav" when the user
    /// edited it. One file keeps its name as it is.
    /// </summary>
    public static IReadOnlyList<string> Names(IReadOnlyList<LtcSpan> spans, string? typedName, bool edited)
    {
        ArgumentNullException.ThrowIfNull(spans);
        if (!edited)
        {
            return [.. spans.Select(LtcFileName.Propose)];
        }

        var final = LtcFileName.Final(typedName);
        if (spans.Count == 1)
        {
            return [final];
        }

        var stem = final[..^LtcFileName.Extension.Length];
        var digits = Math.Max(2, spans.Count.ToString(CultureInfo.InvariantCulture).Length);
        return [.. Enumerable.Range(1, spans.Count).Select(i => $"{stem}_{i.ToString(CultureInfo.InvariantCulture).PadLeft(digits, '0')}{LtcFileName.Extension}")];
    }
}
