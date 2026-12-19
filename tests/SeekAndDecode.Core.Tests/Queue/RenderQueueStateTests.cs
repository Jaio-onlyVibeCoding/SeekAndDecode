using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.Core.Tests.Queue;

/// <summary>spec/60 "Queue ordering", "Parallel jobs", completion sound outcome: scheduler and reorder rules.</summary>
public class RenderQueueStateTests
{
    private static readonly DateTimeOffset T0 = new(2026, 11, 9, 10, 0, 0, TimeSpan.Zero);

    internal sealed record FakeJob(string Name, double? WorkSeconds = 10, string? Input = null) : IRenderJob
    {
        public JobKind Kind => JobKind.Conversion;

        public string OutputPath => @"D:\out\" + Name;

        public EquatableArray<string> InputPaths => new([Input ?? @"D:\in\" + Name]);

        public bool MayReplaceOutput => false;
    }

    private static (RenderQueueState Queue, IReadOnlyList<long> Ids) Queue(params string[] names)
    {
        var queue = new RenderQueueState();
        var ids = queue.Add(names.Select(n => new FakeJob(n)));
        return (queue, ids);
    }

    private static string Order(RenderQueueState queue) => string.Join(",", queue.Snapshot().Select(e => ((FakeJob)e.Job).Name));

    [Fact]
    public void Jobs_start_in_order_up_to_the_parallel_limit()
    {
        var (queue, _) = Queue("a", "b", "c", "d");
        queue.ParallelJobs = 2;

        var started = queue.StartNext(T0);

        Assert.Equal(["a", "b"], started.Select(e => ((FakeJob)e.Job).Name));
        Assert.Empty(queue.StartNext(T0));
        Assert.All(started, e => Assert.Equal(T0, e.StartedAt));
    }

    [Fact]
    public void The_scheduler_takes_the_next_job_of_the_current_order()
    {
        var (queue, ids) = Queue("a", "b", "c", "d");
        var a = queue.StartNext(T0).Single();

        queue.Move([ids[3]], QueueMove.Top);
        queue.Complete(a.Id, JobStatus.Done, null, T0);

        Assert.Equal("d", ((FakeJob)queue.StartNext(T0).Single().Job).Name);
        Assert.Equal("a,d,b,c", Order(queue));
    }

    [Fact]
    public void Parallel_jobs_are_1_to_4_and_a_change_affects_only_jobs_not_started()
    {
        var (queue, _) = Queue("a", "b", "c", "d", "e", "f");
        queue.ParallelJobs = 0;
        Assert.Equal(1, queue.ParallelJobs);
        queue.ParallelJobs = 9;
        Assert.Equal(4, queue.ParallelJobs);

        Assert.Equal(4, queue.StartNext(T0).Count);
        queue.ParallelJobs = 1;
        Assert.Equal(4, queue.Snapshot().Count(e => e.Status == JobStatus.Running));
        Assert.Empty(queue.StartNext(T0));
    }

    [Fact]
    public void Running_and_finished_jobs_are_locked()
    {
        var (queue, ids) = Queue("a", "b", "c");
        queue.StartNext(T0);

        Assert.False(queue.Move([ids[0]], QueueMove.Bottom));
        Assert.False(queue.Remove([ids[0]]));
        Assert.True(queue.Snapshot()[0].IsLocked);
        Assert.Equal("a,b,c", Order(queue));
    }

    [Fact]
    public void Queued_jobs_never_go_above_running_ones()
    {
        var (queue, ids) = Queue("a", "b", "c");
        queue.StartNext(T0);

        Assert.True(queue.Move([ids[2]], QueueMove.Top));
        Assert.Equal("a,c,b", Order(queue));
        Assert.True(queue.MoveTo([ids[1]], 0));
        Assert.Equal("a,b,c", Order(queue));
        Assert.False(queue.Move([ids[1]], QueueMove.Up));
    }

    [Theory]
    [InlineData(QueueMove.Up, new[] { 2, 3 }, "a,c,d,b,e")]
    [InlineData(QueueMove.Down, new[] { 1, 2 }, "a,d,b,c,e")]
    [InlineData(QueueMove.Top, new[] { 2, 4 }, "c,e,a,b,d")]
    [InlineData(QueueMove.Bottom, new[] { 0, 2 }, "b,d,e,a,c")]
    [InlineData(QueueMove.Up, new[] { 0, 2 }, "a,c,b,d,e")]
    [InlineData(QueueMove.Down, new[] { 3, 4 }, "a,b,c,d,e")]
    public void A_multi_selection_moves_together(QueueMove move, int[] selected, string expected)
    {
        var (queue, ids) = Queue("a", "b", "c", "d", "e");

        var changed = queue.Move([.. selected.Select(i => ids[i])], move);

        Assert.Equal(expected, Order(queue));
        Assert.Equal(expected != "a,b,c,d,e", changed);
    }

    [Theory]
    [InlineData(new[] { 0 }, 3, "b,c,a,d,e")]
    [InlineData(new[] { 4 }, 1, "a,e,b,c,d")]
    [InlineData(new[] { 0, 1 }, 5, "c,d,e,a,b")]
    [InlineData(new[] { 1, 3 }, 3, "a,c,b,d,e")]
    [InlineData(new[] { 2 }, 2, "a,b,c,d,e")]
    [InlineData(new[] { 2 }, 99, "a,b,d,e,c")]
    public void Drag_and_drop_inserts_before_the_marker(int[] selected, int insertIndex, string expected)
    {
        var (queue, ids) = Queue("a", "b", "c", "d", "e");

        queue.MoveTo([.. selected.Select(i => ids[i])], insertIndex);

        Assert.Equal(expected, Order(queue));
    }

    [Fact]
    public void New_jobs_are_appended_after_the_queued_jobs()
    {
        var (queue, ids) = Queue("a", "b");
        queue.StartNext(T0);
        queue.Move([ids[1]], QueueMove.Top);

        queue.Add([new FakeJob("c")]);

        Assert.Equal("a,b,c", Order(queue));
    }

    [Fact]
    public void Removing_a_queued_job_leaves_the_others()
    {
        var (queue, ids) = Queue("a", "b", "c");

        Assert.True(queue.Remove([ids[1]]));
        Assert.Equal("a,c", Order(queue));
    }

    [Fact]
    public void Cancelling_a_queued_job_locks_it_above_the_queued_ones()
    {
        var (queue, ids) = Queue("a", "b", "c");
        queue.StartNext(T0);

        Assert.False(queue.Cancel(ids[2], T0));

        Assert.Equal("a,c,b", Order(queue));
        Assert.Equal(JobStatus.Cancelled, queue.Snapshot()[1].Status);
        Assert.Equal(JobStatus.Queued, queue.Snapshot()[2].Status);
        Assert.False(queue.Snapshot()[2].IsLocked);
    }

    [Fact]
    public void Cancelling_a_running_job_asks_the_runner_and_it_ends_cancelled()
    {
        var (queue, ids) = Queue("a");
        queue.StartNext(T0);

        Assert.True(queue.Cancel(ids[0], T0));
        Assert.True(queue.Snapshot()[0].CancelRequested);
        queue.Complete(ids[0], JobStatus.Failed, "killed", T0);

        Assert.Equal(JobStatus.Cancelled, queue.Snapshot()[0].Status);
    }

    [Fact]
    public void A_queue_that_waits_for_start_runs_only_after_start_and_pause_starts_nothing_new()
    {
        var queue = new RenderQueueState { WaitsForStart = true };
        Assert.False(queue.Start());
        var ids = queue.Add([new FakeJob("a"), new FakeJob("b")]);

        Assert.Empty(queue.StartNext(T0));
        Assert.False(queue.Pause());

        Assert.True(queue.Start());
        Assert.Equal([ids[0]], queue.StartNext(T0).Select(e => e.Id));

        Assert.True(queue.Pause());
        Assert.True(queue.IsPaused);
        queue.Complete(ids[0], JobStatus.Done, null, T0);
        Assert.Empty(queue.StartNext(T0));

        // Resume; a job added while the queue runs joins it
        Assert.True(queue.Start());
        var added = queue.Add([new FakeJob("c")]);
        Assert.Equal([ids[1]], queue.StartNext(T0).Select(e => e.Id));
        queue.Complete(ids[1], JobStatus.Done, null, T0);
        Assert.Equal([added[0]], queue.StartNext(T0).Select(e => e.Id));
        queue.Complete(added[0], JobStatus.Done, null, T0);

        // Finished: the next jobs wait for Start again
        Assert.False(queue.IsStarted);
        Assert.False(queue.IsPaused);
        queue.Add([new FakeJob("d")]);
        Assert.Empty(queue.StartNext(T0));
    }

    [Fact]
    public void A_cancel_that_arrives_after_the_output_was_published_keeps_the_job_done()
    {
        var (queue, ids) = Queue("a");
        queue.StartNext(T0);

        Assert.True(queue.Cancel(ids[0], T0));
        queue.Complete(ids[0], JobStatus.Done, null, T0);

        Assert.Equal(JobStatus.Done, queue.Snapshot()[0].Status);
        Assert.Equal(QueueOutcome.Success, queue.TakeOutcome());
    }

    [Fact]
    public void Cancel_all_returns_the_running_jobs_to_stop()
    {
        var (queue, ids) = Queue("a", "b", "c");
        queue.ParallelJobs = 2;
        queue.StartNext(T0);

        var stop = queue.CancelAll(T0);

        Assert.Equal([ids[0], ids[1]], stop);
        Assert.Equal(JobStatus.Cancelled, queue.Snapshot().Single(e => e.Id == ids[2]).Status);
    }

    [Fact]
    public void The_outcome_is_success_failed_or_none_when_only_cancelled()
    {
        var (queue, ids) = Queue("a", "b");
        queue.ParallelJobs = 2;
        queue.StartNext(T0);
        queue.Complete(ids[0], JobStatus.Done, null, T0);
        Assert.Null(queue.TakeOutcome());
        queue.Complete(ids[1], JobStatus.Done, null, T0);
        Assert.Equal(QueueOutcome.Success, queue.TakeOutcome());
        Assert.Null(queue.TakeOutcome());

        var next = queue.Add([new FakeJob("c"), new FakeJob("d")]);
        queue.StartNext(T0);
        queue.Complete(next[0], JobStatus.Failed, "boom", T0);
        queue.Complete(next[1], JobStatus.Done, null, T0);
        Assert.Equal(QueueOutcome.Failed, queue.TakeOutcome());

        var cancelled = queue.Add([new FakeJob("e")]);
        queue.StartNext(T0);
        queue.CancelAll(T0);
        queue.Complete(cancelled[0], JobStatus.Failed, "killed", T0);
        Assert.Equal(QueueOutcome.None, queue.TakeOutcome());
    }

    [Fact]
    public void Paths_of_waiting_and_running_jobs_are_in_use()
    {
        var queue = new RenderQueueState();
        var ids = queue.Add([new FakeJob("a.mov", Input: @"D:\in\src.mxf")]);

        Assert.True(queue.IsInUse(@"d:\OUT\a.mov"));
        Assert.True(queue.IsInUse(@"D:\in\src.mxf"));
        Assert.False(queue.IsInUse(@"D:\out\b.mov"));

        queue.StartNext(T0);
        queue.Complete(ids[0], JobStatus.Done, null, T0);
        Assert.False(queue.IsInUse(@"D:\out\a.mov"));
    }

    [Fact]
    public void Reordering_from_other_threads_while_jobs_start_never_loses_or_duplicates_a_job()
    {
        var queue = new RenderQueueState { ParallelJobs = 4 };
        var ids = queue.Add(Enumerable.Range(0, 200).Select(i => new FakeJob("j" + i))).ToArray();
        var started = new System.Collections.Concurrent.ConcurrentBag<long>();

        Parallel.Invoke(
            () =>
            {
                for (var i = 0; i < 2000; i++)
                {
                    queue.Move([ids[i % ids.Length], ids[(i * 7) % ids.Length]], (QueueMove)(i % 4));
                    queue.MoveTo([ids[(i * 3) % ids.Length]], i % 50);
                }
            },
            () =>
            {
                while (started.Count < ids.Length)
                {
                    foreach (var e in queue.StartNext(T0))
                    {
                        started.Add(e.Id);
                        queue.Complete(e.Id, JobStatus.Done, null, T0);
                    }
                }
            });

        Assert.Equal(ids.Length, started.Distinct().Count());
        Assert.Equal(ids.Length, started.Count);
        Assert.Equal(ids.Length, queue.Snapshot().Count);
    }

    [Fact]
    public void Clear_finished_keeps_waiting_and_running_jobs()
    {
        var (queue, ids) = Queue("a", "b", "c");
        queue.StartNext(T0);
        queue.Complete(ids[0], JobStatus.Done, null, T0);
        queue.StartNext(T0);

        Assert.True(queue.ClearFinished());
        Assert.Equal("b,c", Order(queue));
    }
}
