using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.Core.Tests.Queue;

public class FfmpegProgressTests
{
    [Fact]
    public void A_block_gives_frame_time_and_speed()
    {
        var parser = new FfmpegProgressParser();
        string[] lines =
        [
            "frame=120", "fps=60.0", "stream_0_0_q=-0.0", "bitrate=N/A", "total_size=1048576",
            "out_time_us=4800000", "out_time_ms=4800000", "out_time=00:00:04.800000", "dup_frames=0", "drop_frames=0", "speed=2.4x", "progress=continue",
        ];

        var snapshots = lines.Select(parser.Feed).Where(s => s is not null).ToList();

        Assert.Equal([new ProgressSnapshot(120, 4.8, 2.4, false)], snapshots);
        Assert.Equal(0.48, snapshots[0]!.Value.Fraction(10, null)!.Value, 9);
    }

    [Fact]
    public void Not_available_values_keep_the_last_known_one()
    {
        var parser = new FfmpegProgressParser();
        parser.Feed("out_time_us=1000000");
        parser.Feed("out_time_us=N/A");
        parser.Feed("speed=N/A");
        parser.Feed("frame=x");

        Assert.Equal(new ProgressSnapshot(null, 1, null, false), parser.Feed("progress=continue"));
    }

    [Fact]
    public void Progress_end_is_complete()
    {
        var parser = new FfmpegProgressParser();

        var end = parser.Feed("progress=end")!.Value;

        Assert.True(end.IsEnd);
        Assert.Equal(1, end.Fraction(null, null));
    }

    [Fact]
    public void Fraction_uses_frames_when_the_duration_is_unknown_and_stays_in_0_to_1()
    {
        Assert.Equal(0.5, new ProgressSnapshot(30, null, null, false).Fraction(null, 60));
        Assert.Equal(1, new ProgressSnapshot(90, 20, null, false).Fraction(10, 60));
        Assert.Null(new ProgressSnapshot(null, null, null, false).Fraction(10, 60));
        Assert.Null(new ProgressSnapshot(5, 1, null, false).Fraction(null, null));
    }

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("garbage")]
    [InlineData("=5")]
    public void Other_lines_are_ignored(string? line)
    {
        Assert.Null(new FfmpegProgressParser().Feed(line));
    }
}
