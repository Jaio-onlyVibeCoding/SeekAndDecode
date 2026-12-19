using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Conversion;

/// <summary>spec/65 rule 4: every command line compared with the expected arguments.</summary>
public class CommandBuilderTests
{
    private const string Out = @"D:\out\clip.mov.part";

    private static readonly string[] Start = ["-hide_banner", "-nostdin", "-n", "-loglevel", "info", "-nostats", "-progress", "pipe:1"];

    private static MediaInfo Video(int width = 1920, int height = 1080, bool audio = true, int otherTracks = 0, bool? alpha = false, string? audioCodec = "AAC") => new()
    {
        Kind = MediaKind.Video,
        Width = width,
        Height = height,
        HasAlpha = alpha,
        HasAudio = audio,
        AudioCodec = audio ? audioCodec : null,
        OtherAudioTracks = new EquatableArray<string>(Enumerable.Range(2, otherTracks).Select(i => $"track {i}")),
        DurationSeconds = 10,
        DurationFrames = 250,
    };

    private static MediaInfo Image(int width = 1000, int height = 500, bool? alpha = true) => new()
    {
        Kind = MediaKind.Image,
        Width = width,
        Height = height,
        HasAlpha = alpha,
    };

    private static FfmpegCommand Build(string id, MediaInfo info, ConversionOptions? options = null, string output = Out, string source = @"C:\in\clip.mxf", int? track = null) =>
        ConversionCatalog.Find(id)!.Build(new CommandRequest(new ConversionSource(source, info), options ?? new ConversionOptions(), output, track));

    private static string[] Args(params string[] rest) => [.. Start, .. rest];

    [Fact]
    public void Hap_with_chunks_off_asks_one_chunk_and_keeps_the_first_audio_track_as_pcm()
    {
        var command = Build("hap", Video());

        Assert.Equal(
            Args("-i", @"file:C:\in\clip.mxf", "-map", "0:V:0", "-c:v", "hap", "-format", "hap", "-compressor", "snappy", "-chunks", "1",
                "-map", "0:a:0?", "-c:a", "pcm_s24le", "-f", "mov", "file:" + Out),
            command.Arguments);
        Assert.Empty(command.Notes);
        Assert.Equal(10, command.DurationSeconds);
        Assert.Equal(250, command.FrameCount);
    }

    [Fact]
    public void Hap_q_with_chunks_on_says_how_many_are_used()
    {
        var command = Build("hap_q", Video(), new ConversionOptions { HapChunksEnabled = true, HapChunkCount = 4 });

        Assert.Contains("hap_q", command.Arguments);
        Assert.Equal("4", command.Arguments[command.Arguments.ToList().IndexOf("-chunks") + 1]);
        Assert.Equal(["Chunks: 4."], command.Notes);
    }

    [Theory]
    [InlineData(1920, 1080, 4, 4)]
    [InlineData(1920, 1080, 64, 64)]
    [InlineData(1924, 1084, 64, 37)]
    [InlineData(1924, 1084, 36, 13)]
    [InlineData(1280, 720, 7, 6)]
    [InlineData(4, 4, 8, 1)]
    [InlineData(12, 4, 2, 1)]
    [InlineData(16, 8, 7, 4)]
    public void Hap_chunks_are_the_largest_count_that_divides_the_blocks(int width, int height, int requested, int used)
    {
        Assert.Equal(used, HapChunks.Effective(requested, new PixelSize(width, height)));
    }

    [Fact]
    public void Hap_odd_size_is_padded_black_at_the_right_and_bottom_and_chunks_count_the_padded_size()
    {
        var command = Build("hap", Video(1922, 1081), new ConversionOptions { HapChunksEnabled = true, HapChunkCount = 64 });

        Assert.Equal("pad=1924:1084:0:0:color=black@0", Arg(command, "-vf"));
        Assert.Contains(command.Notes, n => n.Contains("1922x1081 to 1924x1084", StringComparison.Ordinal) && n.Contains("(black)", StringComparison.Ordinal));
        Assert.Contains(command.Notes, n => n.StartsWith("Chunks: 64 requested, ", StringComparison.Ordinal));
    }

    [Fact]
    public void Hap_alpha_pads_transparent_and_keeps_alpha()
    {
        var command = Build("hap_alpha", Video(1922, 1080, alpha: true));

        Assert.Equal("format=rgba,pad=1924:1080:0:0:color=black@0", Arg(command, "-vf"));
        Assert.Contains(command.Notes, n => n.Contains("(transparent)", StringComparison.Ordinal));
    }

    [Fact]
    public void Hap_without_alpha_composites_an_alpha_source_on_black()
    {
        var command = Build("hap", Video(alpha: true));

        Assert.Equal("premultiply=inplace=1", Arg(command, "-vf"));
        Assert.Contains(command.Notes, n => n.Contains("alpha channel is dropped", StringComparison.Ordinal));
    }

