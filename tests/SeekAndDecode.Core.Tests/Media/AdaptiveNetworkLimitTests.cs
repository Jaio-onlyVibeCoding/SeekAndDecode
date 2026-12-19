using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Media;

public class AdaptiveNetworkLimitTests
{
    private static readonly TimeSpan Fast = TimeSpan.FromMilliseconds(100);

    private static void ReportFast(AdaptiveNetworkLimit limit, int count)
    {
        for (var i = 0; i < count; i++)
        {
            limit.Report(Fast, timedOut: false);
        }
    }

    [Fact]
    public void Starts_at_2()
    {
        Assert.Equal(2, new AdaptiveNetworkLimit().Current);
    }

    [Fact]
    public void Rises_one_step_every_8_fast_answers_and_stops_at_4()
    {
        var limit = new AdaptiveNetworkLimit();

        ReportFast(limit, 7);
        Assert.Equal(2, limit.Current);
        ReportFast(limit, 1);
        Assert.Equal(3, limit.Current);
        ReportFast(limit, 8);
        Assert.Equal(4, limit.Current);
        ReportFast(limit, 100);
        Assert.Equal(4, limit.Current);
    }

    [Fact]
    public void A_slow_answer_goes_straight_back_to_2()
    {
        var limit = new AdaptiveNetworkLimit();
        ReportFast(limit, 16);

        limit.Report(AdaptiveNetworkLimit.SlowAnswer, timedOut: false);

        Assert.Equal(2, limit.Current);
    }

    [Fact]
    public void A_timeout_goes_straight_back_to_2_however_short_the_limit_was()
    {
        var limit = new AdaptiveNetworkLimit();
        ReportFast(limit, 16);

        limit.Report(TimeSpan.FromMilliseconds(100), timedOut: true);

        Assert.Equal(2, limit.Current);
    }

    [Fact]
    public void A_middling_answer_keeps_the_limit_but_starts_the_count_again()
    {
        var limit = new AdaptiveNetworkLimit();
        ReportFast(limit, 8);
        ReportFast(limit, 7);

        limit.Report(TimeSpan.FromSeconds(1), timedOut: false);
        Assert.Equal(3, limit.Current);

        ReportFast(limit, 7);
        Assert.Equal(3, limit.Current);
        ReportFast(limit, 1);
        Assert.Equal(4, limit.Current);
    }

    [Fact]
    public void After_a_fall_it_has_to_earn_each_step_again()
    {
        var limit = new AdaptiveNetworkLimit();
        ReportFast(limit, 7);
        limit.Report(TimeSpan.FromSeconds(5), timedOut: false);

        ReportFast(limit, 7);

        Assert.Equal(2, limit.Current);
    }
}
