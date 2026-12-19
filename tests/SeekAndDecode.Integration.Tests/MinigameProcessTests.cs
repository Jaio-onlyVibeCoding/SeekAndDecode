using System.Collections.Concurrent;
using System.Diagnostics;
using SeekAndDecode.Core.Minigame;
using SeekAndDecode.Infrastructure.Minigame;

namespace SeekAndDecode.Integration.Tests;

/// <summary>The real minigame process (spec/90, decision M6-8): the app exe started with --minigame.</summary>
public sealed class MinigameProcessTests : IDisposable
{
    private ChildProcessMinigameHost _host;
    private readonly ConcurrentQueue<MinigameMessage> _messages = new();
    private readonly TaskCompletionSource<string> _stopped = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public MinigameProcessTests()
    {
        Assert.True(File.Exists(TestEnvironment.AppExe), $"Build the solution first: {TestEnvironment.AppExe}");
        _host = Create(null); // the real watchdog: a shorter one ends a child only slowed down by the conversions of the other tests
    }

    private ChildProcessMinigameHost Create(TimeSpan? timeout)
    {
        var host = timeout is { } t ? new ChildProcessMinigameHost(TestEnvironment.AppExe) { Timeout = t } : new ChildProcessMinigameHost(TestEnvironment.AppExe);
        host.Received += (_, m) => _messages.Enqueue(m);
        host.Stopped += (_, reason) => _stopped.TrySetResult(reason);
        return host;
    }

    public void Dispose() => _host.Dispose();

    private async Task<MinigameMessage> WaitFor(string type, Func<MinigameMessage, bool>? match = null, int seconds = 15)
    {
        var watch = Stopwatch.StartNew();
        var seen = new List<string>();
        while (watch.Elapsed < TimeSpan.FromSeconds(seconds))
        {
            while (_messages.TryDequeue(out var message))
            {
                seen.Add(message.Type);
                if (message.Type == type && (match is null || match(message)))
                {
                    return message;
                }
            }

            await Task.Delay(20, TestContext.Current.CancellationToken);
        }

        throw new TimeoutException($"No {type} message from the minigame. Seen: {string.Join(",", seen.Distinct().Select(t => $"{t} x{seen.Count(s => s == t)}"))}; "
            + $"stopped: {(_stopped.Task.IsCompleted ? _stopped.Task.Result : "no")}; running: {_host.IsRunning}.");
    }

    private async Task<MinigameMessage> Started()
    {
        // 360 x 660 pixels: one pixel per design unit, so the clicks below can use the design boxes
        Assert.True(await _host.StartAsync(
            new MinigameMessage { Type = MinigameMessage.Start, Width = (int)MinigameScene.Width, Height = (int)MinigameScene.Height },
            TestContext.Current.CancellationToken));
        Assert.True(_host.IsRunning);
        return await WaitFor(MinigameMessage.Frame);
    }

    private byte[] Frame(MinigameMessage frame)
    {
        var pixels = new byte[frame.Width * frame.Height * 4];
        Assert.True(_host.CopyFrame(frame.X, frame.Width, frame.Height, pixels));
        return pixels;
    }

    [Fact]
    public async Task The_game_draws_its_screen_at_the_size_asked_and_beats()
    {
        var first = await Started();
        await WaitFor(MinigameMessage.Heartbeat);

        // The placeholder (decision M6-12) is drawn at the size asked: its gold title (BGRA bytes of 0xFFFFC93C)
        Assert.Equal((360, 660), (first.Width, first.Height));
        var title = Frame(first);
        Assert.Contains(Enumerable.Range(0, title.Length / 4), i => title[i * 4] == 0x3C && title[(i * 4) + 1] == 0xC9 && title[(i * 4) + 2] == 0xFF);

        // A larger panel: the game draws again at the new size (Skia in the game process, smooth text)
        _host.Send(new MinigameMessage { Type = MinigameMessage.Resize, Width = 720, Height = 1400 });
        var large = await WaitFor(MinigameMessage.Frame, f => f.Width == 720);
        Assert.Equal(1400, large.Height);
        var pixels = Frame(large);
        Assert.True(Enumerable.Range(0, pixels.Length / 4).Select(i => (pixels[i * 4], pixels[(i * 4) + 1], pixels[(i * 4) + 2])).Distinct().Count() > 20);

        using var child = Process.GetProcessById(_host.ProcessId!.Value);
        Assert.Equal(ProcessPriorityClass.BelowNormal, child.PriorityClass);
    }

    [Fact]
    public async Task A_paused_game_only_beats()
    {
        await Started();
        _host.Send(new MinigameMessage { Type = MinigameMessage.Pause });
        _host.Send(new MinigameMessage { Type = MinigameMessage.Resize, Width = 400, Height = 700 }); // remembered, not drawn while paused
        await Task.Delay(400, TestContext.Current.CancellationToken);
        _messages.Clear();
        await WaitFor(MinigameMessage.Heartbeat, seconds: 10); // a beat a second, later on a busy machine
        Assert.DoesNotContain(_messages, m => m.Type == MinigameMessage.Frame);
    }

    [Fact]
    public async Task A_game_that_hangs_is_ended_by_the_watchdog()
    {
        _host.Dispose();
        _host = Create(TimeSpan.FromSeconds(3)); // short, so the test is quick; ended early by a slow machine it still stops "answering"
        await Started();
        var id = _host.ProcessId!.Value;
        _host.Send(new MinigameMessage { Type = MinigameMessage.Hang });

        var reason = await _stopped.Task.WaitAsync(TimeSpan.FromSeconds(20), TestContext.Current.CancellationToken);
        Assert.Contains("answering", reason, StringComparison.Ordinal);
        Assert.False(_host.IsRunning);
        Assert.Throws<ArgumentException>(() => Process.GetProcessById(id)); // killed
    }

    [Fact]
    public async Task A_game_that_crashes_is_reported_and_can_start_again()
    {
        await Started();
        using (var child = Process.GetProcessById(_host.ProcessId!.Value))
        {
            child.Kill();
        }

        await _stopped.Task.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.False(_host.IsRunning);

        _messages.Clear();
        await Started(); // Restart
    }

    [Fact]
    public async Task Shutdown_by_the_app_ends_the_process_without_a_stopped_event()
    {
        await Started();
        using var child = Process.GetProcessById(_host.ProcessId!.Value);
        _host.Shutdown();
        Assert.True(child.WaitForExit(5000));
        Assert.False(_stopped.Task.IsCompleted);
    }
}
