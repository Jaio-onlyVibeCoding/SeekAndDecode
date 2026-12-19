using SeekAndDecode.Core.Frames;

namespace SeekAndDecode.Core.Tests.Frames;

public class FrameExportTests
{
    [Fact]
    public void Names_carry_the_1_based_frame_number_in_6_digits()
    {
        Assert.Equal("clip_f000150.png", FrameExport.SingleName(@"D:\Media\clip.mov", 150));
        Assert.Equal("a.b_f1234567.png", FrameExport.SingleName(@"D:\a.b.mp4", 1234567));
        Assert.Equal("A_vs_B_f000150-000152_sbs.png", FrameExport.CompositeName(@"x\A.mp4", @"y\B.mov", 150, 152, FrameExportKind.SideBySide));
        Assert.Equal("A_vs_B_f000001-000001_diff.png", FrameExport.CompositeName("A.mp4", "B.mov", 1, 1, FrameExportKind.Difference));
    }

    [Fact]
    public void A_name_in_use_gets_the_first_free_number()
    {
        var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "clip_f000001.png", "clip_f000001_2.png" };

        Assert.Equal("clip_f000001_3.png", FrameExport.FreeName("clip_f000001.png", taken.Contains));
        Assert.Equal("other.png", FrameExport.FreeName("other.png", taken.Contains));
        Assert.Equal("CLIP_F000001_3.png", FrameExport.FreeName("CLIP_F000001.png", taken.Contains));
    }

    [Theory]
    [InlineData(8, false, PngPixelFormat.Rgb24)]
    [InlineData(8, true, PngPixelFormat.Rgba)]
    [InlineData(10, false, PngPixelFormat.Rgb48)]
    [InlineData(12, true, PngPixelFormat.Rgba64)]
    [InlineData(12, null, PngPixelFormat.Rgba64)]
    public void Bit_depth_and_alpha_follow_the_source(int depth, bool? alpha, PngPixelFormat expected)
    {
        Assert.Equal(expected, FrameExport.PixelFormatFor(depth, alpha));
    }

    [Fact]
    public void Composites_are_8_bit_with_alpha_if_either_side_has_it()
    {
        Assert.Equal(PngPixelFormat.Rgb24, FrameExport.CompositePixelFormat(false, false));
        Assert.Equal(PngPixelFormat.Rgba, FrameExport.CompositePixelFormat(false, true));
        Assert.Equal("rgba64be", FrameExport.FfmpegName(PngPixelFormat.Rgba64));
    }

    [Fact]
    public void Side_by_side_scales_b_to_the_height_of_a()
    {
        Assert.Equal(new PixelSize(320, 90), FrameExport.SideBySideSize(new PixelSize(160, 90), new PixelSize(160, 90)));
        Assert.Equal(new PixelSize(1920 + 1920, 1080), FrameExport.SideBySideSize(new PixelSize(1920, 1080), new PixelSize(3840, 2160)));
        Assert.Equal(51, FrameExport.SideBySideWidthOfB(new PixelSize(160, 90), new PixelSize(90, 160)));
    }

    [Fact]
    public void The_aspect_lock_computes_the_other_side_rounded()
    {
        var source = new PixelSize(1920, 1080);

        Assert.Equal(new PixelSize(1280, 720), LockedAspect.FromWidth(source, 1280));
        Assert.Equal(new PixelSize(178, 100), LockedAspect.FromHeight(source, 100));
        Assert.Equal(new PixelSize(3840, 2160), LockedAspect.FromWidth(source, 3840));
    }

    [Fact]
    public void The_aspect_lock_keeps_both_sides_between_16_and_16384()
    {
        var source = new PixelSize(1920, 1080);

        Assert.Equal(new PixelSize(16, 16), LockedAspect.FromWidth(source, 1));
        Assert.Equal(new PixelSize(16384, 9216), LockedAspect.FromWidth(source, 50000));
        Assert.Equal(new PixelSize(16384, 5000), LockedAspect.FromHeight(new PixelSize(100, 10), 5000));
    }
}

public class FramePixelsTests
{
    private static byte[] Pixel(byte b, byte g, byte r, byte a) => [b, g, r, a];

    [Fact]
    public void Normal_is_the_colour_made_opaque()
    {
        var target = new byte[4];
        FramePixels.Render(Pixel(10, 20, 30, 0), target, 1, 1, FrameViewMode.Normal);

        Assert.Equal(Pixel(10, 20, 30, 255), target);
    }

