using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Conversion;

public class ConversionPlannerTests
{
    private static readonly MediaInfo Video = new() { Kind = MediaKind.Video, Width = 1920, Height = 1080, HasAudio = true, DurationSeconds = 5 };
    private static readonly MediaInfo Image = new() { Kind = MediaKind.Image, Width = 100, Height = 100 };
    private static readonly MediaInfo Audio = new() { Kind = MediaKind.Audio, HasAudio = true, DurationSeconds = 5 };

    private static IReadOnlyList<PlannedOutput> Plan(IReadOnlyList<PanelFile> files, ConversionSettings? settings = null, HashSet<string>? existing = null, HashSet<string>? reserved = null) =>
        ConversionPlanner.Plan(files, settings ?? new ConversionSettings(), p => existing?.Contains(p) == true, p => reserved?.Contains(p) == true);

    [Fact]
    public void Each_type_uses_its_own_target()
    {
        var plan = Plan([new(@"D:\a\clip.mxf", MediaKind.Video, Video), new(@"D:\a\logo.tif", MediaKind.Image, Image), new(@"D:\a\song.mp3", MediaKind.Audio, Audio)]);

        Assert.Equal([@"D:\a\clip.mov", @"D:\a\logo.png", @"D:\a\song.wav"], plan.Select(p => p.TargetPath));
        Assert.All(plan, p => Assert.True(p.CanQueue));
    }

    [Fact]
    public void Files_not_analysed_or_refused_are_explained()
    {
        var silent = Video with { HasAudio = false };
        var settings = new ConversionSettings { VideoFunction = "wav" };

        var plan = Plan([new(@"D:\a.mov", MediaKind.Video, null), new(@"D:\b.mov", MediaKind.Video, null, AnalysisFailed: true), new(@"D:\c.mov", MediaKind.Video, silent)], settings);

        Assert.Equal([ConversionPlanner.NotAnalysed, ConversionPlanner.Unreadable, WavFunction.NoAudio], plan.Select(p => p.Problem));
        Assert.All(plan, p => Assert.False(p.CanQueue));
    }

    [Fact]
    public void Existing_and_reserved_names_are_conflicts()
    {
        var plan = Plan(
            [new(@"D:\a\x.mov", MediaKind.Video, Video), new(@"D:\a\y.mov", MediaKind.Video, Video)],
            new ConversionSettings { VideoFunction = "mp4" },
            existing: new HashSet<string> { @"D:\a\x.mp4" },
            reserved: new HashSet<string> { @"D:\a\y.mp4" });

        Assert.All(plan, p => Assert.True(p.Exists));
    }

    [Fact]
    public void Same_output_name_within_one_conversion_gets_a_number()
    {
        var plan = Plan([new(@"D:\a\clip.mov", MediaKind.Video, Video), new(@"D:\a\clip.mxf", MediaKind.Video, Video)], new ConversionSettings { VideoFunction = "mp4" });

        Assert.Equal([@"D:\a\clip.mp4", @"D:\a\clip_2.mp4"], plan.Select(p => p.TargetPath));
        Assert.Equal(ConversionPlanner.SameNameInBatch, plan[1].Note);
        Assert.False(plan[1].Exists);
    }

    [Fact]
    public void One_wav_per_track_plans_one_output_per_track()
    {
        var twoTracks = Video with { OtherAudioTracks = new EquatableArray<string>(["b"]) };
        var settings = new ConversionSettings { VideoFunction = "wav", Options = new ConversionOptions { WavAudioTracks = WavAudioTracks.OnePerTrack } };

        var plan = Plan([new(@"D:\a\clip.mov", MediaKind.Video, twoTracks)], settings);

        Assert.Equal([@"D:\a\clip_a1.wav", @"D:\a\clip_a2.wav"], plan.Select(p => p.TargetPath));
        Assert.Equal([0, 1], plan.Select(p => p.Part.AudioTrack ?? -1));
        Assert.Equal(1, ConversionPlanner.Job(plan[1], settings, plan[1].TargetPath!, false).AudioTrack);
    }

    [Fact]
    public void Same_as_source_is_a_problem()
    {
        var plan = Plan([new(@"D:\a\song.wav", MediaKind.Audio, Audio)]);

        Assert.Equal(OutputNaming.SameAsSource, plan.Single().Problem);
    }

    [Fact]
    public void A_job_carries_the_choices()
    {
        var settings = new ConversionSettings { Options = new ConversionOptions { HapChunksEnabled = true }, Output = new OutputRules { Suffix = "_x" } };
        var output = Plan([new(@"D:\a\clip.mxf", MediaKind.Video, Video)], settings).Single();

        var job = ConversionPlanner.Job(output, settings, @"D:\a\clip_x_2.mov", true);

        Assert.Equal("hap", job.FunctionId);
        Assert.True(job.Options.HapChunksEnabled);
        Assert.True(job.MayReplaceOutput);
        Assert.Equal(@"D:\a\clip_x_2.mov", job.OutputPath);
        Assert.Throws<ArgumentException>(() => ConversionPlanner.Job(Plan([new(@"D:\a.mov", MediaKind.Video, null)]).Single(), settings, "x", false));
    }

    [Fact]
    public void Summary_counts_files_by_type()
    {
        Assert.Equal("No files", ConversionPlanner.FilesSummary([]));
        Assert.Equal("1 file: 1 audio", ConversionPlanner.FilesSummary([new(@"D:\a.mp3", MediaKind.Audio, null)]));
        Assert.Equal("3 files: 2 video, 1 image", ConversionPlanner.FilesSummary([new("a", MediaKind.Video, null), new("b", MediaKind.Video, null), new("c", MediaKind.Image, null)]));
    }

    [Fact]
    public void Settings_bring_back_unknown_or_wrong_targets()
    {
        var settings = new ConversionSettings { VideoFunction = "notchlc", ImageFunction = "wav", AudioFunction = "png", ParallelJobs = 9 }.Normalized();

        Assert.Equal(("hap", "png", "wav", 4), (settings.VideoFunction, settings.ImageFunction, settings.AudioFunction, settings.ParallelJobs));
        Assert.Equal("prores", new ConversionSettings().WithFunction(MediaKind.Image, "prores").ImageFunction);
    }
}