    [Fact]
    public void Unknown_size_gets_the_padding_as_an_expression()
    {
        var info = Video() with { Width = null, Height = null };

        Assert.Equal("pad=ceil(iw/4)*4:ceil(ih/4)*4:0:0:color=black@0", Arg(Build("hap", info), "-vf"));
        Assert.Equal("pad=ceil(iw/2)*2:ceil(ih/2)*2:0:0:color=black@0", Arg(Build("mp4", info), "-vf"));
    }

    [Theory]
    [InlineData(ProResProfile.Proxy, "0", "yuv422p10le")]
    [InlineData(ProResProfile.Lt, "1", "yuv422p10le")]
    [InlineData(ProResProfile.Standard, "2", "yuv422p10le")]
    [InlineData(ProResProfile.Hq, "3", "yuv422p10le")]
    [InlineData(ProResProfile.P4444, "4", "yuva444p10le")]
    [InlineData(ProResProfile.Xq, "5", "yuva444p10le")]
    public void ProRes_profiles_and_pixel_formats(ProResProfile profile, string number, string pixelFormat)
    {
        var command = Build("prores", Video(), new ConversionOptions { ProResProfile = profile });

        Assert.Equal(
            Args("-i", @"file:C:\in\clip.mxf", "-map", "0:V:0", "-c:v", "prores_ks", "-profile:v", number, "-vendor", "apl0", "-pix_fmt", pixelFormat,
                "-map", "0:a:0?", "-c:a", "pcm_s24le", "-f", "mov", "file:" + Out),
            command.Arguments);
    }

    [Fact]
    public void ProRes_422_pads_an_odd_width_4444_does_not()
    {
        Assert.Equal("pad=1922:1081:0:0:color=black@0", Arg(Build("prores", Video(1921, 1081)), "-vf"));
        Assert.Null(Arg(Build("prores", Video(1921, 1081), new ConversionOptions { ProResProfile = ProResProfile.P4444 }), "-vf"));
    }

    [Theory]
    [InlineData(Mp4Quality.Standard, "23", "192k")]
    [InlineData(Mp4Quality.Low, "28", "128k")]
    public void Mp4_quality_levels(Mp4Quality quality, string crf, string audio)
    {
        var command = Build("mp4", Video(), new ConversionOptions { Mp4Quality = quality }, @"D:\out\clip.mp4.part");

        Assert.Equal(
            Args("-i", @"file:C:\in\clip.mxf", "-map", "0:V:0", "-c:v", "libx264", "-preset", "medium", "-crf", crf, "-pix_fmt", "yuv420p",
                "-map", "0:a:0?", "-c:a", "aac", "-b:a", audio, "-movflags", "+faststart", "-f", "mp4", @"file:D:\out\clip.mp4.part"),
            command.Arguments);
    }

    [Theory]
    [InlineData(Mp4Quality.Standard, "28", "192k")]
    [InlineData(Mp4Quality.Low, "32", "128k")]
    public void Mp4_h265_quality_levels_and_the_hvc1_tag(Mp4Quality quality, string crf, string audio)
    {
        var command = Build("mp4_h265", Video(), new ConversionOptions { Mp4Quality = quality }, @"D:\out\clip.mp4.part");

        Assert.Equal(
            Args("-i", @"file:C:\in\clip.mxf", "-map", "0:V:0", "-c:v", "libx265", "-preset", "medium", "-crf", crf, "-pix_fmt", "yuv420p", "-tag:v", "hvc1",
                "-map", "0:a:0?", "-c:a", "aac", "-b:a", audio, "-movflags", "+faststart", "-f", "mp4", @"file:D:\out\clip.mp4.part"),
            command.Arguments);
    }

    [Theory]
    [InlineData("mp4")]
    [InlineData("mp4_h265")]
    public void Mp4_pads_odd_sizes_to_even_and_drops_alpha_on_black(string id)
    {
        Assert.Equal("premultiply=inplace=1,pad=1280:720:0:0:color=black@0", Arg(Build(id, Video(1279, 719, alpha: true)), "-vf"));
    }

    [Fact]
    public void A_video_without_audio_gets_no_audio_map()
    {
        var command = Build("mp4", Video(audio: false));

        Assert.DoesNotContain("-c:a", command.Arguments);
        Assert.Contains("-an", command.Arguments);
    }

    [Fact]
    public void All_audio_tracks_in_a_video_output()
    {
        var command = Build("prores", Video(otherTracks: 3), new ConversionOptions { VideoAudioTracks = VideoAudioTracks.All });

        Assert.Equal("0:a?", command.Arguments[command.Arguments.ToList().LastIndexOf("-map") + 1]);
    }

    [Theory]
    [InlineData("PCM 16-bit", "pcm_s16le")]
    [InlineData("PCM 8-bit", "pcm_s16le")]
    [InlineData("PCM 24-bit", "pcm_s24le")]
    [InlineData("PCM 32-bit", "pcm_s32le")]
    [InlineData("PCM 32-bit float", "pcm_f32le")]
    [InlineData("AAC", "pcm_s24le")]
    public void Pcm_keeps_the_source_depth_when_known(string codec, string expected)
    {
        Assert.Equal(expected, Arg(Build("wav", Video(audioCodec: codec), output: @"D:\out\clip.wav.part"), "-c:a"));
    }

