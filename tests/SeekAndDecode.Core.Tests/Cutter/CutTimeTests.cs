using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Tests.Cutter;

/// <summary>Typed times of the Cutter (decision M5f-11): hh:mm:ss:ff, or digits filled from the right.</summary>
public class CutTimeTests
{
    private static readonly CutSource Clip = new() { Path = @"C:\in\clip.mov", Kind = MediaKind.Video, DurationSeconds = 600, Rate = new FrameRate(25, 1) };

    private static readonly CutSource Song = new() { Path = @"C:\in\song.wav", Kind = MediaKind.Audio, DurationSeconds = 600 };

    [Theory]
    [InlineData("500", 5)]
    [InlineData("40600", 246)]
    [InlineData("12", 0.48)]
    [InlineData("1000000", 3600)]
    [InlineData("00:04:06:00", 246)]
    [InlineData("4:06:12", 246.48)]
    [InlineData("5:00", 5)]
    [InlineData(" 1;02.03:04 ", 3723.16)]
    [InlineData("0", 0)]
    public void Video_times_are_frames_at_its_rate(string text, double seconds)
    {
        var parsed = CutTime.Parse(text, Clip);

        Assert.True(parsed.IsValid, parsed.Error);
        Assert.Equal(seconds, parsed.Seconds, 9);
    }

    [Theory]
    [InlineData("500", 5)]
    [InlineData("40650", 246.5)]
    [InlineData("99", 0.99)]
    public void Sound_times_count_hundredths(string text, double seconds)
    {
        Assert.Equal(seconds, CutTime.Parse(text, Song).Seconds, 9);
    }

    [Theory]
    [InlineData("", "Type a time")]
    [InlineData("123456789", "At most 8 digits")]
    [InlineData("1:2:3:4:5", "Type a time")]
    [InlineData("1::2", "Type a time")]
    [InlineData("1:234", "Type a time")]
    [InlineData("-5", "Type a time")]
    [InlineData("6000", "Seconds go from 00 to 59")]
    [InlineData("1:60:00:00", "Minutes go from 00 to 59")]
    [InlineData("25", "Frames go from 00 to 24")]
    public void Wrong_times_say_why(string text, string error)
    {
        var parsed = CutTime.Parse(text, Clip);

        Assert.False(parsed.IsValid);
        Assert.StartsWith(error, parsed.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void A_time_reads_back_as_it_is_written()
    {
        var ntsc = Clip with { Rate = new FrameRate(30000, 1001) };
        foreach (var source in new[] { Clip, Song, ntsc })
        {
            foreach (var text in new[] { "00:00:00:00", "00:00:05:01", "00:04:06:29", "01:02:03:04" })
            {
                var parsed = CutTime.Parse(text, source);
                if (parsed.IsValid)
                {
                    Assert.Equal(text, CutTime.Format(parsed.Seconds, source));
                }
            }
        }

        Assert.Equal((30, 30000 / 1001.0), CutTime.Units(ntsc));
        Assert.Equal((100, 100.0), CutTime.Units(Song));
    }
}
