using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Media;

/// <summary>Fixtures are the real ffprobe JSON of the test assets (tests/make-probe-fixtures.ps1).</summary>
public class FfprobeParserTests
{
    private static MediaInfo Fixture(string name)
    {
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Media", "Fixtures", name + ".json"));
        var result = FfprobeParser.Parse(json);
        Assert.Null(result.Error);
        return result.Info!;
    }

    private static string Text(MediaInfo info, MediaField field) => MediaValues.Read(info, field).Text;

    [Theory]
    [InlineData("h264_aac.mp4", MediaKind.Video, "H.264", "AAC", "160x90", "25", 8, false, false)]
    [InlineData("hevc_aac.mp4", MediaKind.Video, "HEVC", "AAC", "160x90", "25", 8, false, false)]
    [InlineData("h264_no_audio.mp4", MediaKind.Video, "H.264", "", "160x90", "25", 8, false, false)]
    [InlineData("h264_10bit.mp4", MediaKind.Video, "H.264", "", "160x90", "25", 10, false, false)]
    [InlineData("h264_interlaced.mp4", MediaKind.Video, "H.264", "", "160x92", "25", 8, false, true)]
    [InlineData("h264_matroska.mkv", MediaKind.Video, "H.264", "", "160x90", "25", 8, false, false)]
    [InlineData("hap.mov", MediaKind.Video, "HAP", "", "160x92", "25", 8, false, false)]
    [InlineData("hap_alpha.mov", MediaKind.Video, "HAP Alpha", "", "160x92", "25", 8, true, false)]
    [InlineData("hap_q.mov", MediaKind.Video, "HAP Q", "", "160x92", "25", 8, false, false)]
    [InlineData("prores_422.mov", MediaKind.Video, "ProRes 422", "", "160x92", "25", 10, false, false)]
    [InlineData("prores_4444_alpha.mov", MediaKind.Video, "ProRes 4444", "", "160x92", "25", 12, true, false)]
    [InlineData("vp9.webm", MediaKind.Video, "VP9", "", "160x90", "25", 8, false, false)]
    [InlineData("notchLC-test.mov", MediaKind.Video, "NotchLC", "", "3584x2304", "25", 12, null, null)]
    [InlineData("truncated.mp4", MediaKind.Video, "H.264", "AAC", "160x90", "25", 8, false, false)]
    public void Reads_video_files(string fixture, MediaKind kind, string video, string audio, string resolution, string rate, int depth, bool? alpha, bool? interlaced)
    {
        // notchLC-test.mov: the real file reports no field order
        var info = Fixture(fixture);
        Assert.Equal(kind, info.Kind);
        Assert.Equal(video, Text(info, MediaField.VideoCodec));
        Assert.Equal(audio, Text(info, MediaField.AudioCodec));
        Assert.Equal(resolution, Text(info, MediaField.Resolution));
        Assert.Equal(rate, Text(info, MediaField.FrameRate));
        Assert.Equal(depth, info.BitDepth);
        Assert.Equal(alpha, info.HasAlpha);
        if (fixture != "notchLC-test.mov")
        {
            Assert.Equal(interlaced, info.IsInterlaced);
        }
    }

    [Fact]
    public void Dnxhr_shows_its_profile_and_an_unknown_field_order_is_left_empty()
    {
        var info = Fixture("dnxhr_hq.mov");
        Assert.Equal("DNxHR HQ", info.VideoCodec);
        Assert.Equal("256x120", Text(info, MediaField.Resolution));
        Assert.Null(info.IsInterlaced);
        Assert.Equal("", Text(info, MediaField.Interlaced));
    }

    [Fact]
    public void Notchlc_real_sample()
    {
        var info = Fixture("notchLC-test.mov");
        Assert.Equal("NotchLC", info.VideoCodec);
        Assert.Equal("8,257,536", Text(info, MediaField.TotalPixels));
        Assert.Equal("14:9", info.AspectRatio);
        Assert.Equal(2.0, info.DurationSeconds);
        Assert.Equal(50, info.DurationFrames);
        Assert.False(info.FramesEstimated);
        Assert.Equal("245.41 Mb/s", Text(info, MediaField.Bitrate));
    }

    [Fact]
    public void Variable_frame_rate_shows_the_average_and_flags_it_in_the_tooltip()
    {
        var info = Fixture("h264_vfr.mp4");
        Assert.True(info.IsVariableFrameRate);
        Assert.Equal(25, info.NominalFrameRate);
        var value = MediaValues.Read(info, MediaField.FrameRate);
        Assert.Equal("11.364", value.Text);
        Assert.Contains("Variable frame rate", value.Tip, StringComparison.Ordinal);
        Assert.Equal(10, info.DurationFrames);
    }

    [Fact]
    public void Constant_frame_rate_is_not_flagged()
    {
        var info = Fixture("h264_aac.mp4");
        Assert.False(info.IsVariableFrameRate);
        Assert.Equal("25/1", MediaValues.Read(info, MediaField.FrameRate).Tip);
    }

