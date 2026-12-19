using SeekAndDecode.Core.Ltc;

namespace SeekAndDecode.Core.Tests.Ltc;

/// <summary>Texts of the timecode reader and the comparison with the declared timecode (spec/58 "Read tab", decisions M5d2-1, M5d2-2).</summary>
public class LtcReportTests
{
    private static readonly LtcRateInfo Rate25 = LtcRateInfo.Of(LtcFrameRate.Fps25);

    [Fact]
    public void The_start_shows_timecode_milliseconds_and_samples()
    {
        var start = new LtcStartOfFile(new Timecode(1, 0, 0, 0), Rate25, 595.2, 48000);

        Assert.Equal("01:00:00:00 +12.4 ms (595 samples at 48 kHz)", LtcReport.StartText(start));
        Assert.Equal("00:59:59;29 +0.0 ms (0 samples at 44.1 kHz)",
            LtcReport.StartText(new LtcStartOfFile(new Timecode(0, 59, 59, 29), LtcRateInfo.Of(LtcFrameRate.Fps29_97Df), 0, 44100)));
    }

    [Theory]
    [InlineData(0, "00:00.000")]
    [InlineData(48000 * 61.5, "01:01.500")]
    [InlineData(48000 * 3723.25, "1:02:03.250")]
    public void Positions_are_minutes_seconds_and_milliseconds(double sample, string expected) =>
        Assert.Equal(expected, LtcReport.Position(sample, 48000));

    [Fact]
    public void A_bext_reference_equal_to_the_start_differs_by_nothing()
    {
        var start = new LtcStartOfFile(new Timecode(1, 0, 0, 0), Rate25, 0, 48000);
        var declared = new LtcDeclaredTimecode("bext time reference", null, 3600L * 48000, 48000);

        Assert.Equal(0, declared.DifferenceFrames(start)!.Value, 6);
        Assert.Equal("01:00:00:00", declared.Display(Rate25));
    }

    [Fact]
    public void At_29_97_the_bext_reference_is_real_time()
    {
        var rate = LtcRateInfo.Of(LtcFrameRate.Fps29_97Ndf);
        var start = new LtcStartOfFile(new Timecode(1, 0, 0, 0), rate, 0, 48000);

        // The Generate tab writes SampleAt(frame): 01:00:00:00 at 29.97 NDF is 3603.6 s after midnight
        var declared = new LtcDeclaredTimecode("bext time reference", null, rate.SampleAt(rate.FrameNumber(1, 0, 0, 0), 48000), 48000);

        Assert.Equal(0, declared.DifferenceFrames(start)!.Value, 6);
    }

    [Fact]
    public void A_timecode_tag_two_frames_later_and_one_across_midnight()
    {
        var start = new LtcStartOfFile(new Timecode(1, 0, 0, 0), Rate25, 480, 48000);

        Assert.Equal(1.75, new LtcDeclaredTimecode("timecode tag", "01:00:00:02").DifferenceFrames(start)!.Value, 6);
        Assert.Equal("+2 frames (+70.0 ms)", LtcReport.DifferenceText(1.75, Rate25));
        Assert.Equal("-1 frame (-40.0 ms)", LtcReport.DifferenceText(-1, Rate25));
        Assert.Equal("-1 frame (-20.0 ms)", LtcReport.DifferenceText(-0.5, Rate25));
        Assert.Equal("0 frames (-8.0 ms)", LtcReport.DifferenceText(-0.2, Rate25));
        var midnight = new LtcStartOfFile(new Timecode(23, 59, 59, 24), Rate25, 0, 48000);
        Assert.Equal(1, new LtcDeclaredTimecode("timecode tag", "00:00:00:00").DifferenceFrames(midnight)!.Value, 6);
        Assert.Null(new LtcDeclaredTimecode("timecode tag", "garbage").DifferenceFrames(start));
    }

    [Fact]
    public void The_report_has_one_value_per_line_and_every_segment()
    {
        var segment = new LtcSegment(LtcDirection.Forward, 0, 48000 * 10, new Timecode(1, 0, 0, 0), new Timecode(1, 0, 9, 24), 250, false, 0x00000012,
            1920, Rate25, LtcSegmentEnd.EndOfFile);
        var result = new LtcReadResult(48000, 48000 * 10, [segment], 0, new LtcStartOfFile(new Timecode(1, 0, 0, 0), Rate25, 0, 48000), 0.5);

        var text = LtcReport.Text(@"D:\Show\take 1.wav", "#1  PCM 48 kHz mono", "Mono", result, new LtcDeclaredTimecode("bext time reference", null, 3600L * 48000, 48000));

        Assert.Contains("File: D:\\Show\\take 1.wav\r\n", text, StringComparison.Ordinal);
        Assert.Contains("Start of file: 01:00:00:00 +0.0 ms (0 samples at 48 kHz)\r\n", text, StringComparison.Ordinal);
        Assert.Contains("Frame rate: 25\r\n", text, StringComparison.Ordinal);
        Assert.Contains("User bits: 00000012\r\n", text, StringComparison.Ordinal);
        Assert.Contains("Level: -6.0 dBFS peak\r\n", text, StringComparison.Ordinal);
        Assert.Contains("Declared timecode: 01:00:00:00 (bext time reference), difference 0 frames (+0.0 ms)\r\n", text, StringComparison.Ordinal);
        Assert.Contains("  00:00.000 - 00:10.000  01:00:00:00 - 01:00:09:24  Forward  250 frames  25  End of file\r\n", text, StringComparison.Ordinal);
        Assert.Contains("LTC: none found", LtcReport.Text("x.wav", "#1", "Left", new LtcReadResult(48000, 0, [], 0, null, 0), null), StringComparison.Ordinal);
    }
}
