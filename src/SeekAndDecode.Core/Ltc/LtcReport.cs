using System.Globalization;
using System.Text;

namespace SeekAndDecode.Core.Ltc;

/// <summary>
/// The timecode a file declares in its metadata (spec/58 "Read tab"): a <c>timecode</c> tag (text such as 01:00:00:00) or the bext
/// TimeReference of a WAV (samples since midnight at <paramref name="TimeReferenceRate"/>).
/// </summary>
public sealed record LtcDeclaredTimecode(string Source, string? Text, long? TimeReference = null, int TimeReferenceRate = 0)
{
    /// <summary>
    /// How far the declared start is from the start read in the LTC, in frames of the read rate (positive: the metadata is later).
    /// Null when the declared text is not a timecode of that rate.
    /// </summary>
    public double? DifferenceFrames(LtcStartOfFile start)
    {
        ArgumentNullException.ThrowIfNull(start);
        var rate = start.Rate;
        double declared;
        if (TimeReference is { } samples && TimeReferenceRate > 0)
        {
            // The bext reference is real time (the 1001 rates run slower than their labels), as the Generate tab writes it
            declared = samples / (double)TimeReferenceRate * rate.Numerator / rate.Denominator;
        }
        else
        {
            var parsed = TimecodeParser.ParseTimecode(Text, rate);
            if (parsed.Error is not null)
            {
                return null;
            }

            var v = parsed.Value;
            declared = rate.FrameNumber(v.Hours, v.Minutes, v.Seconds, v.Frames);
        }

        var actual = rate.FrameNumber(start.Label.Hours, start.Label.Minutes, start.Label.Seconds, start.Label.Frames)
            + (start.OffsetSamples * rate.Numerator / rate.Denominator / start.SampleRate);
        var day = (double)rate.FramesPerDay;
        var difference = (declared - actual) % day;
        if (difference > day / 2)
        {
            difference -= day;
        }
        else if (difference <= -day / 2)
        {
            difference += day;
        }

        return difference;
    }

    /// <summary>What the metadata says, as shown: the tag text, or the bext reference as a timecode of the read rate.</summary>
    public string Display(LtcRateInfo? rate)
    {
        if (TimeReference is { } samples && TimeReferenceRate > 0)
        {
            if (rate is null)
            {
                return string.Create(CultureInfo.InvariantCulture, $"{samples} samples");
            }

            var frames = (long)Math.Round(samples / (double)TimeReferenceRate * rate.Numerator / rate.Denominator);
            return rate.LabelOf(frames % rate.FramesPerDay).Format(rate);
        }

        return Text ?? "";
    }
}

/// <summary>The texts of a read (spec/58 "Read tab"): start of file, positions, differences and the plain-text report of Copy report.</summary>
public static class LtcReport
{
    /// <summary><c>01:00:00:00 +12.4 ms (595 samples at 48 kHz)</c> (decision M5d2-1).</summary>
    public static string StartText(LtcStartOfFile start)
    {
        ArgumentNullException.ThrowIfNull(start);
        return string.Create(CultureInfo.InvariantCulture,
            $"{start.Label.Format(start.Rate)} +{start.OffsetMilliseconds:0.0} ms ({Math.Round(start.OffsetSamples):0} samples at {KiloHertz(start.SampleRate)})");
    }

