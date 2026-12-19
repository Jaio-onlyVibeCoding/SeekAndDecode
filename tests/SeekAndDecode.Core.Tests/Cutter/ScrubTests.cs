using SeekAndDecode.Core.Cutter;

namespace SeekAndDecode.Core.Tests.Cutter;

public sealed class ScrubTests
{
    [Fact]
    public void Forward_decodes_stereo_pcm_from_the_cursor()
    {
        var args = ScrubCommand.Arguments(@"C:\in\song.wav", 1, 12.5);

        Assert.Equal(["-hide_banner", "-nostdin", "-v", "error", "-ss", "12.5"], args.Take(6));
        Assert.Contains(@"file:C:\in\song.wav", args);
        Assert.DoesNotContain("-t", args);
        Assert.Equal(["-map", "0:a:1", "-vn", "-ac", "2", "-ar", "48000", "-f", "s16le", "-c:a", "pcm_s16le", "pipe:1"], args.TakeLast(12));
    }

    [Fact]
    public void A_chunk_has_its_length_and_the_start_needs_no_seek()
    {
        var args = ScrubCommand.Arguments(@"C:\in\song.wav", 0, 0, 0.5);

        Assert.DoesNotContain("-ss", args);
        Assert.Equal("0.5", args[args.ToList().IndexOf("-t") + 1]);
    }

    [Fact]
    public void Chunks_before_the_cursor_stop_at_the_start_of_the_file()
    {
        Assert.Equal((2.5, 0.5), ScrubCommand.ChunkBefore(3));
        Assert.Equal((0, 0.2), ScrubCommand.ChunkBefore(0.2)!.Value);
        Assert.Null(ScrubCommand.ChunkBefore(0));
    }

    [Fact]
    public void Reverse_swaps_whole_frames_and_drops_a_torn_one()
    {
        byte[] pcm = [1, 2, 3, 4, 5, 6, 7, 8, 9, 10, 11, 12, 99];

        Assert.Equal(12, ScrubCommand.Reverse(pcm));
        Assert.Equal([9, 10, 11, 12, 5, 6, 7, 8, 1, 2, 3, 4, 99], pcm);
        Assert.Equal(1.0, ScrubCommand.SecondsOf(48_000 * 4));
    }
}
