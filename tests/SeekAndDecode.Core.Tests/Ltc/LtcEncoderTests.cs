using SeekAndDecode.Core.Ltc;

namespace SeekAndDecode.Core.Tests.Ltc;

/// <summary>The LTC frame bits, the biphase-mark signal and the read back (spec/58, decisions M5d-1, M5d-4).</summary>
public class LtcEncoderTests
{
    private static readonly int[] UserGroupStarts = [4, 12, 20, 28, 36, 44, 52, 60];

    public static TheoryData<LtcFrameRate> AllRates() => [.. Enum.GetValues<LtcFrameRate>()];

    [Theory]
    [MemberData(nameof(AllRates))]
    public void Every_rate_reads_back_with_labels_user_bits_and_exact_frame_starts(LtcFrameRate frameRate)
    {
        var rate = LtcRateInfo.Of(frameRate);
        var start = rate.DropFrame ? "23:59:58;00" : "23:59:58:00";
        var span = LtcSpans.Resolve(frameRate, start, LtcLengthMode.Duration, "00:00:03:00", null).Span!;
        var encoder = new LtcEncoder(span, 48000, -18, 0x1234ABCD);

        var samples = RenderAll(encoder);
        var frames = LtcDecoder.Decode(samples, 48000, rate);

        Assert.Equal(span.FrameCount, frames.Count);
        for (var i = 0; i < frames.Count; i++)
        {
            Assert.Equal(span.LabelAt(i), frames[i].Label);
            Assert.Equal(0x1234ABCDu, frames[i].UserBits);
            Assert.Equal(rate.DropFrame, frames[i].DropFrame);
            Assert.InRange(frames[i].StartSample - encoder.FrameEdgeSample(i), -0.05, 0.05);
        }

        Assert.Contains(frames, f => f.Label == new Timecode(0, 0, 0, 0));
    }

    [Theory]
    [MemberData(nameof(AllRates))]
    public void Every_frame_has_an_even_number_of_zeros_and_the_flags_off(LtcFrameRate frameRate)
    {
        var rate = LtcRateInfo.Of(frameRate);
        var otherFlags = rate.FramesPerSecond == 25 ? new[] { 11, 27, 43, 58 } : [11, 43, 58, 59];
        for (long n = 0; n < rate.FramesPerDay; n += 997)
        {
            var bits = LtcFrameBits.Encode(rate.LabelOf(n), rate, (uint)(n * 2654435761));

            Assert.Equal(0, bits.Count(b => !b) % 2);
            Assert.Equal(rate.DropFrame, bits[10]);
            Assert.All(otherFlags, i => Assert.False(bits[i]));
        }
    }

    [Fact]
    public void Midnight_at_25_fps_has_only_the_sync_word_and_the_polarity_bit()
    {
        var pal = LtcRateInfo.Of(LtcFrameRate.Fps25);
        var bits = LtcFrameBits.Encode(Timecode.Zero, pal, 0);

        // Sync 0011111111111101 has 13 ones: bit 59 makes them 14.
        var ones = Enumerable.Range(0, 80).Where(i => bits[i]).ToArray();
        Assert.Equal([59, 66, 67, 68, 69, 70, 71, 72, 73, 74, 75, 76, 77, 79], ones);
        Assert.Equal(27, LtcFrameBits.PolarityBit(LtcRateInfo.Of(LtcFrameRate.Fps30)));
    }

    [Fact]
    public void Fields_sit_at_their_bits_and_user_bits_read_like_the_timecode()
    {
        var rate = LtcRateInfo.Of(LtcFrameRate.Fps30);
        var bits = LtcFrameBits.Encode(new Timecode(23, 59, 58, 29), rate, 0x12345678);

        Assert.Equal(9, Nibble(bits, 0));
        Assert.Equal(2, Nibble(bits, 8) & 3);
        Assert.Equal(8, Nibble(bits, 16));
        Assert.Equal(5, Nibble(bits, 24) & 7);
        Assert.Equal(9, Nibble(bits, 32));
        Assert.Equal(5, Nibble(bits, 40) & 7);
        Assert.Equal(3, Nibble(bits, 48));
        Assert.Equal(2, Nibble(bits, 56) & 3);

        // The last typed digit is group 1 (bits 4-7), the first is group 8 (bits 60-63).
        Assert.Equal([8, 7, 6, 5, 4, 3, 2, 1], UserGroupStarts.Select(i => Nibble(bits, i)));
    }