    [Fact]
    public void Wav_of_an_audio_file_uses_its_bit_depth()
    {
        var flac = new MediaInfo { Kind = MediaKind.Audio, HasAudio = true, AudioCodec = "FLAC", BitDepth = 16, DurationSeconds = 3 };

        Assert.Equal(
            Args("-i", @"file:C:\in\a.flac", "-map", "0:a:0", "-vn", "-c:a", "pcm_s16le", "-rf64", "auto", "-f", "wav", @"file:D:\out\a.wav.part"),
            Build("wav", flac, output: @"D:\out\a.wav.part", source: @"C:\in\a.flac").Arguments);
    }

    [Fact]
    public void Wav_first_track_of_several_says_so()
    {
        var command = Build("wav", Video(otherTracks: 2), output: @"D:\out\clip.wav.part");

        Assert.Equal("0:a:0", Arg(command, "-map"));
        Assert.Equal(["Only the first of 3 audio tracks."], command.Notes);
    }

    [Fact]
    public void Wav_all_tracks_in_one_merges_them_in_track_order()
    {
        var command = Build("wav", Video(otherTracks: 2), new ConversionOptions { WavAudioTracks = WavAudioTracks.AllInOne }, @"D:\out\clip.wav.part");

        Assert.Equal("[0:a:0][0:a:1][0:a:2]amerge=inputs=3[a]", Arg(command, "-filter_complex"));
        Assert.Equal("[a]", Arg(command, "-map"));
    }

    [Fact]
    public void Wav_one_per_track_has_one_output_per_track_named_a1_a2()
    {
        var wav = ConversionCatalog.Find("wav")!;
        var source = new ConversionSource(@"C:\in\clip.mxf", Video(otherTracks: 1));
        var options = new ConversionOptions { WavAudioTracks = WavAudioTracks.OnePerTrack };

        var parts = wav.Outputs(source, options);

        Assert.Equal([new OutputPart("_a1", 0), new OutputPart("_a2", 1)], parts);
        Assert.Equal("0:a:1", Arg(wav.Build(new CommandRequest(source, options, @"D:\out\clip_a2.wav.part", 1)), "-map"));
        Assert.Equal([OutputPart.Whole], wav.Outputs(new ConversionSource(@"C:\in\one.mxf", Video()), options));
    }

    [Fact]
    public void Image_to_hap_loops_the_image_for_an_exact_frame_count_without_audio()
    {
        var options = new ConversionOptions { ImageDurationSeconds = 2, ImageFrameRate = "29.97" };

        var command = Build("hap_alpha", Image(), options, source: @"C:\in\logo.png");

        Assert.Equal(
            Args("-loop", "1", "-framerate", "30000/1001", "-i", @"file:C:\in\logo.png", "-map", "0:v:0", "-c:v", "hap", "-format", "hap_alpha",
                "-compressor", "snappy", "-chunks", "1", "-frames:v", "60", "-an", "-f", "mov", "file:" + Out),
            command.Arguments);
        Assert.Equal(60, command.FrameCount);
        Assert.Equal(60 / (30000.0 / 1001), command.DurationSeconds!.Value, 9);
    }

    [Fact]
    public void An_image_with_percent_in_its_path_is_read_literally()
    {
        var command = Build("mp4", Image(100, 100, alpha: false), source: @"C:\in\50%.png");

        Assert.Equal(Args("-loop", "1", "-framerate", "25", "-f", "image2", "-pattern_type", "none", "-i", @"file:C:\in\50%.png"), command.Arguments.Take(Start.Length + 10));
    }

    [Fact]
    public void Png_and_tiff_write_one_picture_to_the_exact_name()
    {
        Assert.Equal(
            Args("-i", @"file:C:\in\a.tif", "-map", "0:v:0", "-frames:v", "1", "-c:v", "png", "-update", "1", "-f", "image2", @"file:D:\out\a.png.part"),
            Build("png", Image(), output: @"D:\out\a.png.part", source: @"C:\in\a.tif").Arguments);
        Assert.Equal(
            Args("-i", @"file:C:\in\a.png", "-map", "0:v:0", "-frames:v", "1", "-c:v", "tiff", "-compression_algo", "lzw", "-update", "1", "-f", "image2", @"file:D:\out\a.tif.part"),
            Build("tiff", Image(), output: @"D:\out\a.tif.part", source: @"C:\in\a.png").Arguments);
    }

    [Fact]
    public void The_preview_quotes_arguments_with_spaces()
    {
        var command = Build("wav", Video(), output: @"D:\my out\c.wav.part");

        Assert.EndsWith(@"-f wav ""file:D:\my out\c.wav.part""", command.Preview, StringComparison.Ordinal);
    }

    private static string? Arg(FfmpegCommand command, string name)
    {
        var list = command.Arguments.ToList();
        var index = list.IndexOf(name);
        return index < 0 ? null : list[index + 1];
    }
}