    /// <summary>A position in the file: <c>mm:ss.mmm</c>, with hours when there are some.</summary>
    public static string Position(double sample, int sampleRate)
    {
        var time = TimeSpan.FromSeconds(Math.Max(0, sample) / sampleRate);
        return time.TotalHours >= 1
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)time.TotalHours}:{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}")
            : string.Create(CultureInfo.InvariantCulture, $"{time.Minutes:00}:{time.Seconds:00}.{time.Milliseconds:000}");
    }

    /// <summary><c>+2 frames (+80.0 ms)</c>, <c>0 frames (+0.3 ms)</c>.</summary>
    public static string DifferenceText(double frames, LtcRateInfo rate)
    {
        ArgumentNullException.ThrowIfNull(rate);
        var ms = frames * rate.Denominator / rate.Numerator * 1000;
        var whole = Math.Round(frames, MidpointRounding.AwayFromZero);
        if (whole == 0)
        {
            whole = 0; // never "-0"
        }
        return string.Create(CultureInfo.InvariantCulture,
            $"{(whole > 0 ? "+" : "")}{whole:0} frame{(Math.Abs(whole) == 1 ? "" : "s")} ({(ms >= 0 ? "+" : "")}{ms:0.0} ms)");
    }

    public static string EndText(LtcSegmentEnd end) => end switch
    {
        LtcSegmentEnd.Jump => "Jump",
        LtcSegmentEnd.NoSignal => "No signal",
        LtcSegmentEnd.DirectionChange => "Direction change",
        _ => "End of file",
    };

    public static string KiloHertz(int sampleRate) =>
        string.Create(CultureInfo.InvariantCulture, $"{sampleRate / 1000.0:0.###} kHz");

    /// <summary>The rate a segment matches, with the measured one when it is off by more than 0.1 % (varispeed).</summary>
    public static string RateText(LtcSegment segment, int sampleRate)
    {
        ArgumentNullException.ThrowIfNull(segment);
        var nominal = (double)segment.Rate.Numerator / segment.Rate.Denominator;
        var measured = segment.MeasuredFps(sampleRate);
        return Math.Abs(measured - nominal) / nominal > 0.001
            ? string.Create(CultureInfo.InvariantCulture, $"{segment.Rate.Label} (measured {measured:0.000} fps)")
            : segment.Rate.Label;
    }

    /// <summary>The whole result as plain text, one value per line (Copy report, decision M5d2-2).</summary>
    public static string Text(string path, string stream, string channel, LtcReadResult result, LtcDeclaredTimecode? declared)
    {
        ArgumentNullException.ThrowIfNull(result);
        var sr = result.SampleRate;
        var text = new StringBuilder();
        void Line(string name, string value) => text.Append(name).Append(": ").Append(value).Append("\r\n");
        Line("File", path);
        Line("Audio", stream);
        Line("Channel", channel);
        Line("Length", Position(result.TotalSamples, sr));
        if (!result.Found)
        {
            Line("LTC", "none found");
            return text.ToString();
        }

        var main = result.Segments.FirstOrDefault(s => s.Direction == LtcDirection.Forward) ?? result.Segments[0];
        Line("Start of file", result.Start is { } start ? StartText(start) : "not counted (no forward LTC)");
        Line("First timecode", $"{result.Segments[0].First.Format(result.Segments[0].Rate)} at {Position(result.Segments[0].StartSample, sr)}");
        var last = result.Segments[^1];
        Line("Last timecode", $"{last.Last.Format(last.Rate)} at {Position(last.EndSample, sr)}");
        Line("Frame rate", RateText(main, sr));
        Line("Drop frame", main.DropFrame ? "yes" : "no");
        Line("User bits", main.UserBits.ToString("X8", CultureInfo.InvariantCulture));
        Line("Level", result.PeakDbfs is { } db ? string.Create(CultureInfo.InvariantCulture, $"{db:0.0} dBFS peak") : "silence");
        if (declared is null)
        {
            Line("Declared timecode", "none in the file");
        }
        else
        {
            var difference = result.Start is { } s ? declared.DifferenceFrames(s) : null;
            Line("Declared timecode", $"{declared.Display(main.Rate)} ({declared.Source})"
                + (difference is { } d ? ", difference " + DifferenceText(d, main.Rate) : ""));
        }

        Line("Segments", string.Create(CultureInfo.InvariantCulture, $"{result.Segments.Count + result.MoreSegments}"));
        foreach (var segment in result.Segments)
        {
            text.Append(string.Create(CultureInfo.InvariantCulture,
                $"  {Position(segment.StartSample, sr)} - {Position(segment.EndSample, sr)}  {segment.First.Format(segment.Rate)} - {segment.Last.Format(segment.Rate)}  {segment.Direction}  {segment.Frames} frames  {RateText(segment, sr)}  {EndText(segment.End)}\r\n"));
        }

        if (result.MoreSegments > 0)
        {
            text.Append(string.Create(CultureInfo.InvariantCulture, $"  and {result.MoreSegments} more\r\n"));
        }

        return text.ToString();
    }
}
