using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Tests.Cutter;

public sealed class CutCommandTests
{
    private const string Out = @"C:\out\clip_cut.mov.part";

    private static readonly CutSource H264 = new()
    {
        Path = @"C:\in\clip.mp4",
        Kind = MediaKind.Video,
        DurationSeconds = 20,
        Rate = new FrameRate(25, 1),
        Width = 1920,
        Height = 1080,
        HasAudio = true,
        AudioTracks = 1,
        VideoCodec = "H.264",
        AudioCodec = "AAC",
        SampleRate = 44_100,
    };

    private static readonly CutSource Wav = new()
    {
        Path = @"C:\in\take.wav",
        Kind = MediaKind.Audio,
        DurationSeconds = 30,
        HasAudio = true,
        AudioTracks = 1,
        AudioCodec = "PCM 24-bit",
        SampleRate = 48_000,
    };

    private static readonly IReadOnlyList<CutPart> Two = [new CutPart(1, 5), new CutPart(8, 12)];

    private static IReadOnlyList<SlideshowStep> Plan(CutSource source, CutExport export, IReadOnlyList<CutPart>? parts = null, CutJoins? joins = null, int? only = null, string output = Out)
    {
        var job = new CutJob(source, new(parts ?? Two), joins ?? new CutJoins(), export, output, only);
        return job.Steps(output, n => $@"C:\out\tmp{n}");
    }

    private static List<string> Args(SlideshowStep step) => [.. step.Command.Arguments];

    [Theory]
    [InlineData("HAP", HapFunction.Hap, null)]
    [InlineData("HAP Alpha", HapFunction.HapAlpha, null)]
    [InlineData("HAP Q", HapFunction.HapQ, null)]
    [InlineData("HAP Q Alpha", HapFunction.HapAlpha, null)]
    [InlineData("H.264", Mp4Function.H264, null)]
    [InlineData("HEVC", Mp4Function.H265, null)]
    [InlineData("ProRes 422 LT", ProResFunction.ProRes, ProResProfile.Lt)]
    [InlineData("ProRes 4444", ProResFunction.ProRes, ProResProfile.P4444)]
    [InlineData("DNxHR HQ", ProResFunction.ProRes, ProResProfile.Hq)]
    public void Same_as_source_keeps_the_format_or_falls_back_to_ProRes(string codec, string function, ProResProfile? profile)
    {
        var output = CutFormats.SameAsSource(H264 with { VideoCodec = codec }, audioOutput: false);

        Assert.Equal(function, output.VideoFunction);
        if (profile is { } p)
        {
            Assert.Equal(p, output.CodecOptions.ProResProfile);
        }
    }

    [Fact]
    public void Same_as_source_of_an_unknown_codec_with_alpha_is_ProRes_4444()
    {
        Assert.Equal(ProResProfile.P4444, CutFormats.SameAsSource(H264 with { VideoCodec = "QuickTime RLE", HasAlpha = true }, false).CodecOptions.ProResProfile);
    }

    [Theory]
    [InlineData("MP3", SlideshowAudioFormat.Mp3, 16)]
    [InlineData("AAC", SlideshowAudioFormat.Aac, 16)]
    [InlineData("PCM 16-bit", SlideshowAudioFormat.Wav, 16)]
    [InlineData("PCM 24-bit", SlideshowAudioFormat.Wav, 24)]
    [InlineData("FLAC", SlideshowAudioFormat.Wav, 16)]
    public void Same_as_source_of_sound(string codec, SlideshowAudioFormat format, int bits)
    {
        var output = CutFormats.SameAsSource(Wav with { AudioCodec = codec }, audioOutput: true);

        Assert.Equal((format, bits), (output.AudioFormat, output.WavBits));
    }

    [Fact]
    public void The_effective_output_takes_size_rate_and_sound_from_the_source()
    {
        var odd = H264 with { Width = 1918, Height = 1078, VideoCodec = "HAP", Rate = new FrameRate(30000, 1001) };

        var output = CutFormats.Effective(odd, new CutExport());

        Assert.Equal((1920, 1080), (output.Width, output.Height));
        Assert.Equal(new FrameRate(30000, 1001), output.Rate);
        Assert.Equal(44_100, output.SampleRate);
        Assert.NotNull(output.Background);
        Assert.Equal(".mov", CutFormats.Extension(odd, new CutExport()));
        Assert.Equal(".mp4", CutFormats.Extension(H264, new CutExport()));

        var alpha = CutFormats.Effective(H264 with { VideoCodec = "HAP Alpha", HasAlpha = true }, new CutExport());
        Assert.Null(alpha.Background);

        var chosen = CutFormats.Effective(H264, new CutExport { SameAsSource = false, Format = new SlideshowOutput { VideoFunction = HapFunction.HapQ } });
        Assert.Equal(HapFunction.HapQ, chosen.VideoFunction);
        Assert.Equal(SlideshowOutputKind.Audio, CutFormats.Effective(H264, new CutExport { AudioOnly = true }).Kind);
        Assert.Equal(".m4a", CutFormats.Extension(H264, new CutExport { AudioOnly = true }));
    }

