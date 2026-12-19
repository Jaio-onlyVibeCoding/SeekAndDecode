using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Frames;

public class FrameIndexTests
{
    private static FrameIndex Build(bool complete, params string[] lines)
    {
        var builder = new FrameIndexBuilder();
        foreach (var line in lines)
        {
            builder.Add(line);
        }

        return builder.Snapshot(complete);
    }

    [Fact]
    public void Packets_out_of_order_are_sorted_by_presentation_time()
    {
        // As measured on h264_10bit.mp4: B-frames arrive after the frame they are shown before.
        var index = Build(true, "0.000000,-0.080000,K__", "0.160000,-0.040000,___", "0.080000,0.000000,___", "0.040000,0.040000,___", "0.120000,0.080000,___");

        Assert.Equal(5, index.Count);
        Assert.Equal([0, 0.04, 0.08, 0.12, 0.16], Enumerable.Range(0, 5).Select(index.TimeOf));
        Assert.True(index.IsComplete);
    }

    [Fact]
    public void Discarded_packets_are_not_frames()
    {
        var index = Build(true, "-0.040000,-0.080000,K_D", "0.000000,-0.040000,K__", "0.040000,0.000000,___");

        Assert.Equal(2, index.Count);
        Assert.Equal(0, index.TimeOf(0));
    }

    [Fact]
    public void A_packet_without_presentation_time_uses_its_decoding_time()
    {
        var index = Build(true, "N/A,0.000000,K__", "N/A,0.040000,___", "N/A,N/A,___", "garbage");

        Assert.Equal(2, index.Count);
    }

    [Fact]
    public void While_reading_only_frames_before_the_last_decoding_time_are_final()
    {
        var builder = new FrameIndexBuilder();
        builder.Add("0.000000,-0.080000,K__");
        builder.Add("0.160000,-0.040000,___");
        builder.Add("0.080000,0.000000,___");

        // Decoding time 0: a frame at 0.04 can still come, so only frame 0... nothing before 0 is final except exactly 0 is not yet past.
        var partial = builder.Snapshot(complete: false);
        Assert.False(partial.IsComplete);
        Assert.Equal(0, partial.Count);

        builder.Add("0.040000,0.040000,___");
        builder.Add("0.120000,0.080000,___");
        Assert.Equal(2, builder.Snapshot(complete: false).Count);
        Assert.Equal(5, builder.Snapshot(complete: true).Count);
    }

    [Fact]
    public void Without_decoding_times_the_last_64_frames_stay_open()
    {
        var builder = new FrameIndexBuilder();
        for (var i = 0; i < 100; i++)
        {
            builder.Add(FormattableString.Invariant($"{i * 0.04:0.000000},N/A,___"));
        }

        Assert.Equal(36, builder.Snapshot(complete: false).Count);
        Assert.Equal(100, builder.Snapshot(complete: true).Count);
    }

    [Fact]
    public void Find_matches_a_decoded_time_within_the_tolerance_only()
    {
        var index = new FrameIndex([0, 0.04, 0.2, 0.24], true);

        Assert.Equal(2, index.Find(0.2000015));
        Assert.Null(index.Find(0.1));
        Assert.Null(index.Find(-1));
    }

    [Fact]
    public void Frame_shown_at_a_time_follows_real_timestamps_with_variable_frame_rate()
    {
        // h264_vfr.mp4 keeps frames 0, 1, 5, 6, 10, 11 of a 25 fps source.
        var index = new FrameIndex([0, 0.04, 0.2, 0.24, 0.4, 0.44], true);

        Assert.Equal(0, index.FrameShownAt(-5));
        Assert.Equal(1, index.FrameShownAt(0.1));
        Assert.Equal(2, index.FrameShownAt(0.2));
        Assert.Equal(2, index.FrameShownAt(0.19995));
        Assert.Equal(5, index.FrameShownAt(100));
        Assert.Equal(0.2, index.TimecodeOf(2), 9);
    }

