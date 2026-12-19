using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Slideshow;

namespace SeekAndDecode.Core.Tests.Slideshow;

/// <summary>Texts and checks of the Slideshow Builder page (spec/57).</summary>
public class SlideshowPageTests
{
    [Theory]
    [InlineData(null, 25, 1, "-")]
    [InlineData(0d, 25, 1, "00:00:00:00")]
    [InlineData(83.4, 25, 1, "00:01:23:10")]
    [InlineData(3723.48, 25, 1, "01:02:03:12")]
    [InlineData(-2d, 25, 1, "00:00:00:00")]
    [InlineData(1.5, 50, 1, "00:00:01:25")]
    [InlineData(10.01, 30000, 1001, "00:00:10:00")]
    [InlineData(1.5, 24000, 1001, "00:00:01:12")]
    [InlineData(2d, 0, 1, "00:00:02:00")]
    public void Times_show_hours_minutes_seconds_and_frames_at_the_output_rate(double? seconds, int numerator, int denominator, string expected) =>
        Assert.Equal(expected, SlideshowPage.Time(seconds, new FrameRate(numerator, denominator)));

    [Fact]
    public void The_row_says_which_join_is_used_and_when_whole_frames_changed_the_typed_time()
    {
        var items = new[]
        {
            new SlideshowItem("a.png", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image, Width = 10, Height = 10 }),
            new SlideshowItem("b.png", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image, Width = 10, Height = 10 }),
        };
        var rounded = SlideshowTimelineBuilder.Build(items, new SlideshowDefaults { ImageSeconds = 2, CrossfadeSeconds = 0.5 }, new SlideshowOutput());
        Assert.Equal("Join after it: crossfade 0.48 s (dissolve).", SlideshowPage.JoinText(rounded.Entries[0]));
        Assert.Equal("Crossfade 0.48 s used (typed 0.5 s): whole frames", SlideshowPage.RoundingNote(rounded.Entries[0], 0.5, 0));
        Assert.Null(SlideshowPage.JoinText(rounded.Entries[1]));
        Assert.Null(SlideshowPage.RoundingNote(rounded.Entries[1], 0.5, 0));

        var exact = SlideshowTimelineBuilder.Build(items, new SlideshowDefaults { ImageSeconds = 2, CrossfadeSeconds = 0.4 }, new SlideshowOutput());
        Assert.Null(SlideshowPage.RoundingNote(exact.Entries[0], 0.4, 0));

        var gap = SlideshowTimelineBuilder.Build(items, new SlideshowDefaults { ImageSeconds = 2, GapSeconds = 0.51 }, new SlideshowOutput());
        Assert.Equal("Join after it: gap 0.52 s.", SlideshowPage.JoinText(gap.Entries[0]));
        Assert.Equal("Gap 0.52 s used (typed 0.51 s): whole frames", SlideshowPage.RoundingNote(gap.Entries[0], 0, 0.51));
    }

    [Fact]
    public void Kinds_follow_the_analysis()
    {
        Assert.Equal("Video", SlideshowPage.KindLabel(new SlideshowItem("a.mov", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Video })));
        Assert.Equal("Image", SlideshowPage.KindLabel(new SlideshowItem("a.png", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image })));
        Assert.Equal("Audio", SlideshowPage.KindLabel(new SlideshowItem("a.wav", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Audio })));
        Assert.Equal("Analysing...", SlideshowPage.KindLabel(new SlideshowItem("a.wav", MediaProbeState.Pending, null)));
        Assert.Equal("Unreadable", SlideshowPage.KindLabel(new SlideshowItem("a.wav", MediaProbeState.Failed, null)));
        Assert.Equal("Not analysed", SlideshowPage.KindLabel(new SlideshowItem("a.wav", MediaProbeState.NotAnalysed, null)));
    }

    [Fact]
    public void The_file_name_gets_the_extension_of_the_output_once()
    {
        var video = new SlideshowOutput();
        var mp3 = new SlideshowOutput { Kind = SlideshowOutputKind.Audio, AudioFormat = SlideshowAudioFormat.Mp3 };

        Assert.Equal("slideshow.mov", SlideshowPage.FileName(SlideshowPage.DefaultFileName, video));
        Assert.Equal("show.MOV", SlideshowPage.FileName(" show.MOV ", video));
        Assert.Equal("show.mp3", SlideshowPage.FileName("show", mp3));
        Assert.Equal("show.mp4", SlideshowPage.FileName("show", video with { VideoFunction = "mp4" }));
        Assert.Null(SlideshowPage.ValidateFileName("show"));
        Assert.Equal("Type a file name", SlideshowPage.ValidateFileName("  "));
        Assert.NotNull(SlideshowPage.ValidateFileName("a:b"));
    }

    [Fact]
    public void Canvas_presets_find_their_size_or_custom()
    {
        Assert.Equal("1920 x 1080 (Full HD)", SlideshowPage.PresetOf(1920, 1080).Label);
        Assert.True(SlideshowPage.PresetOf(1000, 500).IsCustom);
    }

    [Fact]
    public void The_summary_counts_items_and_the_total()
    {
        var items = new[]
        {
            new SlideshowItem("a.png", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image, Width = 10, Height = 10 }),
            new SlideshowItem("b.png", MediaProbeState.Done, new MediaInfo { Kind = MediaKind.Image, Width = 10, Height = 10 }),
        };
        var timeline = SlideshowTimelineBuilder.Build(items, new SlideshowDefaults { ImageSeconds = 2 }, new SlideshowOutput());

        Assert.Equal("2 items  ·  total 00:00:04:00", SlideshowPage.Summary(timeline, FrameRate.Default));
    }

    [Fact]
    public void An_output_that_is_one_of_the_items_is_refused()
    {
        string[] items = [@"D:\Media\a.png", @"D:\Media\Show.mov"];
        Assert.Equal("The output show.mov is a file of this slideshow: choose another name or folder", SlideshowPage.ReplacesAnItem(items, @"d:\media\\show.mov"));
        Assert.Null(SlideshowPage.ReplacesAnItem(items, @"D:\Shows\Show.mov"));
    }
}