    [Fact]
    public void Alpha_mask_shows_alpha_as_grey()
    {
        var target = new byte[4];
        FramePixels.Render(Pixel(10, 20, 30, 77), target, 1, 1, FrameViewMode.AlphaMask);

        Assert.Equal(Pixel(77, 77, 77, 255), target);
    }

    [Fact]
    public void Checkerboard_shows_through_transparent_pixels_only()
    {
        // 16x1: the first 8 pixels on a light square, the next 8 on a dark one.
        var source = new byte[16 * 4];
        for (var x = 0; x < 16; x++)
        {
            source[(x * 4) + 2] = 200;
            source[(x * 4) + 3] = (byte)(x == 0 ? 255 : 0);
        }

        var target = new byte[source.Length];
        FramePixels.Render(source, target, 16, 1, FrameViewMode.AlphaOverCheckerboard);

        Assert.Equal(Pixel(0, 0, 200, 255), target[..4]);
        Assert.Equal(Pixel(0x99, 0x99, 0x99, 255), target[4..8]);
        Assert.Equal(Pixel(0x66, 0x66, 0x66, 255), target[(8 * 4)..(9 * 4)]);
    }

    [Fact]
    public void The_difference_of_a_frame_with_itself_is_black()
    {
        var frame = new byte[] { 1, 2, 3, 4, 200, 100, 50, 255 };
        var target = new byte[frame.Length];

        FramePixels.Difference(frame, frame, target, 2, 1);

        Assert.True(FramePixels.IsBlack(target));
        Assert.Equal(255, target[3]);
    }

    [Fact]
    public void Differences_are_bright()
    {
        var target = new byte[4];
        FramePixels.Difference(Pixel(0, 250, 10, 255), Pixel(255, 0, 10, 0), target, 1, 1);

        Assert.Equal(Pixel(255, 250, 0, 255), target);
        Assert.False(FramePixels.IsBlack(target));
    }

    [Fact]
    public void Buffers_too_small_are_refused()
    {
        Assert.Throws<ArgumentException>(() => FramePixels.Render(new byte[4], new byte[8], 2, 1, FrameViewMode.Normal));
    }
}

public class FrameZoomTests
{
    private static readonly PixelSize Frame = new(1920, 1080);

    [Fact]
    public void Fit_centres_the_whole_frame()
    {
        var (x, y, width, height) = FrameZoom.Fit.Placement(Frame, 960, 1000);

        Assert.Equal((0, 230, 960, 540), (x, y, width, height));
        Assert.Equal("Fit", FrameZoom.Fit.Describe(Frame, 960, 1000));
    }

    [Fact]
    public void One_to_one_shows_one_screen_pixel_per_frame_pixel_around_the_centre()
    {
        var (x, y, width, height) = FrameZoom.OneToOne.Placement(Frame, 960, 540);

        Assert.Equal((-480, -270, 1920, 1080), (x, y, width, height));
        Assert.Equal("100%", FrameZoom.OneToOne.Describe(Frame, 960, 540));
    }

    [Fact]
    public void Wheel_zoom_keeps_the_point_under_the_pointer()
    {
        var before = FrameZoom.Fit.Placement(Frame, 960, 540);
        var zoom = FrameZoom.Fit.ZoomAt(2, 100, 50, Frame, 960, 540);
        var after = zoom.Placement(Frame, 960, 540);

        // The frame point under (100, 50) is the same before and after.
        var u = (100 - before.X) / before.Width;
        var v = (50 - before.Y) / before.Height;
        Assert.Equal(100, after.X + (u * after.Width), 6);
        Assert.Equal(50, after.Y + (v * after.Height), 6);
        Assert.False(zoom.IsFit);
        Assert.Equal(1, zoom.Scale, 9);
    }

    [Fact]
    public void Zoom_stays_between_its_limits()
    {
        Assert.Equal(FrameZoom.MaximumScale, FrameZoom.OneToOne.ZoomAt(1000, 0, 0, Frame, 960, 540).Scale);
        Assert.Equal(FrameZoom.MinimumScale, FrameZoom.OneToOne.ZoomAt(0.0001, 0, 0, Frame, 960, 540).Scale);
    }

