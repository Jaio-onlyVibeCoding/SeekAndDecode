using SeekAndDecode.Core.Queue;
using static SeekAndDecode.Core.Tests.Queue.RenderQueueStateTests;

namespace SeekAndDecode.Core.Tests.Queue;

public class QueueEstimateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 9, 10, 0, 0, TimeSpan.Zero);

    [Theory]
    [InlineData(new double[] { }, new double[] { 10, 10, 10, 10 }, 1, 40)]
    [InlineData(new double[] { }, new double[] { 10, 10, 10, 10 }, 2, 20)]
    [InlineData(new double[] { }, new double[] { 10, 10, 10, 10 }, 4, 10)]
    [InlineData(new double[] { 5 }, new double[] { 10, 10 }, 2, 15)]
    [InlineData(new double[] { 30, 5 }, new double[] { 10 }, 2, 30)]
    [InlineData(new double[] { 30, 5, 1, 1 }, new double[] { 10 }, 2, 30)]
    [InlineData(new double[] { 2 }, new double[] { }, 3, 2)]
    public void Overall_time_deals_jobs_to_the_slot_that_frees_first(double[] running, double[] queued, int parallel, double expected)
    {
        Assert.Equal(expected, QueueEstimate.Overall(running, queued, parallel), 9);
    }

    [Fact]
    public void A_running_job_estimates_its_time_left_after_one_percent()
    {
        Assert.Null(QueueEstimate.RunningRemaining(0.005, TimeSpan.FromSeconds(10)));
        Assert.Null(QueueEstimate.RunningRemaining(null, TimeSpan.FromSeconds(10)));
        Assert.Equal(30, QueueEstimate.RunningRemaining(0.25, TimeSpan.FromSeconds(10))!.Value, 9);
        Assert.Equal(0, QueueEstimate.RunningRemaining(1, TimeSpan.FromSeconds(10)));
    }

    [Theory]
    [InlineData(0.2, "~1 s left")]
    [InlineData(44.1, "~45 s left")]
    [InlineData(60, "~1 min left")]
    [InlineData(719, "~12 min left")]
    [InlineData(3900, "~1 h 05 min left")]
    public void Time_left_is_rounded_up(double seconds, string text)
    {
        Assert.Equal(text, QueueEstimate.FormatLeft(seconds));
    }

    [Fact]
    public void The_summary_measures_the_work_rate_and_counts_parallel_slots()
    {
        var queue = new RenderQueueState { ParallelJobs = 2 };
        var ids = queue.Add([new FakeJob("a", 20), new FakeJob("b", 20), new FakeJob("c", 40), new FakeJob("d", 40)]);
        queue.StartNext(T0);

        // a and b are a quarter done after 5 s: 20 s of media each in 20 s, so 1 media second per second.
        queue.ReportProgress(ids[0], 0.25, 1);
        queue.ReportProgress(ids[1], 0.25, 1);
        var summary = QueueEstimate.Summarize(queue.Snapshot(), queue.RunStartId, queue.ParallelJobs, T0.AddSeconds(5));

        Assert.Equal(2, summary.Running);
        Assert.Equal(2, summary.Queued);
        Assert.Equal(10.0 / 120, summary.OverallFraction!.Value, 9);
        Assert.Equal(15 + 40, summary.SecondsLeft!.Value, 6);
        Assert.Equal("2 running, 2 queued - 8% - ~55 s left", summary.Text);
    }

    [Fact]
    public void Nothing_measured_yet_means_no_time_left()
    {
        var queue = new RenderQueueState();
        queue.Add([new FakeJob("a"), new FakeJob("b")]);
        queue.StartNext(T0);

        var summary = QueueEstimate.Summarize(queue.Snapshot(), queue.RunStartId, 1, T0.AddSeconds(1));

        Assert.Null(summary.SecondsLeft);
        Assert.Equal("1 running, 1 queued - 0%", summary.Text);
    }

    [Fact]
    public void Jobs_without_known_work_count_as_the_average_finished_job()
    {
        var queue = new RenderQueueState();
        var ids = queue.Add([new FakeJob("a.png", null), new FakeJob("b.png", null), new FakeJob("c.png", null)]);
        queue.StartNext(T0);
        queue.Complete(ids[0], JobStatus.Done, null, T0.AddSeconds(2));
        queue.StartNext(T0.AddSeconds(2));
        queue.ReportProgress(ids[1], 0.5, null);

        var summary = QueueEstimate.Summarize(queue.Snapshot(), queue.RunStartId, 1, T0.AddSeconds(3));

        Assert.Equal(1 + 2, summary.SecondsLeft!.Value, 9);
    }

    [Fact]
    public void An_idle_queue_shows_what_finished()
    {
        Assert.Equal("Empty", new QueueSummary(0, 0, 0, 0, null, null).Text);
        Assert.Equal("3 done, 1 failed", new QueueSummary(0, 0, 3, 1, 1, null).Text);
    }
}
