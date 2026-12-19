using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Media;

/// <summary>User 2026-11-05, after comparing with MediaInfo: exact aspect ratio with the standard in the tooltip; NotchLC alpha is not known.</summary>
public class AspectAndAlphaTests
{
    private static readonly MediaInfo Notch = new()
    {
        Kind = MediaKind.Video,
        VideoCodec = "NotchLC",
        PixelFormatFromDecoderOnly = true,
        BitDepth = 12,
    };

    private static MediaList NotchList()
    {
        var list = new MediaList();
        list.Add(@"D:M", [new FoundFile(@"D:\M\n.mov", 10, MediaKind.Video)]);
        list.SetProbeResult(@"D:\M\n.mov", new MediaParseResult(Notch, null));
        return list;
    }

    [Theory]
    [InlineData("14:9", "1.556:1, nearest standard 16:10")]
    [InlineData("16:9", "1.778:1")]
    [InlineData("256:135", "1.896:1, nearest standard 1.9:1")]
    [InlineData("9:16", "0.563:1")]
    [InlineData("10:1", "10.000:1")]
    [InlineData("", "")]
    [InlineData("0:1", "")]
    [InlineData("abc", "")]
    public void The_tooltip_gives_the_decimal_and_a_close_standard(string aspect, string expected) =>
        Assert.Equal(expected, MediaValues.AspectTip(aspect));

    [Fact]
    public void A_portrait_shape_names_the_standard_the_same_way_round() =>
        Assert.Equal("0.643:1, nearest standard 10:16", MediaValues.AspectTip("9:14"));

    [Fact]
    public void The_column_keeps_the_exact_ratio()
    {
        var value = MediaValues.Read(new MediaInfo { Kind = MediaKind.Video, AspectRatio = "14:9" }, MediaField.AspectRatio);

        Assert.Equal("14:9", value.Text);
        Assert.Equal("1.556:1, nearest standard 16:10", value.Tip);
    }

    [Fact]
    public void Notchlc_alpha_is_a_question_mark_with_its_reason_and_no_flag()
    {
        var value = MediaValues.Read(Notch, MediaField.AlphaChannel);

        Assert.Equal("?", value.Text);
        Assert.Null(value.Flag);
        Assert.Contains("Not known from the metadata", value.Tip, StringComparison.Ordinal);
    }

    [Fact]
    public void Notchlc_bit_depth_stays_with_a_note_and_other_codecs_have_none()
    {
        var value = MediaValues.Read(Notch, MediaField.BitDepth);
        Assert.Equal("12", value.Text);
        Assert.Contains("decoder", value.Tip, StringComparison.Ordinal);

        var other = MediaValues.Read(new MediaInfo { Kind = MediaKind.Video, VideoCodec = "ProRes 4444", BitDepth = 12, HasAlpha = true }, MediaField.BitDepth);
        Assert.Equal("", other.Tip);
    }

    [Fact]
    public void A_file_without_a_picture_still_has_no_alpha_rather_than_an_unknown_one() =>
        Assert.True(MediaValues.Read(new MediaInfo { Kind = MediaKind.Audio }, MediaField.AlphaChannel).IsEmpty);

    [Theory]
    [InlineData(FilterOperator.Yes)]
    [InlineData(FilterOperator.No)]
    public void Neither_yes_nor_no_matches_in_a_rule(FilterOperator op)
    {
        var test = MediaCondition.Compile(MediaField.AlphaChannel, op, "", null, out _);
        Assert.False(test!(Notch));
    }

    [Theory]
    [InlineData(FilterOperator.Yes, false)]
    [InlineData(FilterOperator.No, false)]
    [InlineData(FilterOperator.Yes, true)]
    [InlineData(FilterOperator.No, true)]
    public void A_filter_leaves_the_answer_open_also_when_inverted(FilterOperator op, bool invert)
    {
        var filter = new ListFilter { Conditions = new([new FilterCondition(FilterField.AlphaChannel, op)]), Invert = invert };

        Assert.Equal(FilterOutcome.Unknown, CompiledFilter.Compile(filter, null).Evaluate(NotchList().FindFile(@"D:\M\n.mov")!));
    }

    [Fact]
    public void An_any_condition_that_passes_still_settles_the_answer()
    {
        var filter = new ListFilter
        {
            Match = FilterMatch.Any,
            Conditions = new([new FilterCondition(FilterField.AlphaChannel, FilterOperator.Yes), new FilterCondition(FilterField.VideoCodec, FilterOperator.Is, "NotchLC")]),
        };

        Assert.Equal(FilterOutcome.Match, CompiledFilter.Compile(filter, null).Evaluate(NotchList().FindFile(@"D:\M\n.mov")!));
    }
}