    [Fact]
    public void A_time_past_an_index_still_being_read_is_not_known()
    {
        var index = new FrameIndex([10, 10.04], false);

        Assert.Null(index.FrameShownAt(11));
        Assert.Equal(1, index.FrameShownAt(10.04));
        Assert.Null(FrameIndex.Empty.FrameShownAt(0));
    }
}

public class FrameSourceInfoTests
{
    [Fact]
    public void Display_size_applies_non_square_pixels_then_rotation()
    {
        Assert.Equal(new PixelSize(160, 90), FrameGeometry.DisplaySize(160, 90, 1, 1, 0));
        Assert.Equal(new PixelSize(768, 576), FrameGeometry.DisplaySize(720, 576, 16, 15, 0));
        Assert.Equal(new PixelSize(90, 160), FrameGeometry.DisplaySize(160, 90, 1, 1, 90));
        Assert.Equal(new PixelSize(576, 768), FrameGeometry.DisplaySize(720, 576, 16, 15, 270));
    }

    [Fact]
    public void Fit_inside_never_enlarges()
    {
        Assert.Equal(new PixelSize(480, 270), FrameGeometry.FitInside(new PixelSize(1920, 1080), 480, 480));
        Assert.Equal(new PixelSize(160, 90), FrameGeometry.FitInside(new PixelSize(160, 90), 480, 480));
    }

    [Fact]
    public void Ffprobe_json_gives_size_aspect_rotation_alpha_depth_and_start()
    {
        const string json = """
            {"streams":[{"codec_type":"video","codec_name":"prores","width":720,"height":576,"sample_aspect_ratio":"16:15","pix_fmt":"yuva444p10le",
              "avg_frame_rate":"25/1","side_data_list":[{"rotation":-90}]},{"codec_type":"audio"}],
             "format":{"format_name":"mov,mp4,m4a,3gp,3g2,mj2","start_time":"1.480000","duration":"2.000000"}}
            """;

        var info = FfprobeParser.ParseFrameSource(json)!;

        Assert.Equal(720, info.CodedWidth);
        Assert.Equal(16, info.SampleAspectNumerator);
        Assert.Equal(270, info.Rotation);
        Assert.True(info.HasAlpha);
        Assert.True(info.AlphaModesAvailable);
        Assert.Equal(10, info.BitDepth);
        Assert.Equal(1.48, info.StartTime);
        Assert.Equal(25, info.FrameRate);
        Assert.Equal(2, info.DurationSeconds);
        Assert.False(info.IsImage);
        Assert.Equal(new PixelSize(576, 768), info.DisplaySize);
    }

    [Fact]
    public void Missing_values_fall_back_to_square_pixels_8_bit_and_start_0()
    {
        const string json = """{"streams":[{"codec_type":"video","codec_name":"png","width":64,"height":32,"sample_aspect_ratio":"0:1"}],"format":{"format_name":"png_pipe"}}""";

        var info = FfprobeParser.ParseFrameSource(json)!;

        Assert.Equal(1, info.SampleAspectNumerator);
        Assert.Equal(8, info.BitDepth);
        Assert.Equal(0, info.StartTime);
        Assert.False(info.HasAlpha);
        Assert.False(info.AlphaModesAvailable);
        Assert.True(info.IsImage);
    }

    [Fact]
    public void NotchLC_alpha_is_not_known_and_the_alpha_modes_stay_available()
    {
        const string json = """{"streams":[{"codec_type":"video","codec_name":"notchlc","width":64,"height":32,"pix_fmt":"yuva444p12le"}],"format":{}}""";

        var info = FfprobeParser.ParseFrameSource(json)!;

        Assert.Null(info.HasAlpha);
        Assert.True(info.AlphaModesAvailable);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("{")]
    [InlineData("""{"streams":[{"codec_type":"audio"}]}""")]
    [InlineData("""{"streams":[{"codec_type":"video","disposition":{"attached_pic":1},"width":10,"height":10}]}""")]
    public void No_picture_gives_null(string? json)
    {
        Assert.Null(FfprobeParser.ParseFrameSource(json));
    }
}