    [Fact]
    public void Rotated_video_shows_the_displayed_size_and_the_tooltip_the_stored_one()
    {
        var info = Fixture("h264_rotated90.mp4");
        Assert.Equal(90, info.Rotation);
        var value = MediaValues.Read(info, MediaField.Resolution);
        Assert.Equal("90x160", value.Text);
        Assert.Contains("160x90", value.Tip, StringComparison.Ordinal);
        Assert.Equal("90", Text(info, MediaField.Width));
        Assert.Equal("160", Text(info, MediaField.Height));
        Assert.Equal("9:16", info.AspectRatio);
    }

    [Fact]
    public void Audio_with_cover_art_is_audio_and_ignores_the_picture()
    {
        var info = Fixture("audio_cover_art.mp3");
        Assert.Equal(MediaKind.Audio, info.Kind);
        Assert.Null(info.VideoCodec);
        Assert.Null(info.Width);
        Assert.Null(info.FrameRate);
        Assert.Null(info.HasAlpha);
        Assert.Equal("MP3", info.AudioCodec);
        Assert.Equal("48 kHz", Text(info, MediaField.SampleRate));
    }

    [Theory]
    [InlineData("audio_only.wav", "PCM 16-bit", 16)]
    [InlineData("audio_only.mp3", "MP3", null)]
    public void Audio_files(string fixture, string codec, int? depth)
    {
        var info = Fixture(fixture);
        Assert.Equal(MediaKind.Audio, info.Kind);
        Assert.Equal(codec, info.AudioCodec);
        Assert.Equal(depth, info.BitDepth);
        Assert.Equal(1.0, info.DurationSeconds);
        Assert.Equal("", Text(info, MediaField.FrameRate));
        Assert.Equal("", Text(info, MediaField.Resolution));
    }

    [Theory]
    [InlineData("image.png", "PNG", false)]
    [InlineData("image_alpha.png", "PNG", true)]
    [InlineData("image.jpg", "JPEG", false)]
    [InlineData("image.tiff", "TIFF", false)]
    public void Images_have_no_timing_values(string fixture, string codec, bool alpha)
    {
        var info = Fixture(fixture);
        Assert.Equal(MediaKind.Image, info.Kind);
        Assert.Equal(codec, info.VideoCodec);
        Assert.Equal(alpha, info.HasAlpha);
        Assert.Equal("160x90", Text(info, MediaField.Resolution));
        Assert.Null(info.FrameRate);
        Assert.Null(info.DurationSeconds);
        Assert.Null(info.DurationFrames);
        Assert.Null(info.Bitrate);
        Assert.Equal(8, info.BitDepth);
    }