    [Fact]
    public void Ten_hours_in_the_frames_start_on_the_exact_sample()
    {
        var df = LtcRateInfo.Of(LtcFrameRate.Fps29_97Df);
        var span = LtcSpans.Resolve(LtcFrameRate.Fps29_97Df, "00:00:00;00", LtcLengthMode.Duration, "10:00:10;00", null).Span!;
        var encoder = new LtcEncoder(span, 44100, -18, 0);
        const long firstFrame = 1_078_920; // 10:00:00;00
        encoder.Seek(encoder.FrameStartSample(firstFrame));

        var samples = new double[(int)(encoder.FrameStartSample(firstFrame + 30) - encoder.Position)];
        encoder.Render(samples);
        var frames = LtcDecoder.Decode(samples, 44100, df);

        Assert.Equal(30, frames.Count);
        Assert.Equal(new Timecode(10, 0, 0, 0), frames[0].Label);
        for (var i = 0; i < frames.Count; i++)
        {
            Assert.Equal(df.LabelOf(firstFrame + i), frames[i].Label);
            var expected = encoder.FrameEdgeSample(firstFrame + i) - encoder.FrameStartSample(firstFrame);
            Assert.InRange(frames[i].StartSample - expected, -0.1, 0.1); // an edge spans under 2 samples at 44.1 kHz: the read back interpolates
        }
    }

    [Fact]
    public void The_peak_is_the_level_and_the_edges_rise_in_25_us()
    {
        var span = LtcSpans.Resolve(LtcFrameRate.Fps25, "01:00:00:00", LtcLengthMode.Duration, "00:00:00:10", null).Span!;
        var encoder = new LtcEncoder(span, 96000, -18, 0);
        var samples = RenderAll(encoder);

        var peak = Math.Pow(10, -18 / 20.0);
        Assert.Equal(peak, samples.Max(), 9);
        Assert.Equal(-peak, samples.Min(), 9);

        // Every rising edge: time from 10 % to 90 % of the swing (linear interpolation at 96 kHz, an edge spans 4 samples).
        var low = -peak + (0.2 * peak);
        var high = peak - (0.2 * peak);
        var rises = new List<double>();
        for (var i = 1; i < samples.Length; i++)
        {
            if (samples[i - 1] < low && samples[i] >= low)
            {
                var from = i - 1 + ((low - samples[i - 1]) / (samples[i] - samples[i - 1]));
                var j = i;
                while (j < samples.Length && samples[j] < high)
                {
                    j++;
                }

                if (j < samples.Length)
                {
                    var to = j - 1 + ((high - samples[j - 1]) / (samples[j] - samples[j - 1]));
                    rises.Add((to - from) / 96000 * 1e6);
                }
            }
        }

        Assert.True(rises.Count > 300, $"{rises.Count} rises, {rises.Min()} - {rises.Max()} us");
        Assert.True(rises.Max() < 30, $"{rises.Count} rises, {rises.Min()} - {rises.Max()} us");
        Assert.All(rises, r => Assert.InRange(r, 20, 30));
    }

    [Fact]
    public void Rendering_in_pieces_gives_the_same_samples_as_in_one_go()
    {
        var span = LtcSpans.Resolve(LtcFrameRate.Fps23_976, "00:00:00:00", LtcLengthMode.Duration, "00:00:02:00", null).Span!;
        var whole = RenderAll(new LtcEncoder(span, 44100, -12, 7));

        var pieces = new LtcEncoder(span, 44100, -12, 7);
        var joined = new List<double>();
        var buffer = new double[997];
        int count;
        while ((count = pieces.Render(buffer)) > 0)
        {
            joined.AddRange(buffer.AsSpan(0, count).ToArray());
        }

        Assert.Equal(whole, joined);
        Assert.Equal(span.Rate.SampleAt(span.FrameCount, 44100), pieces.TotalSamples);
        Assert.Equal(0, pieces.Render(buffer));
    }

    [Fact]
    public void The_file_starts_on_the_first_edge_from_low()
    {
        var span = LtcSpans.Resolve(LtcFrameRate.Fps25, "00:00:00:00", LtcLengthMode.Duration, "00:00:00:01", null).Span!;
        var samples = RenderAll(new LtcEncoder(span, 48000, -18, 0));

        Assert.Equal(0, samples[0], 12);
        Assert.True(samples[1] > 0);
    }

    private static double[] RenderAll(LtcEncoder encoder)
    {
        var samples = new double[encoder.TotalSamples];
        encoder.Render(samples);
        return samples;
    }

    private static int Nibble(bool[] bits, int start) =>
        Enumerable.Range(0, 4).Sum(i => bits[start + i] ? 1 << i : 0);
}
