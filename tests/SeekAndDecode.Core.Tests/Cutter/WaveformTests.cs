using SeekAndDecode.Core.Cutter;

namespace SeekAndDecode.Core.Tests.Cutter;

public sealed class WaveformTests
{
    private static byte[] Samples(params short[] values) => [.. values.SelectMany(v => new[] { (byte)(v & 0xFF), (byte)((v >> 8) & 0xFF) })];

    [Fact]
    public void Every_column_keeps_its_loudest_sample()
    {
        // 1 s at 4 samples a second over 2 columns: two samples a column.
        var builder = new WaveformBuilder(1, columns: 2, sampleRate: 4);

        builder.Add(Samples(1000, -16384, 32767, -32768));

        Assert.Equal([0.5f, 1f], builder.Build().Peaks.Select(p => (float)Math.Round(p, 3)));
    }

    [Fact]
    public void A_sample_split_between_two_reads_is_joined()
    {
        var builder = new WaveformBuilder(1, columns: 1, sampleRate: 2);
        var bytes = Samples(100, -16384);

        builder.Add(bytes.AsSpan(0, 3));
        builder.Add(bytes.AsSpan(3));

        Assert.Equal(0.5f, builder.Build().Peaks[0]);
    }

    [Fact]
    public void A_stream_longer_than_said_stays_in_the_last_column_and_a_short_one_leaves_the_rest_flat()
    {
        var builder = new WaveformBuilder(1, columns: 4, sampleRate: 4);

        builder.Add(Samples(0, 0, 0, 0, 0, 0, 16384));
        Assert.Equal([0, 0, 0, 0.5f], builder.Build().Peaks);

        var shortStream = new WaveformBuilder(1, columns: 4, sampleRate: 4);
        shortStream.Add(Samples(16384));
        Assert.Equal([0.5f, 0, 0, 0], shortStream.Build().Peaks);
    }

    [Fact]
    public void The_command_reads_the_chosen_track_as_low_rate_mono()
    {
        var args = WaveformCommand.Arguments(@"C:\in\a.mov", 1);

        Assert.Equal(["-map", "0:a:1", "-vn", "-ac", "1", "-ar", "8000", "-f", "s16le", "-c:a", "pcm_s16le", "pipe:1"], args.SkipWhile(a => a != "-map"));
        Assert.Contains(@"file:C:\in\a.mov", args);
    }

    [Fact]
    public void A_longer_file_gets_more_columns_up_to_a_limit()
    {
        Assert.Equal(WaveformCommand.Columns, WaveformCommand.ColumnsFor(5));
        Assert.Equal(360_000, WaveformCommand.ColumnsFor(3600));
        Assert.Equal(WaveformCommand.MaxColumns, WaveformCommand.ColumnsFor(36_000));
        Assert.Equal(WaveformCommand.Columns, WaveformCommand.ColumnsFor(double.NaN));
    }
}
