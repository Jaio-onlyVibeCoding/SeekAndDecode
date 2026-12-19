using SeekAndDecode.Core.Ltc;

namespace SeekAndDecode.Core.Tests.Ltc;

/// <summary>The timecode reader (spec/58 "Read tab", decisions M5d2-1, M5d2-2) on signals made by the M5d encoder.</summary>
public class LtcReaderTests
{
    private const int Rate48 = 48000;

    public static TheoryData<LtcFrameRate> AllRates() => [.. Enum.GetValues<LtcFrameRate>()];

    private static float[] Encode(LtcFrameRate frameRate, string start, string duration, int sampleRate = Rate48, double level = -6, uint userBits = 0)
    {
        var span = LtcSpans.Resolve(frameRate, start, LtcLengthMode.Duration, duration, null).Span!;
        var encoder = new LtcEncoder(span, sampleRate, level, userBits);
        var buffer = new double[encoder.TotalSamples];
        encoder.Render(buffer);
        return [.. buffer.Select(v => (float)v)];
    }

    private static LtcReadResult Read(float[] samples, int sampleRate = Rate48, int chunk = 4096)
    {
        var analysis = new LtcAnalysis(sampleRate);
        var reader = new LtcReader(sampleRate, analysis.Add);
        for (var i = 0; i < samples.Length; i += chunk)
        {
            reader.Feed(samples.AsSpan(i, Math.Min(chunk, samples.Length - i)));
        }

        reader.Finish();
        return analysis.Finish(reader.SamplesRead, reader.Peak);
    }

    private static float[] Silence(double samples) => new float[(int)samples];

    private static float[] Join(params float[][] parts) => [.. parts.SelectMany(p => p)];

    [Theory]
    [MemberData(nameof(AllRates))]
    public void Every_rate_is_read_as_one_forward_segment_with_its_rate_and_the_exact_start(LtcFrameRate frameRate)
    {
        var rate = LtcRateInfo.Of(frameRate);
        var start = rate.DropFrame ? "01:00:58;00" : "01:00:58:00";

        var result = Read(Encode(frameRate, start, "00:00:05:00", userBits: 0x1234ABCD));

        var segment = Assert.Single(result.Segments);
        Assert.Equal(LtcDirection.Forward, segment.Direction);
        Assert.Equal(LtcSegmentEnd.EndOfFile, segment.End);
        Assert.Same(rate, segment.Rate);
        Assert.Equal(0x1234ABCDu, segment.UserBits);
        Assert.Equal(rate.DropFrame, segment.DropFrame);
        Assert.InRange(segment.MeasuredFps(Rate48), ((double)rate.Numerator / rate.Denominator) - 0.002, ((double)rate.Numerator / rate.Denominator) + 0.002);
        var parsed = TimecodeParser.ParseTimecode(start, rate).Value;
        Assert.Equal(parsed, result.Start!.Label);
        Assert.InRange(result.Start.OffsetSamples, 0, 0.05);
        Assert.InRange(result.PeakDbfs!.Value, -6.1, -5.9);
    }

    [Theory]
    [InlineData(0.5, 123.4)]
    [InlineData(2.0, 0.0)]
    [InlineData(0.0, 777.25)]
    public void After_silence_the_start_is_counted_back_to_sample_0(double seconds, double extraSamples)
    {
        var rate = LtcRateInfo.Of(LtcFrameRate.Fps25);
        var lead = (seconds * Rate48) + extraSamples;
        var whole = (int)lead;
        var signal = Encode(LtcFrameRate.Fps25, "10:00:00:00", "00:00:04:00");

        var result = Read(Join(Silence(whole), signal));

        // The frame running at sample 0 and how far into it sample 0 lies
        const double perFrame = Rate48 / 25.0;
        var back = (long)Math.Ceiling(whole / perFrame);
        var expected = rate.LabelOf(rate.FrameNumber(10, 0, 0, 0) - back);
        Assert.Equal(expected, result.Start!.Label);
        Assert.InRange(result.Start.OffsetSamples, (back * perFrame) - whole - 0.1, (back * perFrame) - whole + 0.1);
        Assert.Equal(result.Start.OffsetSamples * 1000 / Rate48, result.Start.OffsetMilliseconds, 9);
    }

    [Fact]
    public void Low_level_and_noise_still_read()
    {
        var random = new Random(2024);
        var signal = Encode(LtcFrameRate.Fps29_97Df, "00:59:59;00", "00:00:03;00", level: -40);
        var noise = (float)Math.Pow(10, -60 / 20.0);
        var noisy = signal.Select(v => v + (noise * (float)((random.NextDouble() * 2) - 1))).ToArray();

        var result = Read(noisy);

        var segment = Assert.Single(result.Segments);
        Assert.Equal(LtcRateInfo.Of(LtcFrameRate.Fps29_97Df), segment.Rate);
        Assert.Equal(new Timecode(0, 59, 59, 0), result.Start!.Label);
    }

