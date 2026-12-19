using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.Core.Tests.Conversion;

public class OutputSizeEstimateTests
{
    private static readonly MediaInfo Clip = new()
    {
        Kind = MediaKind.Video,
        Width = 1916,
        Height = 1076,
        FrameRate = 25,
        DurationSeconds = 10,
        DurationFrames = 250,
        HasAudio = true,
        SampleRate = 48_000,
        AudioChannels = 2,
    };

    private static ConversionJob Job(string function, MediaInfo info, ConversionOptions? options = null, int? track = null) =>
        new(new EquatableArray<ConversionSource>([new ConversionSource(@"C:\a.mov", info)]), function, options ?? new ConversionOptions(), new OutputRules(), @"C:\b.mov", track);

    [Fact]
    public void Hap_is_half_a_byte_per_pixel_hap_q_one_plus_pcm_audio()
    {
        var pcm = 10 * 48_000 * 2 * 4;

        Assert.Equal(1920L * 1080 * 250 / 2 + pcm, OutputSizeEstimate.Bytes(Job("hap", Clip)));
        Assert.Equal(1920L * 1080 * 250 + pcm, OutputSizeEstimate.Bytes(Job("hap_q", Clip)));
    }

    [Fact]
    public void ProRes_grows_with_the_profile()
    {
        var proxy = OutputSizeEstimate.Bytes(Job("prores", Clip, new ConversionOptions { ProResProfile = ProResProfile.Proxy }));
        var xq = OutputSizeEstimate.Bytes(Job("prores", Clip, new ConversionOptions { ProResProfile = ProResProfile.Xq }));

        Assert.True(proxy < xq);
        Assert.InRange(xq!.Value, 500_000_000 / 8 * 10 * 0.8, 500_000_000 / 8 * 10);
    }

    [Fact]
    public void Wav_counts_the_tracks_it_keeps()
    {
        var three = Clip with { OtherAudioTracks = new EquatableArray<string>(["b", "c"]) };
        var one = 10L * 48_000 * 2 * 4;

        Assert.Equal(one, OutputSizeEstimate.Bytes(Job("wav", three)));
        Assert.Equal(one * 3, OutputSizeEstimate.Bytes(Job("wav", three, new ConversionOptions { WavAudioTracks = WavAudioTracks.AllInOne })));
        Assert.Equal(one, OutputSizeEstimate.Bytes(Job("wav", three, new ConversionOptions { WavAudioTracks = WavAudioTracks.OnePerTrack }, track: 2)));
    }

    [Fact]
    public void Unknown_duration_cannot_be_estimated()
    {
        Assert.Null(OutputSizeEstimate.Bytes(Job("mp4", Clip with { DurationSeconds = null, DurationFrames = null })));
    }

    [Fact]
    public void A_still_video_uses_its_frame_count_and_has_no_audio()
    {
        var image = new MediaInfo { Kind = MediaKind.Image, Width = 96, Height = 96 };

        Assert.Equal(100L * 100 * 50, OutputSizeEstimate.Bytes(Job("hap_q", image, new ConversionOptions { ImageDurationSeconds = 2 })));
    }

    [Fact]
    public void The_check_keeps_a_reserve_and_says_how_much_is_missing()
    {
        Assert.Null(OutputSizeEstimate.CheckFreeSpace(1L << 30, (1L << 30) + OutputSizeEstimate.ReserveBytes, @"D:\out"));
        Assert.Null(OutputSizeEstimate.CheckFreeSpace(1, null, @"D:\out"));
        Assert.Equal(@"Not enough free space in D:\out: about 2.1 GB needed, 1.0 GB free.", OutputSizeEstimate.CheckFreeSpace(2L << 30, 1L << 30, @"D:\out"));
        Assert.Equal(@"Not enough free space in E:\: about 100 MB needed, 10 MB free.", OutputSizeEstimate.CheckFreeSpace(null, 10L << 20, @"E:\"));
    }
}
