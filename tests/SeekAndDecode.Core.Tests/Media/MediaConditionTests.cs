using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Media;

public class MediaConditionTests
{
    private static readonly MediaInfo Video = new()
    {
        Kind = MediaKind.Video,
        VideoCodec = "HAP Q",
        Width = 1920,
        Height = 1080,
        FrameRate = 30000 / 1001d,
        Bitrate = 8_000_000,
        HasAlpha = false,
        IsInterlaced = null,
        DurationSeconds = 12.5,
    };

    private static readonly MediaInfo Audio = new() { Kind = MediaKind.Audio, AudioCodec = "AAC", HasAudio = true, SampleRate = 48000, AudioChannels = 2 };

    private static bool Test(MediaInfo info, MediaField field, FilterOperator op, string value = "", string value2 = "")
    {
        var test = MediaCondition.Compile(field, op, value, value2, out var error);
        Assert.Null(error);
        Assert.NotNull(test);
        return test(info);
    }

    [Theory]
    [InlineData(FilterOperator.Is, "HAP Q", true)]
    [InlineData(FilterOperator.Is, "hap q", true)]
    [InlineData(FilterOperator.Is, "HAP", false)]
    [InlineData(FilterOperator.IsNot, "HAP", true)]
    [InlineData(FilterOperator.IsNot, "HAP Q", false)]
    [InlineData(FilterOperator.Contains, "hap", true)]
    [InlineData(FilterOperator.DoesNotContain, "hap", false)]
    public void Text_operators(FilterOperator op, string value, bool expected) =>
        Assert.Equal(expected, Test(Video, MediaField.VideoCodec, op, value));

    [Theory]
    [InlineData("1920x1080")]
    [InlineData("1920 x 1080")]
    [InlineData("1920X1080")]
    public void Resolution_ignores_spaces_and_case(string value) =>
        Assert.True(Test(Video, MediaField.Resolution, FilterOperator.Is, value));

    [Theory]
    [InlineData(FilterOperator.Is, "29.97", true)]
    [InlineData(FilterOperator.Is, "30", false)]
    [InlineData(FilterOperator.AtMost, "29.97", true)]
    [InlineData(FilterOperator.AtLeast, "29.97", true)]
    [InlineData(FilterOperator.AtLeast, "30", false)]
    public void Frame_rate_compares_with_tolerance(FilterOperator op, string value, bool expected) =>
        Assert.Equal(expected, Test(Video, MediaField.FrameRate, op, value));

    [Fact]
    public void Between_accepts_the_limits_in_any_order()
    {
        Assert.True(Test(Video, MediaField.Width, FilterOperator.Between, "1280", "3840"));
        Assert.True(Test(Video, MediaField.Width, FilterOperator.Between, "3840", "1280"));
        Assert.False(Test(Video, MediaField.Width, FilterOperator.Between, "3841", "7680"));
    }

    [Theory]
    [InlineData("8 Mb/s", true)]
    [InlineData("8000 kb/s", true)]
    [InlineData("8000000", true)]
    [InlineData("9M", false)]
    public void Numbers_accept_units(string value, bool expected) =>
        Assert.Equal(expected, Test(Video, MediaField.Bitrate, FilterOperator.AtLeast, value));

    [Fact]
    public void Text_that_is_not_a_number_is_an_error_not_a_match()
    {
        var test = MediaCondition.Compile(MediaField.Width, FilterOperator.AtLeast, "wide", "", out var error);
        Assert.Null(test);
        Assert.Contains("wide", error, StringComparison.Ordinal);
    }

    [Fact]
    public void Empty_value_does_nothing()
    {
        Assert.Null(MediaCondition.Compile(MediaField.Width, FilterOperator.AtLeast, " ", "", out var error));
        Assert.Null(error);
        Assert.Null(MediaCondition.Compile(MediaField.VideoCodec, FilterOperator.Is, "", "", out error));
        Assert.Null(error);
        Assert.Null(MediaCondition.Compile(MediaField.Width, FilterOperator.Between, "1", "", out error));
        Assert.Null(error);
    }

    [Fact]
    public void Yes_no_values()
    {
        Assert.True(Test(Video, MediaField.AlphaChannel, FilterOperator.No));
        Assert.False(Test(Video, MediaField.AlphaChannel, FilterOperator.Yes));
        Assert.True(Test(Audio, MediaField.HasAudio, FilterOperator.Yes));
        Assert.False(Test(Video, MediaField.HasAudio, FilterOperator.Yes));
    }

    [Fact]
    public void An_empty_value_passes_only_negative_text_operators()
    {
        // Audio file: no video codec, no alpha, no frame rate
        Assert.True(Test(Audio, MediaField.VideoCodec, FilterOperator.IsNot, "HAP"));
        Assert.True(Test(Audio, MediaField.VideoCodec, FilterOperator.DoesNotContain, "HAP"));
        Assert.False(Test(Audio, MediaField.VideoCodec, FilterOperator.Is, "HAP"));
        Assert.False(Test(Audio, MediaField.FrameRate, FilterOperator.AtLeast, "0"));
        Assert.False(Test(Audio, MediaField.AlphaChannel, FilterOperator.Yes));
        Assert.False(Test(Audio, MediaField.AlphaChannel, FilterOperator.No));

        // Unknown field order: neither yes nor no
        Assert.False(Test(Video, MediaField.Interlaced, FilterOperator.Yes));
        Assert.False(Test(Video, MediaField.Interlaced, FilterOperator.No));
    }

    [Fact]
    public void An_operator_that_does_not_suit_the_field_falls_back_to_its_default()
    {
        Assert.True(Test(Video, MediaField.Width, FilterOperator.Contains, "1000"));
        Assert.False(Test(Video, MediaField.AlphaChannel, FilterOperator.Is)); // default "Yes", and this video has no alpha
    }

    [Fact]
    public void Every_field_offers_operators_and_a_name()
    {
        foreach (var field in Enum.GetValues<MediaField>())
        {
            Assert.NotEmpty(MediaCondition.OperatorsFor(field));
            Assert.NotEqual(field.ToString(), MediaValues.DisplayName(field) + "?");
        }
    }
}