    [Fact]
    public void Exact_reads_each_part_from_its_place_and_joins_them()
    {
        var steps = Plan(H264, new CutExport(), joins: new CutJoins { Default = new CutJoin(CutJoinKind.Crossfade, 0.4) });

        var step = Assert.Single(steps);
        var args = Args(step);
        // Read from a second before each mark (at most from the start), the filters drop it: the first frame is the one at the mark.
        Assert.Equal(["-t", "5", "-i", @"file:C:\in\clip.mp4", "-ss", "7", "-t", "5", "-i", @"file:C:\in\clip.mp4"],
            args.SkipWhile(a => a != "-t").TakeWhile(a => a != SlideshowCommand.GraphOption));
        Assert.Contains("[0:V:0]trim=start=1,setpts=PTS-STARTPTS,crop", step.Command.FilterGraph, StringComparison.Ordinal);
        Assert.Contains("[1:a:0]atrim=start=1,asetpts=PTS-STARTPTS,aresample", step.Command.FilterGraph, StringComparison.Ordinal);
        Assert.Contains("xfade=transition=fade:duration=0.4:offset=3.6", step.Command.FilterGraph, StringComparison.Ordinal);
        Assert.Contains("acrossfade=d=0.4", step.Command.FilterGraph, StringComparison.Ordinal);
        Assert.Contains("libx264", args);
        Assert.Equal(7.6, step.Command.DurationSeconds, 9);
    }

    [Fact]
    public void Exact_seeks_from_the_container_start_to_the_marks()
    {
        var steps = Plan(H264 with { SeekOffset = 0.5 }, new CutExport());

        Assert.Equal(["0.5", "7.5"], Args(steps[0]).Select((a, i) => (a, i)).Where(x => x.a == "-ss").Select(x => Args(steps[0])[x.i + 1]));
    }

    [Fact]
    public void Exact_fade_out_and_in_and_whole_result_fades()
    {
        var joins = new CutJoins { FadeInSeconds = 1, FadeOutSeconds = 1, Default = new CutJoin(CutJoinKind.FadeOutIn, FadeOutSeconds: 0.5, FadeInSeconds: 0.25) };

        var graph = Plan(H264, new CutExport(), joins: joins)[0].Command.FilterGraph;

        Assert.Contains("fade=t=in:st=0:d=1:color=0x000000", graph, StringComparison.Ordinal);
        Assert.Contains("fade=t=out:st=3.5:d=0.5:color=0x000000", graph, StringComparison.Ordinal);
        Assert.Contains("fade=t=in:st=0:d=0.25:color=0x000000", graph, StringComparison.Ordinal);
        Assert.Contains("fade=t=out:st=3:d=1:color=0x000000", graph, StringComparison.Ordinal);
        Assert.Contains("afade=t=out:st=3.5:d=0.5", graph, StringComparison.Ordinal);
        Assert.Contains("concat=n=2", graph, StringComparison.Ordinal);
    }

    [Fact]
    public void Exact_keeps_every_audio_track_when_asked()
    {
        var three = H264 with { AudioTracks = 3 };

        var all = Args(Plan(three, new CutExport { AllAudioTracks = true })[0]);
        var first = Args(Plan(three, new CutExport())[0]);

        Assert.Equal(["[vout]", "[aout]", "[aout1]", "[aout2]"], all.Select((a, i) => (a, i)).Where(x => x.a == "-map").Select(x => all[x.i + 1]));
        Assert.Equal(["[vout]", "[aout]"], first.Select((a, i) => (a, i)).Where(x => x.a == "-map").Select(x => first[x.i + 1]));
        Assert.Contains("[0:a:2]", Plan(three, new CutExport { AllAudioTracks = true })[0].Command.FilterGraph, StringComparison.Ordinal);
        Assert.False(CutFormats.CanKeepAllTracks(three, new CutExport { AudioOnly = true }));
    }

    [Fact]
    public void Exact_sound_only_from_a_video_and_from_a_wav()
    {
        var fromVideo = Plan(H264, new CutExport { AudioOnly = true }, output: @"C:\out\clip_cut.m4a.part");
        Assert.DoesNotContain("[vout]", Args(fromVideo[0]));
        Assert.Contains("aac", Args(fromVideo[0]));

        var wav = Args(Plan(Wav, new CutExport(), output: @"C:\out\take_cut.wav.part")[0]);
        Assert.Contains("pcm_s24le", wav);
        Assert.Equal("wav", wav[wav.LastIndexOf("-f") + 1]);
    }

    [Fact]
    public void Each_part_as_its_own_file_writes_only_its_part()
    {
        var step = Assert.Single(Plan(H264, new CutExport { EachPart = true }, only: 1));

        Assert.Equal(["-ss", "7", "-t", "5"], Args(step).SkipWhile(a => a != "-ss").Take(4));
        Assert.Equal(4, step.Command.DurationSeconds, 9);
    }






    [Fact]
    public void A_variable_frame_rate_source_uses_its_nominal_rate()
    {
        var info = new Core.Media.MediaInfo { Kind = MediaKind.Video, FrameRateFraction = "125/11", IsVariableFrameRate = true, NominalFrameRate = 25 };

        Assert.Equal(new FrameRate(25, 1), CutSource.From(@"C:\in\v.mp4", MediaProbeState.Done, info)!.Rate);
        Assert.Equal(new FrameRate(125, 11), CutSource.From(@"C:\in\v.mp4", MediaProbeState.Done, info with { IsVariableFrameRate = false })!.Rate);
    }


    [Fact]
    public void A_cut_job_reads_one_file_and_counts_its_output_seconds()
    {
        var job = new CutJob(H264, new(Two), new CutJoins(), new CutExport(), @"C:\out\clip_cut.mp4");
        var part = job with { Export = new CutExport { EachPart = true }, PartIndex = 1 };

        Assert.Equal(JobKind.Cut, job.Kind);
        Assert.Equal([H264.Path], job.InputPaths);
        Assert.Equal(8, job.WorkSeconds!.Value, 9);
        Assert.Equal(4, part.WorkSeconds!.Value, 9);
    }
}