    [Fact]
    public void Dragging_moves_the_frame_with_the_pointer_and_stops_at_its_edges()
    {
        var moved = FrameZoom.OneToOne.PanBy(192, 0, Frame, 960, 540);
        Assert.Equal(0.4, moved.CenterX, 9);

        var far = FrameZoom.OneToOne.PanBy(-100000, -100000, Frame, 960, 540);
        Assert.Equal((1d, 1d), (far.CenterX, far.CenterY));
    }
}

public class FrameCommandsTests
{
    [Fact]
    public void Seek_starts_just_before_the_frame_counting_from_the_start_time()
    {
        var seek = FrameSeek.To(2.0, 1.48);

        Assert.Equal(0.5198, seek.SeekSeconds!.Value, 9);
        Assert.Equal(2.0, seek.FileTime(0.0002), 9);
        Assert.Equal(0.0002, seek.OutputTime(2.0), 9);
    }

    [Fact]
    public void The_first_frame_needs_no_seek_and_going_earlier_stops_at_the_start()
    {
        Assert.Null(FrameSeek.To(1.48, 1.48).SeekSeconds);
        Assert.Null(FrameSeek.To(5, 0).EarlierBy(10).SeekSeconds);
        Assert.Equal(2, FrameSeek.To(5.0002, 0).EarlierBy(3).SeekSeconds);
    }

    [Fact]
    public void Showinfo_lines_give_the_time_base_and_each_frame()
    {
        Assert.True(ShowInfoLine.TryParseTimeBase("[Parsed_showinfo_1 @ 000001] config in time_base: 1/12800, frame_rate: 25/1", out var num, out var den));
        Assert.Equal((1, 12800), (num, den));
        Assert.False(ShowInfoLine.TryParseTimeBase("[Parsed_showinfo_1 @ 000001] config out time_base: 0/0, frame_rate: 0/0", out _, out _));

        Assert.True(ShowInfoLine.TryParseFrame("[Parsed_showinfo_1 @ 0000011de2da5d80] n:   2 pts:   1280 pts_time:0.1     duration:    512", out var pts));
        Assert.Equal(1280, pts);
        Assert.True(ShowInfoLine.TryParseFrame("[Parsed_showinfo_0 @ 01] n:   0 pts:   -512 pts_time:-0.04", out pts));
        Assert.Equal(-512, pts);
        Assert.True(ShowInfoLine.TryParseFrame("[Parsed_showinfo_0 @ 01] n:   3 pts: NOPTS pts_time:NOPTS", out pts));
        Assert.Null(pts);
        Assert.False(ShowInfoLine.TryParseFrame("[Parsed_showinfo_0 @ 01] color_range:unknown color_space:unknown", out _));
        Assert.False(ShowInfoLine.TryParseFrame("[h264 @ 01] n: 1 pts: 2", out _));
    }

    [Fact]
    public void Decoding_reads_the_literal_file_and_drops_frames_before_the_one_wanted()
    {
        var seek = FrameSeek.To(2.0, 0).EarlierBy(1);
        var arguments = FrameCommands.DecodeArguments(@"D:\a %d.png", seek, 2.0, new PixelSize(160, 90));

        var input = arguments.ToList().IndexOf("-i");
        Assert.Equal(["-f", "image2", "-pattern_type", "none", "-i", @"file:D:\a %d.png"], arguments.Skip(input - 4).Take(6));
        Assert.Equal("0.999800", arguments[arguments.ToList().IndexOf("-ss") + 1]);
        Assert.Contains(@"select=gte(t\,1.000000),showinfo=checksum=0,scale=160:90:flags=bicubic+accurate_rnd+full_chroma_int,setsar=1,format=bgra", arguments);
        Assert.Equal("pipe:1", arguments[^1]);
        Assert.DoesNotContain("-copyts", arguments);
    }

    [Fact]
    public void Decoding_from_the_start_has_no_seek_and_no_select()
    {
        var arguments = FrameCommands.DecodeArguments(@"D:\a.mp4", FrameSeek.To(0, 0), 0, new PixelSize(160, 90));

        Assert.DoesNotContain("-ss", arguments);
        Assert.DoesNotContain(arguments, a => a.Contains("select", StringComparison.Ordinal));
    }

    [Fact]
    public void Preview_seeks_to_a_keyframe_and_writes_one_small_frame()
    {
        var arguments = FrameCommands.PreviewArguments("a.mp4", FrameSeek.To(10, 0), new PixelSize(320, 180));

        Assert.Contains("-noaccurate_seek", arguments);
        Assert.Equal("1", arguments[arguments.ToList().IndexOf("-frames:v") + 1]);
    }

