using System.Globalization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Slideshow;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Tests.Slideshow;

public sealed class SlideshowCommandTests
{
    private const string Out = @"D:\out\show.mov.part";

    private static readonly GraphCanvas Canvas = new(1920, 1080, new FrameRate(25, 1), new Rgb(0, 0, 0), "rgba");

    private static SlideshowItem Clip(string path = @"C:\in\clip.mov", double seconds = 4, bool audio = true) =>
        new(path, MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Video, Width = 1280, Height = 720, DurationSeconds = seconds, HasAudio = audio });

    private static SlideshowItem Picture(string path = @"C:\in\a.png", bool alpha = false) =>
        new(path, MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image, Width = 800, Height = 600, HasAlpha = alpha });

    private static SlideshowItem Sound(double seconds = 2) =>
        new(@"C:\in\a.wav", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Audio, DurationSeconds = seconds, HasAudio = true });

    private static SlideshowCommand Command(SlideshowOutput output, SlideshowDefaults defaults, params SlideshowItem[] items) =>
        SlideshowCommandBuilder.Build(items, SlideshowTimelineBuilder.Build(items, defaults, output), output, Out);

    private static string? After(IReadOnlyList<string> args, string name)
    {
        var list = args.ToList();
        var at = list.IndexOf(name);
        return at < 0 ? null : list[at + 1];
    }

    [Fact]
    public void One_clip_gives_the_whole_graph_exactly()
    {
        var graph = SegmentGraph.Build([new GraphSegment(@"C:\in\clip.mov", MediaKind.Video, true, 4)], [], Canvas, 48_000);

        Assert.Equal(["-t", "4", "-i", @"file:C:\in\clip.mov"], graph.InputArguments);
        Assert.Equal(
            "[0:V:0]scale=1920:1080:force_original_aspect_ratio=decrease,format=rgba,pad=1920:1080:(ow-iw)/2:(oh-ih)/2:color=0x000000,"
            + "fps=25,tpad=stop_mode=clone:stop_duration=4,trim=end_frame=100,setpts=PTS-STARTPTS,setsar=1[v0];\n"
            + "[0:a:0]aresample=48000,aformat=sample_fmts=fltp:channel_layouts=stereo,apad=whole_len=192000,atrim=end_sample=192000,asetpts=PTS-STARTPTS[a0];\n"
            + "[v0]null[vout];\n[a0]anull[aout]",
            graph.Graph);
        Assert.Equal(("[vout]", "[aout]"), (graph.VideoLabel, graph.AudioLabel));
    }

    [Theory]
    [InlineData(CanvasFill.Stretch, "scale=1920:1080,format=rgba,fps")]
    [InlineData(CanvasFill.Fit, "scale=1920:1080:force_original_aspect_ratio=decrease,format=rgba,pad=1920:1080:(ow-iw)/2:(oh-ih)/2:color=0x000000,")]
    [InlineData(CanvasFill.ClipHorizontal, "scale=-1:1080,crop=w='min(iw,1920)':h='min(ih,1080)',format=rgba,pad=")]
    [InlineData(CanvasFill.ClipVertical, "scale=1920:-1,crop=w='min(iw,1920)':h='min(ih,1080)',format=rgba,pad=")]
    [InlineData(CanvasFill.PixelPerfect, "[0:v:0]crop=w='min(iw,1920)':h='min(ih,1080)',format=rgba,pad=")]
    public void Fill_modes(CanvasFill fill, string part)
    {
        var graph = SegmentGraph.Build([new GraphSegment(@"C:\in\a.png", MediaKind.Image, false, 5, Fill: fill)], [], Canvas, null);

        Assert.Contains(part, graph.Graph, StringComparison.Ordinal);
        Assert.Equal(["-loop", "1", "-framerate", "25", "-t", "5", "-i", @"file:C:\in\a.png"], graph.InputArguments);
        Assert.Null(graph.AudioLabel);
    }

    [Fact]
    public void A_transparent_picture_on_a_colour_is_laid_over_that_colour()
    {
        var canvas = Canvas with { Background = new Rgb(255, 0, 16) };
        var graph = SegmentGraph.Build([new GraphSegment(@"C:\in\a.png", MediaKind.Image, false, 5, SourceHasAlpha: true)], [], canvas, null);

        Assert.StartsWith(
            "[0:v:0]scale=1920:1080:force_original_aspect_ratio=decrease,format=rgba[p0];\ncolor=c=0xFF0010:s=1920x1080:r=25[c0];\n[c0][p0]overlay=x=(W-w)/2:y=(H-h)/2:eof_action=repeat,format=rgba,fps=25",
            graph.Graph, StringComparison.Ordinal);
    }

    [Fact]
    public void A_transparent_background_pads_with_transparent_black_and_fades_the_alpha()
    {
        var canvas = Canvas with { Background = null, PixelFormat = "yuva444p10le" };
        var graph = SegmentGraph.Build([new GraphSegment(@"C:\in\a.png", MediaKind.Image, false, 5, FadeIn: 1, SourceHasAlpha: true)], [], canvas, null);

        Assert.Contains("format=yuva444p10le,pad=1920:1080:(ow-iw)/2:(oh-ih)/2:color=0x000000@0,", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("fade=t=in:st=0:d=1:alpha=1", graph.Graph, StringComparison.Ordinal);
    }

    [Fact]
    public void Fading_to_black_on_a_transparent_background_uses_black_for_fades_and_gaps()
    {
        var canvas = Canvas with { Background = null, PixelFormat = "rgba" };
        var segments = new[]
        {
            new GraphSegment(@"C:\in\a.png", MediaKind.Image, false, 2, FadeOut: 1, FadesTo: FadeTarget.Black),
            new GraphSegment(@"C:\in\b.png", MediaKind.Image, false, 2),
        };
        var graph = SegmentGraph.Build(segments, [new GraphJoin(Gap: 1)], canvas, null);

        Assert.Contains("fade=t=out:st=1:d=1:color=0x000000[v0]", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("color=c=0x000000:s=1920x1080:r=25,format=rgba,trim=end_frame=25,setsar=1[vg0]", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("[v0][vg0][v1]concat=n=3:v=1:a=0,settb=1/25[vc0]", graph.Graph, StringComparison.Ordinal);
    }

    [Fact]
    public void An_audio_file_in_a_video_shows_the_background_and_a_picture_gives_silence()
    {
        var segments = new[] { new GraphSegment(@"C:\in\a.wav", MediaKind.Audio, true, 2), new GraphSegment(@"C:\in\a.png", MediaKind.Image, false, 3) };
        var graph = SegmentGraph.Build(segments, [new GraphJoin()], Canvas, 48_000);

        Assert.Equal(["-t", "2", "-i", @"file:C:\in\a.wav", "-loop", "1", "-framerate", "25", "-t", "3", "-i", @"file:C:\in\a.png"], graph.InputArguments);
        Assert.Contains("color=c=0x000000:s=1920x1080:r=25,format=rgba,fps=25,tpad=stop_mode=clone:stop_duration=2,trim=end_frame=50,", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("[0:a:0]aresample=48000", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("anullsrc=r=48000:cl=stereo,atrim=end_sample=144000,asetpts=PTS-STARTPTS[a1]", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("[v0][v1]concat=n=2:v=1:a=0,settb=1/25[vc0]", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("[a0][a1]concat=n=2:v=0:a=1[ac0]", graph.Graph, StringComparison.Ordinal);
    }

    [Fact]
    public void Crossfades_mix_the_run_so_far_with_the_next_segment()
    {
        var segments = new[]
        {
            new GraphSegment(@"C:\in\a.mov", MediaKind.Video, true, 4),
            new GraphSegment(@"C:\in\b.mov", MediaKind.Video, true, 4),
            new GraphSegment(@"C:\in\c.mov", MediaKind.Video, true, 4),
        };
        var graph = SegmentGraph.Build(segments, [new GraphJoin(Gap: 1), new GraphJoin(Crossfade: 0.5)], Canvas, 48_000);

        // The run a, gap, b is 9 s long: the crossfade starts 0.5 s before its end.
        Assert.Contains("[v0][vg0][v1]concat=n=3:v=1:a=0,settb=1/25[vc0];\n[vc0][v2]xfade=transition=fade:duration=0.5:offset=8.5[vx1]", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("[a0][ag0][a1]concat=n=3:v=0:a=1[ac0];\n[ac0][a2]acrossfade=d=0.5:c1=tri:c2=tri[ax1]", graph.Graph, StringComparison.Ordinal);
        Assert.EndsWith("[vx1]null[vout];\n[ax1]anull[aout]", graph.Graph, StringComparison.Ordinal);
    }

    [Fact]
    public void A_dip_takes_the_first_picture_out_in_the_first_half_and_brings_the_next_in_in_the_second()
    {
        var segments = new[] { new GraphSegment(@"C:\in\a.mov", MediaKind.Video, false, 4), new GraphSegment(@"C:\in\b.mov", MediaKind.Video, false, 4) };
        var graph = SegmentGraph.Build(segments, [new GraphJoin(Crossfade: 1, Shape: CrossfadeShape.DipToBackground)], Canvas, null);

        Assert.Contains("fade=t=out:st=3:d=0.5:color=0x000000[v0]", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("fade=t=in:st=0.5:d=0.5:color=0x000000[v1]", graph.Graph, StringComparison.Ordinal);
        Assert.Contains("[v0][v1]xfade=transition=fade:duration=1:offset=3[vx0]", graph.Graph, StringComparison.Ordinal);
    }

    [Fact]
    public void Paths_with_percent_are_read_as_one_file()
    {
        var graph = SegmentGraph.Build([new GraphSegment(@"C:\in\50%.png", MediaKind.Image, false, 1)], [], Canvas, null);

        Assert.Equal(["-loop", "1", "-framerate", "25", "-t", "1", "-f", "image2", "-pattern_type", "none", "-i", @"file:C:\in\50%.png"], graph.InputArguments);
    }

    [Fact]
    public void A_seek_goes_before_the_input_for_the_cutter()
    {
        var graph = SegmentGraph.Build([new GraphSegment(@"C:\in\a.mov", MediaKind.Video, true, 2, Seek: 12.5)], [], Canvas, 48_000);

        Assert.Equal(["-ss", "12.5", "-t", "2", "-i", @"file:C:\in\a.mov"], graph.InputArguments);
    }

    [Fact]
    public void Wrong_shapes_are_refused()
    {
        var one = new[] { new GraphSegment(null, MediaKind.Video, false, 1) };
        Assert.Throws<ArgumentException>(() => SegmentGraph.Build([], [], Canvas, null));
        Assert.Throws<ArgumentException>(() => SegmentGraph.Build(one, [new GraphJoin()], Canvas, null));
        Assert.Throws<ArgumentException>(() => SegmentGraph.Build(one, [], null, null));
    }

    [Fact]
    public void Hap_command_with_pcm_sound_and_frame_count()
    {
        var command = Command(new SlideshowOutput { CodecOptions = new ConversionOptions { HapChunksEnabled = true, HapChunkCount = 4 } }, new SlideshowDefaults(), Clip(), Picture());
        var args = command.Arguments.ToList();

        Assert.Equal(["-hide_banner", "-nostdin", "-n", "-loglevel", "info", "-nostats", "-progress", "pipe:1"], args.Take(8));
        Assert.Equal(command.FilterGraph, After(args, "-filter_complex"));
        Assert.Equal(["-map", "[vout]", "-c:v", "hap", "-format", "hap", "-compressor", "snappy", "-chunks", "4", "-map", "[aout]", "-c:a", "pcm_s16le", "-f", "mov", "file:" + Out],
            args.Skip(args.IndexOf("-filter_complex") + 2));
        Assert.Equal(9, command.DurationSeconds);
        Assert.Equal(225, command.FrameCount);
        Assert.Equal("Chunks: 4.", Assert.Single(command.Notes));
        Assert.Contains("format=rgba", command.FilterGraph, StringComparison.Ordinal);
    }

    [Fact]
    public void Mp4_h265_command_with_aac()
    {
        var command = Command(new SlideshowOutput { VideoFunction = Mp4Function.H265 }, new SlideshowDefaults(), Clip());
        var args = command.Arguments.ToList();

        Assert.Equal(["-map", "[vout]", "-c:v", "libx265", "-preset", "medium", "-crf", "28", "-pix_fmt", "yuv420p", "-tag:v", "hvc1", "-map", "[aout]", "-c:a", "aac", "-b:a", "192k",
            "-movflags", "+faststart", "-f", "mp4", "file:" + Out], args.Skip(args.IndexOf("-filter_complex") + 2));
        Assert.Contains("format=yuv420p", command.FilterGraph, StringComparison.Ordinal);
    }

    [Fact]
    public void ProRes_4444_on_transparent_keeps_alpha_and_422_on_transparent_goes_black()
    {
        var alpha = Command(new SlideshowOutput { VideoFunction = "prores", Background = null, CodecOptions = new ConversionOptions { ProResProfile = ProResProfile.P4444 } }, new SlideshowDefaults(), Picture());
        Assert.Contains("format=yuva444p10le,pad=1920:1080:(ow-iw)/2:(oh-ih)/2:color=0x000000@0", alpha.FilterGraph, StringComparison.Ordinal);
        Assert.Equal("yuva444p10le", After(alpha.Arguments, "-pix_fmt"));
        Assert.Empty(alpha.Notes);

        var opaque = Command(new SlideshowOutput { VideoFunction = "prores", Background = null }, new SlideshowDefaults(), Picture());
        Assert.Contains("format=yuv444p10le,pad=1920:1080:(ow-iw)/2:(oh-ih)/2:color=0x000000,", opaque.FilterGraph, StringComparison.Ordinal);
        Assert.Equal("yuv422p10le", After(opaque.Arguments, "-pix_fmt"));
        Assert.Equal("ProRes has no alpha: the transparent background becomes black.", Assert.Single(opaque.Notes));
    }

    [Fact]
    public void No_sound_when_embed_audio_is_off_or_no_item_has_sound()
    {
        Assert.Contains("-an", Command(new SlideshowOutput { EmbedAudio = false }, new SlideshowDefaults(), Clip()).Arguments);

        var silent = Command(new SlideshowOutput(), new SlideshowDefaults(), Picture(), Clip(audio: false));
        Assert.Contains("-an", silent.Arguments);
        Assert.DoesNotContain("anullsrc", silent.FilterGraph, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(SlideshowAudioFormat.Wav, 16, new[] { "-c:a", "pcm_s16le", "-rf64", "auto", "-f", "wav" })]
    [InlineData(SlideshowAudioFormat.Wav, 24, new[] { "-c:a", "pcm_s24le", "-rf64", "auto", "-f", "wav" })]
    [InlineData(SlideshowAudioFormat.Mp3, 16, new[] { "-c:a", "libmp3lame", "-b:a", "320k", "-f", "mp3" })]
    [InlineData(SlideshowAudioFormat.Aac, 16, new[] { "-c:a", "aac", "-b:a", "256k", "-f", "ipod" })]
    public void Audio_exports(SlideshowAudioFormat format, int bits, string[] tail)
    {
        var command = Command(new SlideshowOutput { Kind = SlideshowOutputKind.Audio, AudioFormat = format, WavBits = bits }, new SlideshowDefaults(), Sound(), Picture(), Clip());
        var args = command.Arguments.ToList();

        Assert.Equal(["-map", "[aout]", .. tail, "file:" + Out], args.Skip(args.IndexOf("-filter_complex") + 2));
        Assert.DoesNotContain("@\"C:\\in\\a.png\"", args);
        Assert.DoesNotContain(@"file:C:\in\a.png", args);
        Assert.Equal(11, command.DurationSeconds);
        Assert.Null(command.FrameCount);
    }

    [Fact]
    public void A_blocked_timeline_is_refused()
    {
        var items = new[] { new SlideshowItem(@"C:\in\x.mov", MediaProbeState.Pending, null) };
        var output = new SlideshowOutput();

        Assert.Throws<InvalidOperationException>(() => SlideshowCommandBuilder.Build(items, SlideshowTimelineBuilder.Build(items, new SlideshowDefaults(), output), output, Out));
    }

    [Fact]
    public void The_job_reads_each_played_file_once_and_works_for_the_output_length()
    {
        var job = new SeekAndDecode.Core.Queue.SlideshowJob(new([Clip(), Picture(), Clip(), Sound()]), new SlideshowDefaults { CrossfadeSeconds = 1 },
            new SlideshowOutput { Kind = SlideshowOutputKind.Audio, SkipItemsWithoutAudio = true }, @"D:\out\show.wav");

        Assert.Equal(SeekAndDecode.Core.Queue.JobKind.Slideshow, job.Kind);
        Assert.Equal([@"C:\in\clip.mov", @"C:\in\a.wav"], job.InputPaths);
        Assert.Equal(8, job.WorkSeconds);
        Assert.Contains("file:x.part", job.Command("x.part").Arguments);
    }

    private static GraphSegment Big(int i) => new($@"C:\in\{i}.mov", MediaKind.Video, true, 2, Pixels: 3840L * 2160);

    [Fact]
    public void A_short_list_is_one_group_and_one_step()
    {
        var steps = SlideshowCommandBuilder.Plan([Clip(), Picture(), Clip()], SlideshowTimelineBuilder.Build([Clip(), Picture(), Clip()], new SlideshowDefaults(), new SlideshowOutput()),
            new SlideshowOutput(), Out, _ => throw new InvalidOperationException("no group file"));

        var step = Assert.Single(steps);
        Assert.True(step.IsFinal);
        Assert.Equal(Out, step.OutputPath);
        Assert.Empty(step.Consumes);
    }

    [Fact]
    public void Groups_keep_within_the_pixel_budget_and_never_leave_one_segment_alone()
    {
        // 4K pictures on a 1080p canvas: 8.3 + 2.1 million pixels each, three fit 40 million.
        var groups = SlideshowCommandBuilder.Groups([.. Enumerable.Range(0, 10).Select(Big)], Canvas);

        Assert.Equal([(0, 3), (3, 6), (6, 10)], groups);
    }

    [Fact]
    public void Groups_hold_at_most_25_segments_and_at_least_two()
    {
        var small = Enumerable.Range(0, 60).Select(i => new GraphSegment($@"C:\in\{i}.png", MediaKind.Image, false, 1, Pixels: 100)).ToList();
        Assert.Equal([(0, 25), (25, 50), (50, 60)], SlideshowCommandBuilder.Groups(small, Canvas with { Width = 100, Height = 100 }));

        var huge = Enumerable.Range(0, 5).Select(i => new GraphSegment($@"C:\in\{i}.png", MediaKind.Image, false, 1, Pixels: 100_000_000)).ToList();
        Assert.Equal([(0, 2), (2, 5)], SlideshowCommandBuilder.Groups(huge, Canvas));
    }

    [Fact]
    public void A_long_list_renders_groups_then_joins_them_with_the_same_transitions()
    {
        var items = Enumerable.Range(0, 7).Select(i => new SlideshowItem($@"C:\in\{i}.mov", MediaProbeState.Done,
            new MediaInfo { Kind = MediaKind.Video, Width = 3840, Height = 2160, DurationSeconds = 4, HasAudio = true },
            i == 2 ? new SlideshowOverrides { CrossfadeShape = CrossfadeShape.DipToBackground } : null)).ToArray();
        var output = new SlideshowOutput();
        var timeline = SlideshowTimelineBuilder.Build(items, new SlideshowDefaults { CrossfadeSeconds = 1 }, output);

        var steps = SlideshowCommandBuilder.Plan(items, timeline, output, Out, i => $@"D:\out\g{i}.mkv");

        // Groups 0-2, 3-6, then the join; the dip after item 2 is split: its first half in group 0, its second half in group 1.
        Assert.Equal([@"D:\out\g0.mkv", @"D:\out\g1.mkv", Out], steps.Select(s => s.OutputPath));
        Assert.Equal([false, false, true], steps.Select(s => s.IsFinal));
        var first = steps[0].Command;
        Assert.Equal(["-c:v", "ffv1", "-level", "3", "-g", "1", "-slices", "16"], first.Arguments.SkipWhile(a => a != "-c:v").Take(8));
        Assert.Contains("pcm_f32le", first.Arguments);
        Assert.Equal(["-f", "matroska", @"file:D:\out\g0.mkv"], first.Arguments.TakeLast(3));
        Assert.Equal(10, first.DurationSeconds);
        Assert.Equal(250, first.FrameCount);
        Assert.Contains("fade=t=out:st=3:d=0.5:color=0x000000[v2]", first.FilterGraph, StringComparison.Ordinal);
        Assert.Contains("fade=t=in:st=0.5:d=0.5:color=0x000000[v0]", steps[1].Command.FilterGraph, StringComparison.Ordinal);
        Assert.Equal(13, steps[1].Command.DurationSeconds);

        var final = steps[2];
        Assert.Equal([@"D:\out\g0.mkv", @"D:\out\g1.mkv"], final.Consumes);
        Assert.Contains("[v0][v1]xfade=transition=fade:duration=1:offset=9[vx0]", final.Command.FilterGraph, StringComparison.Ordinal);
        Assert.Contains("[a0][a1]acrossfade=d=1", final.Command.FilterGraph, StringComparison.Ordinal);
        Assert.DoesNotContain("fade=t=", final.Command.FilterGraph.Replace("xfade=", "", StringComparison.Ordinal).Replace("acrossfade=", "", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.Equal(22, final.Command.DurationSeconds);
        Assert.Equal(550, final.Command.FrameCount);
        Assert.Contains("Long list: rendered in 2 groups, then joined.", final.Command.Notes);
        Assert.Equal(["-c:v", "hap"], final.Command.Arguments.SkipWhile(a => a != "-c:v").Take(2));
    }

    [Fact]
    public void Many_groups_are_joined_in_groups_again()
    {
        var items = Enumerable.Range(0, 120).Select(i => new SlideshowItem($@"C:\in\{i}.mov", MediaProbeState.Done,
            new MediaInfo { Kind = MediaKind.Video, Width = 3840, Height = 2160, DurationSeconds = 1, HasAudio = false })).ToArray();
        var output = new SlideshowOutput { Width = 3840, Height = 2160 };
        var timeline = SlideshowTimelineBuilder.Build(items, new SlideshowDefaults(), output);

        var steps = SlideshowCommandBuilder.Plan(items, timeline, output, Out, i => $@"D:\out\g{i}.mkv");

        // 4K on a 4K canvas: two items a group (60 groups), then two group files a group again, and so on.
        Assert.True(steps.Count > 61);
        Assert.Single(steps, s => s.IsFinal);
        Assert.Equal(120, steps[^1].Command.DurationSeconds);
        var produced = steps.Where(s => !s.IsFinal).Select(s => s.OutputPath).ToList();
        Assert.Equal(produced.Order(), steps.SelectMany(s => s.Consumes).Order());
        Assert.DoesNotContain("-c:a", steps[0].Command.Arguments);
    }

    [Fact]
    public void A_long_graph_goes_to_a_file_and_only_sound_exports_get_that_long()
    {
        // Pictures are rendered in groups of at most 25 inputs; a sound export is one graph however long it is.
        var items = Enumerable.Range(0, 150).Select(i => new SlideshowItem($@"C:\a very long folder name for the test\another level of folders\sound number {i:000}.wav", MediaProbeState.Done,
            new MediaInfo { Kind = MediaKind.Audio, DurationSeconds = 1, HasAudio = true })).ToArray();
        var command = Command(new SlideshowOutput { Kind = SlideshowOutputKind.Audio }, new SlideshowDefaults { CrossfadeSeconds = 0.5 }, items);

        Assert.True(command.NeedsGraphFile);
        var withFile = command.WithGraphFile(@"C:\temp\graph.txt");
        Assert.Equal(@"C:\temp\graph.txt", After(withFile.Arguments, "-/filter_complex"));
        Assert.DoesNotContain("-filter_complex", withFile.Arguments);
        Assert.False(Command(new SlideshowOutput(), new SlideshowDefaults(), Clip()).NeedsGraphFile);
    }

    [Fact]
    public void A_sound_export_whose_inputs_pass_the_command_line_limit_is_blocked_with_the_reason()
    {
        static SlideshowItem[] Sounds(int count, string folder) => [.. Enumerable.Range(0, count).Select(i => new SlideshowItem(
            folder + string.Create(CultureInfo.InvariantCulture, $"sound number {i:000} with a long descriptive name of the take.wav"), MediaProbeState.Done,
            new MediaInfo { Kind = MediaKind.Audio, DurationSeconds = 1, HasAudio = true }))];
        var folder = @"C:\a very long folder name for the test\another level of folders\and a third one with a long name\";
        var audio = new SlideshowOutput { Kind = SlideshowOutputKind.Audio };

        var fits = new SlideshowJob(new(Sounds(150, folder)), new SlideshowDefaults(), audio, @"D:\Shows\slideshow.wav");
        Assert.Null(fits.CommandTooLong());

        var tooMany = new SlideshowJob(new(Sounds(300, folder)), new SlideshowDefaults(), audio, @"D:\Shows\slideshow.wav");
        var reason = tooMany.CommandTooLong();
        Assert.NotNull(reason);
        Assert.StartsWith("Too many files or paths too long for one export: the ffmpeg command would need ", reason, StringComparison.Ordinal);
        Assert.EndsWith("Split the list into two slideshows, or move the files to a folder with a shorter path", reason, StringComparison.Ordinal);

        // Pictures are rendered in groups, so the same count of video items fits
        var pictures = Enumerable.Range(0, 300).Select(i => new SlideshowItem(folder + string.Create(CultureInfo.InvariantCulture, $"picture number {i:000} with a long descriptive name.png"),
            MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image, Width = 64, Height = 64 })).ToArray();
        Assert.Null(new SlideshowJob(new(pictures), new SlideshowDefaults { ImageSeconds = 1 }, new SlideshowOutput(), @"D:\Shows\slideshow.mov").CommandTooLong());
    }
}
