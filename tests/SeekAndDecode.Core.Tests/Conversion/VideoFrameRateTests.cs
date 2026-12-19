using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Conversion;

/// <summary>Frame rate of a video made from a video (decision R2-8): fps filter, duration kept, frames counted again.</summary>
public class VideoFrameRateTests
{
    private const string Out = @"D:\out\clip.mov.part";

    private static MediaInfo Video(double? fps = 50) => new()
    {
        Kind = MediaKind.Video,
        Width = 1920,
        Height = 1080,
        HasAlpha = false,
        FrameRate = fps,
        DurationSeconds = 10,
        DurationFrames = fps is { } f ? (long)(10 * f) : null,
    };

    private static FfmpegCommand Build(string id, MediaInfo info, string rate) =>
        ConversionCatalog.Find(id)!.Build(new CommandRequest(new ConversionSource(@"C:\in\clip.mov", info), new ConversionOptions { VideoFrameRate = rate }, Out, null));

    private static string? Filter(FfmpegCommand command)
    {
        var list = command.Arguments.ToList();
        var index = list.IndexOf("-vf");
        return index < 0 ? null : list[index + 1];
    }

    [Theory]
    [InlineData("hap_q")]
    [InlineData("prores")]
    [InlineData("mp4")]
    [InlineData("mp4_h265")]
    public void Video_targets_offer_it_and_put_the_fps_filter_first(string id)
    {
        Assert.Contains(OptionGroup.VideoFrameRate, ConversionCatalog.Find(id)!.OptionGroups);

        var command = Build(id, Video(50) with { Width = 1917 }, "25"); // odd: every target pads after the fps filter

        Assert.StartsWith("fps=25,", Filter(command), StringComparison.Ordinal);
        Assert.Equal(10, command.DurationSeconds);
        Assert.Equal(250, command.FrameCount);
        Assert.Contains("Frame rate from 50 fps to 25 fps: frames are dropped or repeated, the duration stays the same.", command.Notes);
    }

    [Fact]
    public void Ntsc_rates_are_exact_fractions_and_an_unknown_source_rate_is_said()
    {
        var command = Build("hap", Video(null), "29.97");

        Assert.Equal("fps=30000/1001", Filter(command));
        Assert.Equal(300, command.FrameCount);
        Assert.Contains(command.Notes, n => n.StartsWith("Frame rate from an unknown rate to 29.97 fps", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("")]
    [InlineData("50")]
    [InlineData("not a rate")]
    public void Same_as_source_the_same_rate_or_a_bad_value_change_nothing(string rate)
    {
        var command = Build("hap", Video(50), rate);

        Assert.Null(Filter(command));
        Assert.Equal(500, command.FrameCount);
        Assert.Empty(command.Notes);
    }

    [Fact]
    public void An_image_keeps_its_own_image_rate()
    {
        var image = new MediaInfo { Kind = MediaKind.Image, Width = 100, Height = 100, HasAlpha = false };
        var command = Build("mp4", image, "12");

        Assert.DoesNotContain(command.Arguments, a => a.StartsWith("fps=", StringComparison.Ordinal));
    }

    [Fact]
    public void The_option_is_normalised_and_saved_as_a_label()
    {
        Assert.Equal("", new ConversionOptions { VideoFrameRate = "abc" }.Normalized().VideoFrameRate);
        Assert.Equal("23.976", new ConversionOptions { VideoFrameRate = "24000/1001" }.Normalized().VideoFrameRate);
        Assert.Null(new ConversionOptions().VideoRate);
    }

    [Fact]
    public void The_tag_of_the_converted_file_says_the_new_rate()
    {
        var source = new ConversionSource(@"C:\in\clip.mov", Video(50));
        var options = new ConversionOptions { VideoFrameRate = "25" };

        Assert.Equal("HAP Q 25 fps", ConversionCatalog.Tag("hap_q", options, source));
        Assert.Equal("HAP Q", ConversionCatalog.Tag("hap_q", new ConversionOptions(), source));
        Assert.Equal("WAV", ConversionCatalog.Tag("wav", options, source));
        Assert.Equal("HAP Q", ConversionCatalog.Tag("hap_q", options, source with { Info = Video(25) }));
    }
}