    [Fact]
    public void Several_audio_tracks_show_the_first_and_list_the_others_in_the_tooltip()
    {
        var info = Fixture("h264_two_audio.mp4");
        Assert.Equal("AAC", info.AudioCodec);
        Assert.Equal(48000, info.SampleRate);
        var track = Assert.Single(info.OtherAudioTracks);
        Assert.StartsWith("MP3, 44.1 kHz, 1 ch", track, StringComparison.Ordinal);
        Assert.Contains("MP3, 44.1 kHz", MediaValues.Read(info, MediaField.AudioCodec).Tip, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_frame_count_is_estimated_and_marked()
    {
        var info = Fixture("h264_matroska.mkv");
        Assert.True(info.FramesEstimated);
        var value = MediaValues.Read(info, MediaField.DurationFrames);
        Assert.Equal("~25", value.Text);
        Assert.Contains("Estimated", value.Tip, StringComparison.Ordinal);
        Assert.Equal(25, value.Number);
    }

    [Theory]
    [InlineData("zero_byte.mp4")]
    [InlineData("not_media.mp4")]
    public void Unreadable_files_give_a_reason_never_an_exception(string fixture)
    {
        // ffprobe prints an empty object for them (and exits non-zero)
        var json = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Media", "Fixtures", fixture + ".json"));
        var result = FfprobeParser.Parse(json);
        Assert.Null(result.Info);
        Assert.False(string.IsNullOrEmpty(result.Error));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("[1,2]")]
    [InlineData("{\"streams\":\"nope\"}")]
    [InlineData("{\"streams\":[1,null,{\"codec_type\":5}]}")]
    public void Bad_input_gives_a_reason(string? json)
    {
        var result = FfprobeParser.Parse(json);
        Assert.Null(result.Info);
        Assert.False(string.IsNullOrEmpty(result.Error));
    }

    private const string BareVideo = "{\"codec_type\":\"video\",\"codec_name\":\"h264\",\"width\":1920,\"height\":1080,\"pix_fmt\":\"yuv420p\",\"avg_frame_rate\":\"30000/1001\",\"r_frame_rate\":\"30000/1001\"}";

    [Fact]
    public void Missing_bitrate_is_derived_from_size_and_duration_and_marked()
    {
        var json = "{\"streams\":[" + BareVideo + "],\"format\":{\"format_name\":\"mov\",\"duration\":\"10.0\",\"size\":\"1000000\",\"bit_rate\":\"N/A\"}}";
        var info = FfprobeParser.Parse(json).Info!;
        Assert.Equal(800_000, info.Bitrate);
        Assert.True(info.BitrateEstimated);
        var value = MediaValues.Read(info, MediaField.Bitrate);
        Assert.Equal("~800 kb/s", value.Text);
        Assert.Contains("estimated", value.Tip, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_values_stay_empty_not_zero()
    {
        var json = "{\"streams\":[{\"codec_type\":\"video\",\"codec_name\":\"h264\",\"width\":0,\"height\":\"N/A\",\"avg_frame_rate\":\"0/0\",\"r_frame_rate\":\"0/0\",\"nb_frames\":\"N/A\",\"bit_rate\":\"N/A\"}],\"format\":{\"format_name\":\"mov\",\"duration\":\"N/A\",\"bit_rate\":\"0\"}}";
        var info = FfprobeParser.Parse(json).Info!;
        foreach (var field in Enum.GetValues<MediaField>().Where(f => f is not MediaField.VideoCodec and not MediaField.HasAudio and not MediaField.AlphaChannel and not MediaField.Type))
        {
            Assert.Equal("", Text(info, field));
        }
    }

    [Theory]
    [InlineData("30000/1001", "29.97")]
    [InlineData("24000/1001", "23.976")]
    [InlineData("60000/1001", "59.94")]
    [InlineData("25/1", "25")]
    public void Fractional_frame_rates(string fraction, string shown)
    {
        var json = "{\"streams\":[{\"codec_type\":\"video\",\"codec_name\":\"h264\",\"avg_frame_rate\":\"" + fraction + "\",\"r_frame_rate\":\"" + fraction + "\"}],\"format\":{\"format_name\":\"mov\"}}";
        var info = FfprobeParser.Parse(json).Info!;
        Assert.Equal(shown, Text(info, MediaField.FrameRate));
        Assert.False(info.IsVariableFrameRate);
    }

    [Fact]
    public void Field_rate_of_interlaced_video_is_not_variable_frame_rate()
    {
        var json = "{\"streams\":[{\"codec_type\":\"video\",\"codec_name\":\"h264\",\"field_order\":\"tt\",\"avg_frame_rate\":\"25/1\",\"r_frame_rate\":\"50/1\"}],\"format\":{\"format_name\":\"mov\"}}";
        var info = FfprobeParser.Parse(json).Info!;
        Assert.False(info.IsVariableFrameRate);
    }

    [Theory]
    [InlineData(-90, 270)]
    [InlineData(90, 90)]
    [InlineData(180, 180)]
    [InlineData(-180, 180)]
    [InlineData(270, 270)]
    [InlineData(0, 0)]
    public void Rotation_is_normalised(int raw, int expected)
    {
        var json = "{\"streams\":[{\"codec_type\":\"video\",\"codec_name\":\"h264\",\"width\":1920,\"height\":1080,\"side_data_list\":[{\"side_data_type\":\"Display Matrix\",\"rotation\":" + raw + "}]}],\"format\":{\"format_name\":\"mov\"}}";
        Assert.Equal(expected, FfprobeParser.Parse(json).Info!.Rotation);
    }

    [Theory]
    [InlineData("Proxy", "apco", "ProRes 422 Proxy")]
    [InlineData("LT", "apcs", "ProRes 422 LT")]
    [InlineData("Standard", "apcn", "ProRes 422")]
    [InlineData("HQ", "apch", "ProRes 422 HQ")]
    [InlineData("4444", "ap4h", "ProRes 4444")]
    [InlineData("XQ", "ap4x", "ProRes 4444 XQ")]
    [InlineData(null, "apch", "ProRes 422 HQ")]
    [InlineData(null, null, "ProRes")]
    public void Prores_profiles(string? profile, string? tag, string expected) =>
        Assert.Equal(expected, CodecNames.Video("prores", tag, profile));

    [Theory]
    [InlineData("pcm_s24le", "PCM 24-bit")]
    [InlineData("pcm_s16be", "PCM 16-bit")]
    [InlineData("pcm_f32le", "PCM 32-bit float")]
    [InlineData("flac", "FLAC")]
    [InlineData("eac3", "E-AC-3")]
    public void Audio_codec_names(string codec, string expected) => Assert.Equal(expected, CodecNames.Audio(codec));

    [Fact]
    public void A_ratio_with_large_terms_is_shown_as_a_decimal()
    {
        var json = "{\"streams\":[{\"codec_type\":\"video\",\"codec_name\":\"h264\",\"width\":1918,\"height\":1080}],\"format\":{\"format_name\":\"mov\"}}";
        Assert.Equal("1.78:1", FfprobeParser.Parse(json).Info!.AspectRatio);
    }
}
