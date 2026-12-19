using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Media;

/// <summary>User 2026-11-05: the duration reads as hours, minutes and seconds; filters and rules take the same form.</summary>
public class DurationValueTests
{
    private static MediaInfo Clip(double seconds) => new() { Kind = MediaKind.Video, DurationSeconds = seconds };

    private static bool Test(FilterOperator op, string value, double seconds, string? value2 = null)
    {
        var test = MediaCondition.Compile(MediaField.DurationSeconds, op, value, value2, out var error);
        Assert.Null(error);
        return test!(Clip(seconds));
    }

    [Theory]
    [InlineData(271.16, "00:04:31")]
    [InlineData(3725, "01:02:05")]
    [InlineData(59.5, "00:01:00")]
    [InlineData(0.2, "00:00:00")]
    [InlineData(360000, "100:00:00")]
    public void The_value_shows_hours_minutes_and_seconds(double seconds, string expected) =>
        Assert.Equal(expected, MediaValues.Read(Clip(seconds), MediaField.DurationSeconds).Text);

    [Fact]
    public void The_exact_seconds_stay_in_the_tooltip_and_in_the_number()
    {
        var value = MediaValues.Read(Clip(271.16), MediaField.DurationSeconds);

        Assert.Equal("271.160 seconds", value.Tip);
        Assert.Equal(271.16, value.Number);
    }

    [Theory]
    [InlineData(1284793694, "1285 Mb/s")]
    [InlineData(245410000, "245.41 Mb/s")]
    [InlineData(800000, "800 kb/s")]
    public void A_bitrate_stays_short_enough_for_its_column(long bits, string expected) =>
        Assert.Equal(expected, MediaValues.Read(new MediaInfo { Kind = MediaKind.Video, Bitrate = bits }, MediaField.Bitrate).Text);

    [Fact]
    public void The_field_is_called_duration() => Assert.Equal("Duration", MediaValues.DisplayName(MediaField.DurationSeconds));

    [Theory]
    [InlineData("00:04:31")]
    [InlineData("4:31")]
    [InlineData("271")]
    [InlineData("271.16")]
    public void Is_accepts_the_time_as_shown_or_the_seconds(string typed) =>
        Assert.True(Test(FilterOperator.Is, typed, 271.16));

    [Fact]
    public void A_time_one_second_away_does_not_match() => Assert.False(Test(FilterOperator.Is, "00:04:33", 271.16));

    [Fact]
    public void At_least_at_most_and_between_take_times()
    {
        Assert.True(Test(FilterOperator.AtLeast, "00:04:00", 271.16));
        Assert.False(Test(FilterOperator.AtLeast, "01:00:00", 271.16));
        Assert.True(Test(FilterOperator.AtMost, "00:04:31", 271.16));
        Assert.True(Test(FilterOperator.Between, "00:04:00", 271.16, "00:05:00"));
    }

    [Theory]
    [InlineData("1:99")]
    [InlineData("1:2:3:4")]
    [InlineData("abc")]
    [InlineData("1::2")]
    [InlineData(":30")]
    public void A_wrong_time_gives_an_error(string typed)
    {
        Assert.Null(MediaCondition.Compile(MediaField.DurationSeconds, FilterOperator.Is, typed, null, out var error));
        Assert.Contains("00:04:31", error, StringComparison.Ordinal);
    }
}
