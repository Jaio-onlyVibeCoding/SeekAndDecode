using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>* in a filter value stands for any characters, also none (user 2026-11-16).</summary>
public class StarPatternTests
{
    [Theory]
    [InlineData("NotchLC*", StarPart.Whole, "NotchLC", true)]
    [InlineData("NotchLC*", StarPart.Whole, "notchlc v2", true)]
    [InlineData("NotchLC*", StarPart.Whole, "HAP NotchLC", false)]
    [InlineData("*LC", StarPart.Whole, "NotchLC", true)]
    [InlineData("N*C", StarPart.Whole, "NotchLC", true)]
    [InlineData("N*C", StarPart.Whole, "NotchLCx", false)]
    [InlineData("*", StarPart.Whole, "", true)]
    [InlineData("a*b", StarPart.Start, "a-b-c", true)]
    [InlineData("a*b", StarPart.Start, "x-a-b", false)]
    [InlineData("a*b", StarPart.End, "x-a-b", true)]
    [InlineData("a*b", StarPart.End, "a-b-c", false)]
    [InlineData("a*b", StarPart.Anywhere, "x a b x", true)]
    [InlineData("a*b", StarPart.Anywhere, "b then a", false)]
    [InlineData("(1)*[2]", StarPart.Whole, "(1) and [2]", true)]
    [InlineData("(1)*[2]", StarPart.Whole, "1 and 2", false)]
    [InlineData("a.b", StarPart.Whole, "axb", false)]
    [InlineData("a.b", StarPart.Whole, "A.B", true)]
    [InlineData("a\nb*", StarPart.Whole, "a\nbc", true)]
    public void Star_stands_for_any_characters_and_everything_else_means_itself(string value, StarPart part, string text, bool expected) =>
        Assert.Equal(expected, StarPattern.Matcher(value, part)(text));

    [Fact]
    public void A_null_text_never_matches()
    {
        Assert.False(StarPattern.Matcher("*", StarPart.Whole)(null));
        Assert.False(StarPattern.Matcher("a", StarPart.Anywhere)(null));
    }

    [Fact]
    public void A_long_text_against_many_stars_answers_at_once()
    {
        var matches = StarPattern.Matcher(string.Concat(Enumerable.Repeat("a*", 40)) + "b", StarPart.Whole);
        var started = System.Diagnostics.Stopwatch.StartNew();

        Assert.False(matches(new string('a', 50_000)));
        Assert.True(started.Elapsed < TimeSpan.FromSeconds(5));
    }

    [Fact]
    public void Text_values_of_the_metadata_accept_a_star_in_filters_and_in_the_highlight_rules()
    {
        var notch = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "NotchLC" };
        var hap = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "HAP Q" };

        var isNotch = MediaCondition.Compile(MediaField.VideoCodec, FilterOperator.Is, "notch*", "", out _)!;
        Assert.True(isNotch(notch));
        Assert.False(isNotch(hap));

        var notHap = MediaCondition.Compile(MediaField.VideoCodec, FilterOperator.IsNot, "H*", "", out _)!;
        Assert.True(notHap(notch));
        Assert.False(notHap(hap));

        var containsQ = MediaCondition.Compile(MediaField.VideoCodec, FilterOperator.Contains, "A*Q", "", out _)!;
        Assert.True(containsQ(hap));
        Assert.False(MediaCondition.Compile(MediaField.VideoCodec, FilterOperator.DoesNotContain, "A*Q", "", out _)!(hap));

        var rule = MediaCondition.CompileRule(MediaField.VideoCodec, FilterOperator.Is, "*LC", "", out _)!;
        Assert.True(rule(notch));
        Assert.False(rule(hap));
    }
}
