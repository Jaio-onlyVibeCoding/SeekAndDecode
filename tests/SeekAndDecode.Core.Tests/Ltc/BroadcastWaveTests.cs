using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.Core.Tests.Ltc;

/// <summary>Broadcast WAV / RF64 layout, bext values and PCM of the Timecoder (spec/58).</summary>
public class BroadcastWaveTests
{
    private static readonly DateTime Created = new(2026, 12, 8, 14, 30, 5, DateTimeKind.Local);

    private static TimecodeJob Job(LtcFrameRate rate, string start, string duration, WaveFormat format) =>
        LtcSpans.Resolve(rate, start, LtcLengthMode.Duration, duration, null).Span is { } span
            ? new TimecodeJob(rate, span.StartFrame, span.FrameCount, format, -18, 0, @"C:\out\ltc.wav")
            : throw new InvalidOperationException();

    [Theory]
    [InlineData(LtcFrameRate.Fps25, "01:00:00:00", 48000, 172_800_000L)]
    [InlineData(LtcFrameRate.Fps29_97Df, "01:00:00;00", 48000, 172_799_827L)]
    [InlineData(LtcFrameRate.Fps29_97Ndf, "01:00:00:00", 48000, 172_972_800L)]
    [InlineData(LtcFrameRate.Fps23_976, "10:00:00:00", 44100, 1_589_187_600L)]
    [InlineData(LtcFrameRate.Fps30, "00:00:00:00", 96000, 0L)]
    public void Bext_time_reference_is_the_start_in_real_samples_since_midnight(LtcFrameRate rate, string start, int sampleRate, long samples)
    {
        var job = Job(rate, start, "00:00:01:00", new WaveFormat(sampleRate, 24, 1));
        var bext = job.Bext(Created);

        Assert.Equal(samples, bext.TimeReference);
        Assert.Equal($"LTC {LtcRateInfo.Of(rate).Label} {start}", bext.Description);
        Assert.Equal("Seek and Decode", bext.Originator);
    }

    [Fact]
    public void A_header_reads_back_with_its_format_and_bext()
    {
        var job = Job(LtcFrameRate.Fps29_97Df, "01:00:00;00", "00:00:00;10", new WaveFormat(48000, 16, 2));
        var layout = job.Layout();
        var file = new byte[layout.TotalBytes];
        layout.Header(job.Bext(Created)).CopyTo(file, 0);

        var read = BroadcastWaveReader.Read(file)!;

        Assert.False(read.IsRf64);
        Assert.Equal(new WaveFormat(48000, 16, 2), read.Format);
        Assert.Equal(job.SampleFrames, read.SampleFrames);
        Assert.Equal("LTC 29.97 DF 01:00:00;00", read.Description);
        Assert.Equal(172_799_827L, read.TimeReference);
        Assert.Equal("2026-12-0814:30:05", System.Text.Encoding.ASCII.GetString(file, 12 + 8 + 16 + 8 + 320, 18));
        Assert.Equal(654, layout.HeaderBytes);
    }

    [Fact]
    public void Above_the_threshold_the_file_is_rf64_with_64_bit_sizes()
    {
        var job = Job(LtcFrameRate.Fps25, "00:00:00:00", "00:00:01:00", new WaveFormat(48000, 24, 1));
        var plain = job.Layout();
        var big = job.Layout(rf64Above: 1000);

        Assert.False(plain.IsRf64);
        Assert.True(big.IsRf64);
        Assert.Equal(plain.TotalBytes + 36, big.TotalBytes);

        var header = big.Header(job.Bext(Created));
        Assert.Equal("RF64", System.Text.Encoding.ASCII.GetString(header, 0, 4));
        Assert.Equal(uint.MaxValue, BitConverter.ToUInt32(header, 4));
        Assert.Equal("ds64", System.Text.Encoding.ASCII.GetString(header, 12, 4));
        Assert.Equal(big.TotalBytes - 8, BitConverter.ToInt64(header, 20));
        Assert.Equal(big.DataBytes, BitConverter.ToInt64(header, 28));
        Assert.Equal(48000, BitConverter.ToInt64(header, 36));
        Assert.Equal(uint.MaxValue, BitConverter.ToUInt32(header, header.Length - 4));

        var file = new byte[big.TotalBytes];
        header.CopyTo(file, 0);
        Assert.Equal(48000, BroadcastWaveReader.Read(file)!.SampleFrames);
    }

    [Fact]
    public void Eight_hours_at_48_khz_24_bit_mono_still_fit_a_wav_and_nine_do_not()
    {
        var format = new WaveFormat(48000, 24, 1);
        Assert.False(Job(LtcFrameRate.Fps25, "00:00:00:00", "08:00:00:00", format).Layout().IsRf64);
        Assert.True(Job(LtcFrameRate.Fps25, "00:00:00:00", "09:00:00:00", format).Layout().IsRf64);
        Assert.True(Job(LtcFrameRate.Fps25, "00:00:00:00", "24:00:00:00", new WaveFormat(96000, 24, 2)).Layout().IsRf64);
    }

    [Fact]
    public void An_odd_data_size_gets_a_pad_byte()
    {
        var layout = BroadcastWaveLayout.For(new WaveFormat(48000, 24, 1), 3);

        Assert.Equal(9, layout.DataBytes);
        Assert.Equal(1, layout.PadBytes);
        Assert.Equal(654 + 9 + 1, layout.TotalBytes);
    }

    [Fact]
    public void Samples_become_little_endian_pcm_on_every_channel()
    {
        var bytes = new byte[12];
        var stereo16 = BroadcastWaveLayout.For(new WaveFormat(48000, 16, 2), 3);
        Assert.Equal(12, stereo16.WriteSamples([1.0, -1.0, 0.5], bytes));
        Assert.Equal([0xFF, 0x7F, 0xFF, 0x7F, 0x01, 0x80, 0x01, 0x80, 0x00, 0x40, 0x00, 0x40], bytes);

        var mono24 = BroadcastWaveLayout.For(new WaveFormat(48000, 24, 1), 3);
        Array.Clear(bytes);
        Assert.Equal(9, mono24.WriteSamples([1.0, -1.0, -2.0], bytes));
        Assert.Equal([0xFF, 0xFF, 0x7F, 0x01, 0x00, 0x80, 0x01, 0x00, 0x80], bytes.Take(9));
    }

    [Fact]
    public void The_job_says_its_kind_length_and_size()
    {
        var job = Job(LtcFrameRate.Fps29_97Ndf, "00:00:00:00", "00:01:00:00", new WaveFormat(48000, 24, 1));

        Assert.Equal(JobKind.Timecode, job.Kind);
        Assert.Empty(job.InputPaths);
        Assert.Equal(60.06, job.WorkSeconds!.Value, 9);
        Assert.Equal(2_882_880, job.SampleFrames);
        Assert.Equal(654 + (2_882_880L * 3), job.Layout().TotalBytes);
    }
}