    [Fact]
    public void Reversed_audio_is_one_backward_segment_with_falling_timecode_and_no_start()
    {
        var signal = Encode(LtcFrameRate.Fps25, "02:00:00:00", "00:00:03:00");
        Array.Reverse(signal);

        var result = Read(signal);

        var segment = Assert.Single(result.Segments);
        Assert.Equal(LtcDirection.Backward, segment.Direction);
        // The last frame of the file has no closing edge, so reversed it cannot be read: the first one read is the one before
        Assert.Equal(new Timecode(2, 0, 2, 23), segment.First);
        Assert.InRange(segment.Frames, 73, 75);
        Assert.True(segment.Last.Seconds == 0 && segment.Last.Frames <= 1);
        Assert.Null(result.Start);
    }

    [Fact]
    public void Forward_then_backward_is_two_segments_ended_by_a_direction_change()
    {
        var forward = Encode(LtcFrameRate.Fps25, "03:00:00:00", "00:00:02:00");
        var backward = Encode(LtcFrameRate.Fps25, "03:00:00:00", "00:00:02:00");
        Array.Reverse(backward);

        var result = Read(Join(forward, backward));

        Assert.Equal([LtcDirection.Forward, LtcDirection.Backward], result.Segments.Select(s => s.Direction));
        Assert.Equal(LtcSegmentEnd.DirectionChange, result.Segments[0].End);
        Assert.Equal(new Timecode(3, 0, 0, 0), result.Start!.Label);
    }

    [Fact]
    public void A_jump_and_a_gap_end_their_segments()
    {
        var result = Read(Join(
            Encode(LtcFrameRate.Fps25, "01:00:00:00", "00:00:02:00"),
            Encode(LtcFrameRate.Fps25, "05:00:00:00", "00:00:02:00"),
            Silence(Rate48),
            Encode(LtcFrameRate.Fps25, "05:00:03:00", "00:00:02:00")));

        Assert.Equal(3, result.Segments.Count);
        Assert.Equal([LtcSegmentEnd.Jump, LtcSegmentEnd.NoSignal, LtcSegmentEnd.EndOfFile], result.Segments.Select(s => s.End));
        Assert.Equal(new Timecode(5, 0, 0, 1), result.Segments[1].First with { Frames = 1 });
        Assert.InRange(result.Segments[2].StartSample, (5 * Rate48) - 1, (5 * Rate48) + Rate48 / 25.0 + 1);
        Assert.Equal(new Timecode(1, 0, 0, 0), result.Start!.Label);
    }

    [Fact]
    public void Midnight_does_not_break_a_segment()
    {
        var result = Read(Encode(LtcFrameRate.Fps24, "23:59:59:00", "00:00:03:00"));

        var segment = Assert.Single(result.Segments);
        Assert.Equal(new Timecode(0, 0, 1, 23), segment.Last);
        Assert.Equal(LtcRateInfo.Of(LtcFrameRate.Fps24), segment.Rate);
    }

    [Theory]
    [InlineData(44100)]
    [InlineData(52800)]
    public void Speed_off_by_ten_percent_still_reads_and_reports_the_measured_rate(int playedAs)
    {
        // Written at 48 kHz, read as if it were at another rate: the same samples run faster or slower
        var result = Read(Encode(LtcFrameRate.Fps25, "01:00:00:00", "00:00:04:00"), playedAs);

        var segment = Assert.Single(result.Segments);
        Assert.InRange(segment.MeasuredFps(playedAs), 25.0 * playedAs / Rate48 - 0.01, 25.0 * playedAs / Rate48 + 0.01);
        Assert.Equal(new Timecode(1, 0, 3, 24), segment.Last);
    }

    [Fact]
    public void Chunk_size_does_not_change_the_result()
    {
        var signal = Join(Silence(1234), Encode(LtcFrameRate.Fps23_976, "00:10:00:00", "00:00:03:00"));

        var whole = Read(signal, chunk: signal.Length);
        var single = Read(signal, chunk: 1);
        var odd = Read(signal, chunk: 997);

        Assert.Equal(whole.Segments, single.Segments);
        Assert.Equal(whole.Segments, odd.Segments);
        Assert.Equal(whole.Start, single.Start);
        Assert.Same(LtcRateInfo.Of(LtcFrameRate.Fps23_976), whole.Segments[0].Rate);
    }

    [Fact]
    public void Silence_and_noise_find_nothing()
    {
        var random = new Random(7);
        var noise = Enumerable.Range(0, Rate48 * 2).Select(_ => (float)((random.NextDouble() * 2) - 1) * 0.3f).ToArray();

        Assert.False(Read(Silence(Rate48)).Found);
        Assert.Null(Read(Silence(Rate48)).PeakDbfs);
        Assert.False(Read(noise).Found);
    }

    [Theory]
    [InlineData(29.97, false, 29, LtcFrameRate.Fps29_97Ndf)]
    [InlineData(30.0, false, 29, LtcFrameRate.Fps30)]
    [InlineData(23.976, false, 23, LtcFrameRate.Fps23_976)]
    [InlineData(24.0, false, 23, LtcFrameRate.Fps24)]
    [InlineData(25.0, false, 24, LtcFrameRate.Fps25)]
    [InlineData(29.97, true, 29, LtcFrameRate.Fps29_97Df)]
    public void The_rate_comes_from_the_frame_numbers_and_the_measured_length(double fps, bool dropFrame, int maxFrame, LtcFrameRate expected) =>
        Assert.Equal(expected, LtcAnalysis.MatchRate(fps, dropFrame, maxFrame).Rate);

