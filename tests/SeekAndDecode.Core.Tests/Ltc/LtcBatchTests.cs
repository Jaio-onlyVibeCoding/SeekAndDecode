using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Ltc;

/// <summary>Timecoder batches: starts, offsets, overlap warning, names (decision M5d-7).</summary>
public class LtcBatchTests
{
    private static LtcSpan First(LtcFrameRate rate, string start, string duration) =>
        LtcSpans.Resolve(rate, start, LtcLengthMode.Duration, duration, null).Span!;

    [Fact]
    public void Ten_files_of_ten_minutes_every_hour_from_one_o_clock()
    {
        var pal = LtcRateInfo.Of(LtcFrameRate.Fps25);
        var batch = LtcBatch.Plan(First(LtcFrameRate.Fps25, "1000000", "00:10:00:00"), 10, "01:00:00:00");

        Assert.True(batch.IsValid);
        Assert.Null(batch.Warning);
        Assert.Equal(Enumerable.Range(1, 10).Select(h => $"{h:00}:00:00:00"), batch.Spans!.Select(s => s.Start.Format(pal)));
        Assert.All(batch.Spans!, s => Assert.Equal(15_000, s.FrameCount));
        Assert.Equal("10:09:59:24", batch.Spans![^1].End.Format(pal));
        Assert.Equal("LTC_25fps_02-00-00-00_10m00s.wav", LtcBatch.Names(batch.Spans!, null, edited: false)[1]);
    }

    [Fact]
    public void Starts_past_midnight_wrap_and_a_short_offset_warns()
    {
        var df = LtcRateInfo.Of(LtcFrameRate.Fps29_97Df);
        var batch = LtcBatch.Plan(First(LtcFrameRate.Fps29_97Df, "23:00:00;00", "01:00:00;00"), 3, "00:30:00;00");

        Assert.Equal(["23:00:00;00", "23:30:00;00", "00:00:00;00"], batch.Spans!.Select(s => s.Start.Format(df)));
        Assert.Equal("The offset is shorter than the length: the files overlap", batch.Warning);
    }

    [Theory]
    [InlineData(0, "01:00:00:00", "From 1 to 100 files", null)]
    [InlineData(101, "01:00:00:00", "From 1 to 100 files", null)]
    [InlineData(2, "00:00:00:00", null, "At least 1 frame (00:00:00:01)")]
    [InlineData(2, "xx", null, "Write a timecode as hh:mm:ss:ff")]
    public void Wrong_counts_and_offsets_are_refused(int count, string offset, string? countError, string? offsetError)
    {
        var batch = LtcBatch.Plan(First(LtcFrameRate.Fps25, "0", "1000"), count, offset);

        Assert.False(batch.IsValid);
        Assert.Equal(countError, batch.CountError);
        Assert.Equal(offsetError, batch.OffsetError);
    }

    [Fact]
    public void One_file_ignores_the_offset()
    {
        var first = First(LtcFrameRate.Fps25, "0", "1000");

        Assert.Equal([first], LtcBatch.Plan(first, 1, "garbage").Spans!);
    }

    [Fact]
    public void A_name_edited_by_hand_gets_a_number_for_each_file()
    {
        var first = First(LtcFrameRate.Fps25, "0", "1000");

        Assert.Equal(["show_01.wav", "show_02.wav", "show_03.wav"], LtcBatch.Names(LtcBatch.Plan(first, 3, "1000000").Spans!, "show.wav", edited: true));
        Assert.Equal("show_100.wav", LtcBatch.Names(LtcBatch.Plan(first, 100, "100").Spans!, "show", edited: true)[^1]);
        Assert.Equal(["show.wav"], LtcBatch.Names([first], "show", edited: true));
    }

    [Fact]
    public void Batch_settings_are_kept_in_range()
    {
        var settings = new TimecoderSettings { BatchFiles = 500, BatchOffset = new string('9', 99) }.Normalized();

        Assert.Equal(100, settings.BatchFiles);
        Assert.Equal(32, settings.BatchOffset.Length);
        Assert.Equal(1, (new TimecoderSettings { BatchFiles = -3 }).Normalized().BatchFiles);
    }
}