    [Fact]
    public void Export_never_overwrites_and_writes_the_pixel_format_of_the_source()
    {
        var arguments = FrameCommands.ExportArguments("a.mov", FrameSeek.To(1, 0), 1, new PixelSize(1280, 720), PngPixelFormat.Rgba64, @"D:\out.png");

        Assert.Contains("-n", arguments);
        Assert.Contains(arguments, a => a.EndsWith("scale=1280:720:flags=lanczos+accurate_rnd+full_chroma_int,setsar=1,format=rgba64be", StringComparison.Ordinal));
        Assert.Equal(["-c:v", "png", "-f", "image2", "-update", "1", @"D:\out.png"], arguments.TakeLast(7));
    }

    [Fact]
    public void Composite_side_by_side_scales_b_to_the_height_of_a()
    {
        var a = new FrameCommands.CompositeSide("a.mp4", FrameSeek.To(0, 0), 0, new PixelSize(160, 90));
        var b = new FrameCommands.CompositeSide("b.mp4", FrameSeek.To(0.5, 0), 0.5, new PixelSize(90, 160));
        var arguments = FrameCommands.CompositeArguments(a, b, FrameExportKind.SideBySide, new PixelSize(211, 90), PngPixelFormat.Rgb24, "o.png");
        var graph = arguments[arguments.ToList().IndexOf("-filter_complex") + 1];

        Assert.Contains("[1:v:0]trim=end_frame=1,setpts=0,scale=51:90", graph, StringComparison.Ordinal);
        Assert.Contains("hstack=inputs=2[c];[c]setsar=1,format=rgb24[o]", graph, StringComparison.Ordinal);
    }

    [Fact]
    public void Composite_difference_scales_b_to_a_and_keeps_the_larger_alpha()
    {
        var a = new FrameCommands.CompositeSide("a.mp4", FrameSeek.To(0, 0), 0, new PixelSize(160, 90));
        var b = new FrameCommands.CompositeSide("b.mp4", FrameSeek.To(0, 0), 0, new PixelSize(320, 180));
        var arguments = FrameCommands.CompositeArguments(a, b, FrameExportKind.Difference, new PixelSize(320, 180), PngPixelFormat.Rgba, "o.png");
        var graph = arguments[arguments.ToList().IndexOf("-filter_complex") + 1];

        Assert.Contains("[1:v:0]trim=end_frame=1,setpts=0,scale=160:90", graph, StringComparison.Ordinal);
        Assert.Contains("blend=all_mode=difference:c3_mode=lighten[c];[c]scale=320:180", graph, StringComparison.Ordinal);
    }

    [Fact]
    public void Alpha_mask_export_writes_the_alpha_as_grey_with_the_depth_of_the_source()
    {
        // Decision M4b-15: the Alpha mask view exports what it shows.
        var arguments = FrameCommands.ExportArguments("a.mov", FrameSeek.To(1, 0), 1, new PixelSize(160, 90), FrameExport.AlphaMaskFormat(10), "o.png", alphaMask: true);

        Assert.Contains(arguments, a => a.EndsWith("setsar=1,format=gbrap16le,alphaextract,format=gray16be", StringComparison.Ordinal));
        Assert.Equal(PngPixelFormat.Gray8, FrameExport.AlphaMaskFormat(8));
        Assert.Equal("clip_f000150_alpha.png", FrameExport.AlphaMaskName("clip_f000150.png"));
    }

    [Fact]
    public void Alpha_mask_composites_compare_and_place_the_masks()
    {
        var a = new FrameCommands.CompositeSide("a.mp4", FrameSeek.To(0, 0), 0, new PixelSize(160, 90));
        var b = new FrameCommands.CompositeSide("b.mp4", FrameSeek.To(0, 0), 0, new PixelSize(160, 90));
        var arguments = FrameCommands.CompositeArguments(a, b, FrameExportKind.Difference, new PixelSize(160, 90), PngPixelFormat.Gray8, "o.png", alphaMask: true);
        var graph = arguments[arguments.ToList().IndexOf("-filter_complex") + 1];

        Assert.Contains("format=gbrap,alphaextract[a]", graph, StringComparison.Ordinal);
        Assert.Contains("format=gbrap,alphaextract[b];[a][b]blend=all_mode=difference[c];[c]setsar=1,format=gray[o]", graph, StringComparison.Ordinal);
    }
}
