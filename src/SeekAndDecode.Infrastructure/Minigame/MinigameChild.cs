using System.Collections.Concurrent;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using SeekAndDecode.Core.Minigame;

namespace SeekAndDecode.Infrastructure.Minigame;

/// <summary>
/// The minigame process: the same exe started with <c>--minigame &lt;pipe&gt; &lt;map&gt;</c> (spec/90, decision M6-8). It has no window and touches
/// no file: it draws the game into shared memory (two frames, used in turn) and talks to the app over the pipe. It runs at a low priority,
/// draws only when the picture changes (at most 30 times a second) and while paused only wakes once a second for the heartbeat.
/// The game itself is the <see cref="IMinigameGame"/> that <see cref="MinigameFeature.Create"/> gives (the placeholder since decision M6-12).
/// </summary>
public static class MinigameChild
{
    public const string Argument = "--minigame";

    private const int ActiveWaitMs = 33;
    private const int PausedWaitMs = 1000;
    private const int HeartbeatMs = 1000;

    /// <summary>Runs the game; <paramref name="renderer"/> draws the scenes (Skia, given by the app, which owns the drawing library).</summary>
    public static int Run(IReadOnlyList<string> args, ISceneRenderer renderer)
    {
        ArgumentNullException.ThrowIfNull(args);
        ArgumentNullException.ThrowIfNull(renderer);
        var at = args.ToList().FindIndex(a => string.Equals(a, Argument, StringComparison.OrdinalIgnoreCase));
        if (at < 0 || at + 2 >= args.Count || !OperatingSystem.IsWindows())
        {
            return 2;
        }

        try
        {
            using (var self = Process.GetCurrentProcess())
            {
                self.PriorityClass = ProcessPriorityClass.BelowNormal;
            }

            using var pipe = new NamedPipeClientStream(".", args[at + 1], PipeDirection.InOut, PipeOptions.Asynchronous);
            pipe.Connect(10_000);
            using var map = MemoryMappedFile.OpenExisting(args[at + 2], MemoryMappedFileRights.ReadWrite);
            using var view = map.CreateViewAccessor(0, 2L * MinigameProtocol.FrameBytes);
            return Loop(pipe, view, renderer);
        }
#pragma warning disable CA1031 // The game process ends quietly; the app sees it stop and offers Restart
        catch (Exception)
#pragma warning restore CA1031
        {
            return 3;
        }
    }

    private static int Loop(NamedPipeClientStream pipe, MemoryMappedViewAccessor view, ISceneRenderer renderer)
    {
        using var inbox = new BlockingCollection<MinigameMessage>();
        using var stop = new CancellationTokenSource();
        var reader = Task.Run(async () =>
        {
            try
            {
                while (await MinigameWire.ReadAsync(pipe, stop.Token).ConfigureAwait(false) is { } message)
                {
                    inbox.Add(message);
                }
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or OperationCanceledException or ObjectDisposedException)
            {
                // The app closed the pipe or sent garbage: the game ends
            }
            finally
            {
                inbox.CompleteAdding();
            }
        });

        void Send(MinigameMessage message) => MinigameWire.WriteAsync(pipe, message, stop.Token).GetAwaiter().GetResult();

        var (width, height) = MinigameProtocol.Clamp(360, 660);
        byte[] pixels = [];
        IMinigameGame? session = null;
        var active = false;
        var dirty = false;
        var frame = 0;
        var clock = Stopwatch.StartNew();
        var lastBeat = -(long)HeartbeatMs;
        try
        {
            while (true)
            {
                if (inbox.TryTake(out var message, active ? ActiveWaitMs : PausedWaitMs))
                {
                    switch (message.Type)
                    {
                        case MinigameMessage.Start:
                            session = MinigameFeature.Create(message.Text, (uint)Environment.TickCount64 | 1);
                            (width, height) = MinigameProtocol.Clamp(message.Width, message.Height);
                            active = dirty = true;
                            break;
                        case MinigameMessage.Resize:
                            (width, height) = MinigameProtocol.Clamp(message.Width, message.Height);
                            dirty = true;
                            break;
                        case MinigameMessage.Pause:
                            active = false;
                            session?.SaveNow();
                            break;
                        case MinigameMessage.Resume:
                            active = dirty = session is not null;
                            break;
                        case MinigameMessage.Click when active && session is not null:
                            var (x, y) = SceneViewport.Fit(width, height).ToDesign(message.X, message.Y);
                            dirty |= session.Click(x, y);
                            break;
                        case MinigameMessage.Key when active && session is not null && message.Text is not null:
                            dirty |= session.Key(message.Text);
                            break;
                        case MinigameMessage.Hang:
                            // Only the tests send it: a game that stops answering, for the watchdog
                            Thread.Sleep(Timeout.Infinite);
                            break;
                        case MinigameMessage.Shutdown:
                            session?.SaveNow();
                            SendNews(session, Send);
                            return 0;
                    }
                }
                else if (inbox.IsAddingCompleted)
                {
                    return 0; // the app is gone
                }

                if (active && session is not null && session.Tick())
                {
                    dirty = true;
                }

                if (dirty && active && session is not null)
                {
                    dirty = false;
                    if (pixels.Length != width * height * 4)
                    {
                        pixels = new byte[width * height * 4];
                    }

                    renderer.Render(session.Render(), width, height, pixels);
                    var index = frame++ % 2;
                    view.WriteArray((long)index * MinigameProtocol.FrameBytes, pixels, 0, pixels.Length);
                    Send(new MinigameMessage { Type = MinigameMessage.Frame, X = index, Y = frame, Width = width, Height = height });
                }

                SendNews(session, Send);
                if (clock.ElapsedMilliseconds - lastBeat >= HeartbeatMs)
                {
                    lastBeat = clock.ElapsedMilliseconds;
                    Send(new MinigameMessage { Type = MinigameMessage.Heartbeat });
                }
            }
        }
        finally
        {
            stop.Cancel();
            try
            {
                reader.Wait(1000);
            }
            catch (AggregateException)
            {
                // Already handled in the reader
            }
        }
    }

    private static void SendNews(IMinigameGame? session, Action<MinigameMessage> send)
    {
        if (session?.TakeSave() is { } save)
        {
            send(new MinigameMessage { Type = MinigameMessage.Save, Text = save });
        }
    }
}