    [Theory]
    [InlineData("00:00:05:23", "00:00:05:24", false, 23, 1, true)]
    [InlineData("00:00:05:23", "00:00:06:00", false, 23, 1, true)]
    [InlineData("00:00:59:29", "00:01:00:02", true, 29, 1, true)]
    [InlineData("00:00:59:29", "00:01:00:00", true, 29, 1, false)]
    [InlineData("00:00:00:00", "23:59:59:24", false, 24, -1, true)]
    [InlineData("01:00:00:00", "01:00:00:02", false, 10, 2, true)]
    [InlineData("01:00:00:00", "01:00:00:02", false, 10, 1, false)]
    public void Follows_knows_the_counting_of_every_rate(string previous, string next, bool dropFrame, int maxFrame, int step, bool follows)
    {
        static Timecode Parse(string text)
        {
            var parts = text.Split(':').Select(int.Parse).ToArray();
            return new Timecode(parts[0], parts[1], parts[2], parts[3]);
        }

        Assert.Equal(follows, LtcAnalysis.Follows(Parse(previous), Parse(next), dropFrame, maxFrame, step));
    }

    private static LtcReadFrame Frame(int h, int m, int s, int f, double start) =>
        new(new Timecode(h, m, s, f), 0, false, LtcDirection.Forward, start, start + 1920);

    [Fact]
    public void One_damaged_frame_in_the_middle_is_dropped_and_does_not_split_the_segment()
    {
        var analysis = new LtcAnalysis(Rate48);
        for (var i = 0; i < 20; i++)
        {
            // Frame 10 read with a wrong label (a damaged bit that still left a sync word)
            analysis.Add(i == 10 ? Frame(7, 33, 12, 3, i * 1920.0) : Frame(1, 0, 0, i, i * 1920.0));
        }

        var result = analysis.Finish(Rate48, 0.5);

        var segment = Assert.Single(result.Segments);
        Assert.Equal(new Timecode(1, 0, 0, 19), segment.Last);
        Assert.Equal(19, segment.Frames);
    }

    [Fact]
    public void A_real_jump_is_still_a_jump_after_the_held_frame()
    {
        var analysis = new LtcAnalysis(Rate48);
        for (var i = 0; i < 10; i++)
        {
            analysis.Add(Frame(1, 0, 0, i, i * 1920.0));
        }

        for (var i = 10; i < 20; i++)
        {
            analysis.Add(Frame(5, 0, 0, i - 10, i * 1920.0));
        }

        var result = analysis.Finish(Rate48, 0.5);

        Assert.Equal(2, result.Segments.Count);
        Assert.Equal(LtcSegmentEnd.Jump, result.Segments[0].End);
        Assert.Equal(new Timecode(5, 0, 0, 0), result.Segments[1].First);
        Assert.Equal(10, result.Segments[1].Frames);
    }

    [Fact]
    public void A_spike_in_the_signal_does_not_add_segments_or_move_the_start()
    {
        var signal = Encode(LtcFrameRate.Fps25, "01:00:00:00", "00:00:04:00");
        for (var i = 0; i < 3; i++)
        {
            // A click in the middle of frame 50
            signal[(50 * 1920) + 700 + i] = -signal[(50 * 1920) + 700 + i] * 3;
        }

        var result = Read(signal);

        var segment = Assert.Single(result.Segments);
        Assert.Equal(new Timecode(1, 0, 0, 0), result.Start!.Label);
        Assert.Equal(new Timecode(1, 0, 3, 24), segment.Last);
    }

    [Fact]
    public void After_long_silence_a_short_first_segment_still_counts_back_with_the_exact_rate()
    {
        var silence = (30 * Rate48) + 480;
        var result = Read(Join(Silence(silence), Encode(LtcFrameRate.Fps25, "10:00:00:00", "00:00:00:03"), Silence(Rate48),
            Encode(LtcFrameRate.Fps25, "11:00:00:00", "00:00:02:00")));

        // 30 s + 10 ms before 10:00:00:00: 751 frames back is 09:59:29:24, 30 ms into it
        Assert.Equal(new Timecode(9, 59, 29, 24), result.Start!.Label);
        Assert.InRange(result.Start.OffsetSamples, 1440 - 0.5, 1440 + 0.5);
    }

    [Fact]
    public void The_last_backward_frame_at_the_end_of_the_file_is_read()
    {
        // Reversed, the file ends with frame 02:00:00:00; whatever its bit 0, it is complete
        foreach (var start in new[] { "02:00:00:00", "02:00:00:01" })
        {
            var signal = Encode(LtcFrameRate.Fps25, start, "00:00:02:00");
            Array.Reverse(signal);

            var segment = Assert.Single(Read(signal).Segments);

            Assert.Equal(start == "02:00:00:00" ? new Timecode(2, 0, 0, 0) : new Timecode(2, 0, 0, 1), segment.Last);
        }
    }
}
