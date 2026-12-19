using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Tests.Slideshow;

public sealed class SlideshowTimelineTests
{
    private static readonly SlideshowOutput Video = new();

    private static SlideshowItem Clip(double seconds, bool audio = true, SlideshowOverrides? own = null) =>
        new(@"C:\in\clip.mov", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Video, Width = 1920, Height = 1080, DurationSeconds = seconds, HasAudio = audio }, own);

    private static SlideshowItem Picture(SlideshowOverrides? own = null) =>
        new(@"C:\in\a.png", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image, Width = 800, Height = 600 }, own);

    private static SlideshowItem Sound(double seconds) =>
        new(@"C:\in\a.wav", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Audio, DurationSeconds = seconds, HasAudio = true });

    private static SlideshowTimeline Build(SlideshowDefaults defaults, params SlideshowItem[] items) => SlideshowTimelineBuilder.Build(items, defaults, Video);

    [Fact]
    public void Items_follow_each_other_and_images_last_five_seconds()
    {
        var t = Build(new SlideshowDefaults(), Clip(10), Picture(), Sound(3.6));

        Assert.Equal([0, 10, 15], t.Entries.Select(e => e.Start!.Value));
        Assert.Equal([10, 5, 3.6], t.Entries.Select(e => Math.Round(e.Length!.Value, 9)));
        Assert.Equal(18.6, t.TotalSeconds!.Value, 9);
        Assert.True(t.CanExport);
        Assert.Null(t.Blocker);
    }

    [Fact]
    public void Crossfades_overlap_and_gaps_add()
    {
        var crossfade = Build(new SlideshowDefaults { CrossfadeSeconds = 1 }, Clip(10), Picture(), Clip(4));
        Assert.Equal([0, 9, 13], crossfade.Entries.Select(e => e.Start!.Value));
        Assert.Equal(17, crossfade.TotalSeconds);

        var gap = Build(new SlideshowDefaults { GapSeconds = 0.4 }, Clip(10), Picture(), Clip(4));
        Assert.Equal([0, 10.4, 15.8], gap.Entries.Select(e => Math.Round(e.Start!.Value, 9)));
        Assert.Equal(19.8, gap.TotalSeconds!.Value, 9);
    }

    [Fact]
    public void The_last_item_has_no_join_after_it()
    {
        var t = Build(new SlideshowDefaults { CrossfadeSeconds = 1, GapSeconds = 0 }, Clip(10), Clip(4));

        Assert.Equal(0, t.Entries[1].CrossfadeAfter);
        Assert.Equal(13, t.TotalSeconds);
    }

    [Fact]
    public void A_gap_excludes_the_crossfade_at_its_join_and_the_row_says_so()
    {
        var t = Build(new SlideshowDefaults { CrossfadeSeconds = 1 }, Clip(10, own: new SlideshowOverrides { GapSeconds = 2 }), Clip(4), Clip(4));

        Assert.Equal(0, t.Entries[0].CrossfadeAfter);
        Assert.Equal(2, t.Entries[0].GapAfter);
        Assert.Contains(SlideshowTimelineBuilder.CrossfadeWithGap, t.Entries[0].Notes);
        Assert.Equal(1, t.Entries[1].CrossfadeAfter);
        Assert.Equal([0, 12, 15], t.Entries.Select(e => e.Start!.Value));
    }

    [Fact]
    public void A_crossfade_replaces_the_fades_at_its_join_only()
    {
        var defaults = new SlideshowDefaults { FadeInSeconds = 1, FadeOutSeconds = 1 };
        var t = Build(defaults, Clip(10, own: new SlideshowOverrides { CrossfadeSeconds = 2 }), Clip(10), Clip(10));

        Assert.Equal((1d, 0d), (t.Entries[0].FadeIn, t.Entries[0].FadeOut));
        Assert.Equal((0d, 1d), (t.Entries[1].FadeIn, t.Entries[1].FadeOut));
        Assert.Equal((1d, 1d), (t.Entries[2].FadeIn, t.Entries[2].FadeOut));
        Assert.Contains(t.Entries[0].Notes, n => n.StartsWith("Fade out not used", StringComparison.Ordinal));
        Assert.Contains(t.Entries[1].Notes, n => n.StartsWith("Fade in not used", StringComparison.Ordinal));
        Assert.Empty(t.Entries[2].Notes);
    }

    [Fact]
    public void Overrides_win_over_the_defaults()
    {
        var own = new SlideshowOverrides { LengthSeconds = 2, FadeInSeconds = 0.5, Fill = CanvasFill.Stretch, CrossfadeShape = CrossfadeShape.DipToBackground, CrossfadeSeconds = 0.5, FadesTo = FadeTarget.Black };
        var t = Build(new SlideshowDefaults { FadeInSeconds = 1 }, Picture(own), Picture());

        var first = t.Entries[0];
        Assert.Equal(2, first.Length);
        Assert.Equal(0.5, first.FadeIn);
        Assert.Equal(CanvasFill.Stretch, first.Fill);
        Assert.Equal(CrossfadeShape.DipToBackground, first.ShapeAfter);
        Assert.Equal(FadeTarget.Black, first.FadesTo);
        Assert.Equal(CanvasFill.Fit, t.Entries[1].Fill);
        Assert.Equal(FadeTarget.Transparent, t.Entries[1].FadesTo);
    }

    [Fact]
    public void A_shorter_length_trims_a_clip_and_a_longer_one_is_a_problem()
    {
        var shorter = Build(new SlideshowDefaults(), Clip(10, own: new SlideshowOverrides { LengthSeconds = 4 }));
        Assert.Equal(4, shorter.TotalSeconds);
        Assert.True(shorter.CanExport);

        var longer = Build(new SlideshowDefaults(), Clip(10, own: new SlideshowOverrides { LengthSeconds = 12 }));
        Assert.Equal("Length 12 s is longer than the file (10 s).", Assert.Single(longer.Entries[0].Problems));
        Assert.False(longer.CanExport);
    }

    [Fact]
    public void Transitions_that_fit_exactly_are_accepted()
    {
        var t = Build(new SlideshowDefaults { FadeInSeconds = 2.5, FadeOutSeconds = 2.5 }, Picture());

        Assert.True(t.CanExport);
    }

    [Fact]
    public void Fades_longer_than_the_item_block_with_the_reason()
    {
        var t = Build(new SlideshowDefaults { FadeInSeconds = 3, FadeOutSeconds = 3 }, Picture());

        Assert.Equal("Transitions 6 s are longer than the item (5 s): fade in 3 s, fade out 3 s.", Assert.Single(t.Entries[0].Problems));
        Assert.Equal("Item 1: Transitions 6 s are longer than the item (5 s): fade in 3 s, fade out 3 s.", t.Blocker);
    }

    [Fact]
    public void A_crossfade_longer_than_the_next_item_blocks_on_that_item()
    {
        var t = Build(new SlideshowDefaults { CrossfadeSeconds = 3 }, Clip(10), Clip(2));

        Assert.Empty(t.Entries[0].Problems);
        Assert.Equal("Transitions 3 s are longer than the item (2 s): crossfade in 3 s.", Assert.Single(t.Entries[1].Problems));
    }

    [Fact]
    public void Crossfades_in_and_out_of_one_item_must_both_fit()
    {
        var t = Build(new SlideshowDefaults { CrossfadeSeconds = 3 }, Clip(10), Picture(), Clip(10));

        Assert.Equal("Transitions 6 s are longer than the item (5 s): crossfade in 3 s, crossfade out 3 s.", Assert.Single(t.Entries[1].Problems));
    }

    [Fact]
    public void Negative_values_are_problems()
    {
        var t = Build(new SlideshowDefaults(), Picture(new SlideshowOverrides { FadeInSeconds = -1 }), Picture(new SlideshowOverrides { LengthSeconds = 0 }));

        Assert.Contains("Fade in cannot be negative.", t.Entries[0].Problems);
        Assert.Contains("The length must be more than 0 s.", t.Entries[1].Problems);
    }

    [Theory]
    [InlineData(MediaProbeState.Pending, SlideshowTimelineBuilder.NotAnalysed)]
    [InlineData(MediaProbeState.Stopped, SlideshowTimelineBuilder.NotAnalysed)]
    [InlineData(MediaProbeState.NotAnalysed, SlideshowTimelineBuilder.NotAnalysed)]
    [InlineData(MediaProbeState.Failed, SlideshowTimelineBuilder.Unreadable)]
    [InlineData(MediaProbeState.TimedOut, SlideshowTimelineBuilder.Unreadable)]
    public void Items_not_analysed_or_unreadable_block_and_the_starts_after_them_are_unknown(MediaProbeState state, string problem)
    {
        var t = Build(new SlideshowDefaults(), Clip(10), new SlideshowItem(@"C:\in\x.mov", state, null), Clip(4));

        Assert.Equal(problem, Assert.Single(t.Entries[1].Problems));
        Assert.Equal(10, t.Entries[1].Start);
        Assert.Null(t.Entries[2].Start);
        Assert.Null(t.TotalSeconds);
        Assert.False(t.CanExport);
    }

    [Fact]
    public void A_clip_without_duration_is_a_problem()
    {
        var item = new SlideshowItem(@"C:\in\x.mov", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Video });

        Assert.Equal(SlideshowTimelineBuilder.NoLength, Assert.Single(Build(new SlideshowDefaults(), item).Entries[0].Problems));
    }

    [Fact]
    public void An_empty_sequence_cannot_be_exported()
    {
        var t = Build(new SlideshowDefaults());

        Assert.Equal(0, t.TotalSeconds);
        Assert.False(t.CanExport);
        Assert.Equal(SlideshowTimelineBuilder.Empty, t.Blocker);
    }

    [Fact]
    public void An_audio_export_can_skip_items_without_sound_and_joins_skip_them_too()
    {
        var output = new SlideshowOutput { Kind = SlideshowOutputKind.Audio, SkipItemsWithoutAudio = true };
        var t = SlideshowTimelineBuilder.Build([Sound(3), Picture(), Clip(4, audio: false), Clip(4)], new SlideshowDefaults { CrossfadeSeconds = 1 }, output);

        Assert.Equal([false, true, true, false], t.Entries.Select(e => e.Skipped));
        Assert.Equal(1, t.Entries[0].CrossfadeAfter);
        Assert.Equal(2, t.Entries[3].Start);
        Assert.Equal(6, t.TotalSeconds);

        var none = SlideshowTimelineBuilder.Build([Picture()], new SlideshowDefaults(), output);
        Assert.Equal(SlideshowTimelineBuilder.NothingToPlay, none.Blocker);
    }

    [Fact]
    public void An_audio_export_keeps_images_and_silent_clips_as_silence_by_default()
    {
        var t = SlideshowTimelineBuilder.Build([Sound(3), Picture(), Clip(4, audio: false)], new SlideshowDefaults(), new SlideshowOutput { Kind = SlideshowOutputKind.Audio });

        Assert.Equal(12, t.TotalSeconds);
        Assert.Equal([true, false, false], t.Entries.Select(e => e.HasSound));
    }

    [Theory]
    [InlineData(HapFunction.Hap, 1922, 1080, "HAP needs width and height in multiples of 4: use 1924 x 1080.")]
    [InlineData(HapFunction.HapQ, 1920, 1081, "HAP Q needs width and height in multiples of 4: use 1920 x 1084.")]
    [InlineData(Mp4Function.H265, 1921, 1080, "MP4 (H.265) needs an even width and height: use 1922 x 1080.")]
    [InlineData("prores", 1921, 1081, "ProRes needs an even width: use 1922 x 1081.")]
    public void The_canvas_must_suit_the_codec(string function, int width, int height, string problem)
    {
        var t = SlideshowTimelineBuilder.Build([Picture()], new SlideshowDefaults(), Video with { VideoFunction = function, Width = width, Height = height });

        Assert.Equal(problem, Assert.Single(t.OutputProblems));
        Assert.Equal(problem, t.Blocker);
    }

    [Fact]
    public void ProRes_4444_takes_any_size_and_keeps_alpha()
    {
        var output = Video with { VideoFunction = "prores", CodecOptions = new ConversionOptions { ProResProfile = ProResProfile.P4444 }, Width = 1921, Height = 1081, Background = null };
        var t = SlideshowTimelineBuilder.Build([Picture()], new SlideshowDefaults(), output);

        Assert.Empty(t.OutputProblems);
        Assert.Empty(t.OutputNotes);
        Assert.True(SlideshowCodecs.KeepsAlpha(output));
    }

    [Fact]
    public void A_transparent_background_without_an_alpha_codec_is_noted_not_blocked()
    {
        var t = SlideshowTimelineBuilder.Build([Picture()], new SlideshowDefaults(), Video with { Background = null });

        Assert.Equal("HAP has no alpha: the transparent background becomes black.", Assert.Single(t.OutputNotes));
        Assert.True(t.CanExport);
    }

    [Theory]
    [InlineData(8, 1080, "The canvas must be from 16 to 16384 pixels a side.")]
    [InlineData(1920, 20000, "The canvas must be from 16 to 16384 pixels a side.")]
    public void Canvas_limits(int width, int height, string problem)
    {
        var t = SlideshowTimelineBuilder.Build([Picture()], new SlideshowDefaults(), Video with { Width = width, Height = height });

        Assert.Equal(problem, Assert.Single(t.OutputProblems));
    }

    [Fact]
    public void Unknown_codecs_and_bad_rates_block()
    {
        Assert.Equal("Unknown codec wav.", Assert.Single(SlideshowTimelineBuilder.Build([Picture()], new SlideshowDefaults(), Video with { VideoFunction = "wav" }).OutputProblems));
        Assert.Equal("The frame rate must be from 1 to 240 fps.", Assert.Single(SlideshowTimelineBuilder.Build([Picture()], new SlideshowDefaults(), Video with { Rate = new FrameRate(500, 1) }).OutputProblems));
        Assert.Equal("The sample rate must be from 8000 to 192000 Hz.",
            Assert.Single(SlideshowTimelineBuilder.Build([Sound(1)], new SlideshowDefaults(), new SlideshowOutput { Kind = SlideshowOutputKind.Audio, SampleRate = 100 }).OutputProblems));
    }

    [Fact]
    public void The_codecs_offered_are_the_video_functions_of_the_catalog()
    {
        Assert.Equal(["hap", "hap_alpha", "hap_q", "prores", "mp4", "mp4_h265"], SlideshowCodecs.All.Select(f => f.Id));
    }

    [Theory]
    [InlineData(SlideshowOutputKind.Video, SlideshowAudioFormat.Wav, "mp4_h265", ".mp4")]
    [InlineData(SlideshowOutputKind.Video, SlideshowAudioFormat.Wav, "hap", ".mov")]
    [InlineData(SlideshowOutputKind.Audio, SlideshowAudioFormat.Wav, "hap", ".wav")]
    [InlineData(SlideshowOutputKind.Audio, SlideshowAudioFormat.Mp3, "hap", ".mp3")]
    [InlineData(SlideshowOutputKind.Audio, SlideshowAudioFormat.Aac, "hap", ".m4a")]
    public void Output_extensions(SlideshowOutputKind kind, SlideshowAudioFormat format, string function, string extension)
    {
        Assert.Equal(extension, new SlideshowOutput { Kind = kind, AudioFormat = format, VideoFunction = function }.Extension);
    }

    [Fact]
    public void The_defaults_are_those_of_decision_M5e_1()
    {
        var output = new SlideshowOutput();
        Assert.Equal((SlideshowOutputKind.Video, 1920, 1080, new FrameRate(25, 1), "hap"), (output.Kind, output.Width, output.Height, output.Rate, output.VideoFunction));
        Assert.Equal((true, 48_000, SlideshowAudioFormat.Wav, 16, 320, 256), (output.EmbedAudio, output.SampleRate, output.AudioFormat, output.WavBits, output.Mp3Kbps, output.AacKbps));
        Assert.Equal(new SeekAndDecode.Core.Theme.Rgb(0, 0, 0), output.Background);

        var defaults = new SlideshowDefaults();
        Assert.Equal((5d, 0d, 0d, 0d, 0d), (defaults.ImageSeconds, defaults.FadeInSeconds, defaults.FadeOutSeconds, defaults.CrossfadeSeconds, defaults.GapSeconds));
        Assert.Equal((CanvasFill.Fit, CrossfadeShape.Dissolve, FadeTarget.Transparent), (defaults.Fill, defaults.CrossfadeShape, defaults.FadesTo));
    }

    [Fact]
    public void A_video_output_puts_lengths_and_gaps_on_the_nearest_frame_and_crossfades_on_the_frame_below()
    {
        var output = Video with { Rate = new FrameRate(25, 1) };
        var t = SlideshowTimelineBuilder.Build(
            [Clip(10.01, own: new SlideshowOverrides { GapSeconds = 0.5 }), Picture(new SlideshowOverrides { LengthSeconds = 1, CrossfadeSeconds = 0.5 }), Clip(1)], new SlideshowDefaults(), output);

        Assert.Equal(10, t.Entries[0].Length);
        Assert.Equal(0.52, t.Entries[0].GapAfter, 9);
        Assert.Equal(0.48, t.Entries[1].CrossfadeAfter, 9);
        Assert.True(t.CanExport);
    }

    [Fact]
    public void An_ntsc_rate_gives_exact_frame_times_and_an_audio_output_keeps_the_typed_times()
    {
        Assert.Equal(150 * 1001 / 30000d, SlideshowTimelineBuilder.OnFrames(5, new FrameRate(30000, 1001)));
        Assert.Equal(1 / 25d, SlideshowTimelineBuilder.OnFrames(0.001, new FrameRate(25, 1)));
        Assert.Equal(0d, SlideshowTimelineBuilder.OnFrames(0, new FrameRate(25, 1)));
        Assert.Null(SlideshowTimelineBuilder.OnFrames(null, new FrameRate(25, 1)));

        var audio = SlideshowTimelineBuilder.Build([Sound(1.013)], new SlideshowDefaults(), new SlideshowOutput { Kind = SlideshowOutputKind.Audio });
        Assert.Equal(1.013, audio.TotalSeconds);
    }
}
