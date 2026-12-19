using System.ComponentModel;
using System.Diagnostics;
using System.IO.MemoryMappedFiles;
using System.IO.Pipes;
using System.Threading.Channels;
using SeekAndDecode.Core.Minigame;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Infrastructure.Minigame;

/// <summary>The app side of the minigame (spec/90): the panel only knows this interface, so tests use a fake.</summary>
public interface IMinigameHost : IDisposable
{
    /// <summary>A message from the game; raised on a background thread.</summary>
    event EventHandler<MinigameMessage>? Received;

    /// <summary>The game stopped by itself (crash, no heartbeat, closed); raised once per start, on a background thread.</summary>
    event EventHandler<string>? Stopped;

    bool IsRunning { get; }

    /// <summary>Starts the game process and sends it <paramref name="start"/>; false when it could not start.</summary>
    Task<bool> StartAsync(MinigameMessage start, CancellationToken cancellation);

    void Send(MinigameMessage message);

    /// <summary>Copies frame 0 or 1 (BGRA rows of <paramref name="width"/> pixels, the size the Frame message gave); false when not running.</summary>
    bool CopyFrame(int index, int width, int height, byte[] target);

    /// <summary>Ends the game process (asked by the app: no <see cref="Stopped"/> event).</summary>
    void Shutdown();
}

/// <summary>
/// Runs the minigame as a child process of the same exe (decision M6-8): any hang, crash or memory problem stays in that process.
/// A watchdog ends it when no heartbeat came for <see cref="Timeout"/>; it is in the kill-on-close job, so it never outlives the app.
/// </summary>
public sealed class ChildProcessMinigameHost(string exePath) : IMinigameHost
{
    private readonly Lock _gate = new();
    private Process? _process;
    private NamedPipeServerStream? _pipe;
    private MemoryMappedFile? _map;
    private MemoryMappedViewAccessor? _view;
    private CancellationTokenSource? _run;
    private Channel<MinigameMessage>? _outbox;
    private Timer? _watchdog;
    private long _lastHeartbeat;
    private int _generation;

    public event EventHandler<MinigameMessage>? Received;

    public event EventHandler<string>? Stopped;

    /// <summary>Where the exe named as the minigame is made (<see cref="MinigameExe"/>); null = run the app exe itself.</summary>
    public string? NamedExeFolder { get; init; }

    /// <summary>
    /// How long without a heartbeat before the game is ended (spec/90: 15 seconds). Not shorter: at BelowNormal priority the game gets no CPU for
    /// some seconds while conversions use every core, and a game that is only slowed down must not be ended.
    /// </summary>
    public TimeSpan Timeout { get; init; } = TimeSpan.FromSeconds(15);

    /// <summary>The game process, for diagnostics and tests; null when not running.</summary>
    public int? ProcessId
    {
        get
        {
            lock (_gate)
            {
                return _process?.Id;
            }
        }
    }

    public bool IsRunning
    {
        get
        {
            lock (_gate)
            {
                return _process is not null;
            }
        }
    }

    public async Task<bool> StartAsync(MinigameMessage start, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(start);
        Shutdown();
        var path = exePath;
        if (NamedExeFolder is { } folder)
        {
            // The first time it may copy the exe: never on the UI thread
            path = await Task.Run(() => MinigameExe.Prepare(exePath, folder), cancellation).ConfigureAwait(false);
        }

        var id = Guid.NewGuid().ToString("N");
        var pipe = new NamedPipeServerStream($"SeekAndDecode-minigame-{id}", PipeDirection.InOut, 1, PipeTransmissionMode.Byte, PipeOptions.Asynchronous);
        MemoryMappedFile? map = null;
        Process? process = null;
        try
        {
            map = MemoryMappedFile.CreateNew($"SeekAndDecode-minigame-{id}", 2L * MinigameProtocol.FrameBytes);
            process = Process.Start(new ProcessStartInfo(path)
            {
                ArgumentList = { MinigameChild.Argument, $"SeekAndDecode-minigame-{id}", $"SeekAndDecode-minigame-{id}" },
                UseShellExecute = false,
                CreateNoWindow = true,
            }) ?? throw new InvalidOperationException("The minigame process did not start.");
            ProcessRunner.ChildProcesses?.TryAdd(process);

            using (var wait = CancellationTokenSource.CreateLinkedTokenSource(cancellation))
            {
                wait.CancelAfter(TimeSpan.FromSeconds(15));
                await pipe.WaitForConnectionAsync(wait.Token).ConfigureAwait(false);
            }

            await MinigameWire.WriteAsync(pipe, start, cancellation).ConfigureAwait(false);
        }
        catch (Exception ex) when (ex is IOException or OperationCanceledException or InvalidOperationException or Win32Exception or UnauthorizedAccessException)
        {
            Kill(process);
            process?.Dispose();
            map?.Dispose();
            await pipe.DisposeAsync().ConfigureAwait(false);
            return false;
        }

        int generation;
        var run = new CancellationTokenSource();
        var token = run.Token;
        var outbox = Channel.CreateUnbounded<MinigameMessage>(new UnboundedChannelOptions { SingleReader = true });
        lock (_gate)
        {
            generation = ++_generation;
            _process = process;
            _pipe = pipe;
            _map = map;
            _view = map.CreateViewAccessor(0, 2L * MinigameProtocol.FrameBytes, MemoryMappedFileAccess.Read);
            _run = run;
            _outbox = outbox;
            _lastHeartbeat = Environment.TickCount64;
            _watchdog = new Timer(_ => Watch(generation), null, TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(1));
        }

        process.EnableRaisingEvents = true;
        process.Exited += (_, _) => Fail(generation, "The minigame closed.");
        _ = ReadAsync(pipe, generation, token);
        _ = WriteAsync(pipe, outbox.Reader, generation, token);
        return true;
    }

    /// <summary>Queues a message; one writer per run sends them in order, so two clicks never mix on the pipe.</summary>
    public void Send(MinigameMessage message)
    {
        lock (_gate)
        {
            _outbox?.Writer.TryWrite(message);
        }
    }

    private async Task WriteAsync(NamedPipeServerStream pipe, ChannelReader<MinigameMessage> outbox, int generation, CancellationToken token)
    {
        try
        {
            await foreach (var message in outbox.ReadAllAsync(token).ConfigureAwait(false))
            {
                await MinigameWire.WriteAsync(pipe, message, token).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // Stopped by the app
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            Fail(generation, "The minigame stopped answering.");
        }
    }

    public bool CopyFrame(int index, int width, int height, byte[] target)
    {
        ArgumentNullException.ThrowIfNull(target);
        lock (_gate)
        {
            if (_view is null || index is < 0 or > 1 || width is < 1 or > MinigameProtocol.MaxWidth || height is < 1 or > MinigameProtocol.MaxHeight
                || target.Length < width * height * 4)
            {
                return false;
            }

            try
            {
                _view.ReadArray((long)index * MinigameProtocol.FrameBytes, target, 0, width * height * 4);
                return true;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException)
            {
                return false;
            }
        }
    }

    public void Shutdown() => Close(_generation, null);

    public void Dispose() => Shutdown();

    private async Task ReadAsync(NamedPipeServerStream pipe, int generation, CancellationToken token)
    {
        try
        {
            while (await MinigameWire.ReadAsync(pipe, token).ConfigureAwait(false) is { } message)
            {
                if (message.Type == MinigameMessage.Heartbeat)
                {
                    Interlocked.Exchange(ref _lastHeartbeat, Environment.TickCount64);
                }

                Received?.Invoke(this, message);
            }

            Fail(generation, "The minigame closed.");
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ObjectDisposedException)
        {
            Fail(generation, "The minigame sent something wrong.");
        }
        catch (OperationCanceledException)
        {
            // Stopped by the app
        }
    }

    private void Watch(int generation)
    {
        if (Environment.TickCount64 - Interlocked.Read(ref _lastHeartbeat) > Timeout.TotalMilliseconds)
        {
            Fail(generation, "The minigame stopped answering.");
        }
    }

    private void Fail(int generation, string reason) => Close(generation, reason);

    /// <summary>Ends the run <paramref name="generation"/> once; with a reason the app is told it stopped by itself.</summary>
    private void Close(int generation, string? reason)
    {
        Process? process;
        lock (_gate)
        {
            if (generation != _generation || _process is null)
            {
                return;
            }

            process = _process;
            _process = null;
            _watchdog?.Dispose();
            _watchdog = null;
            _run?.Cancel();
            _run?.Dispose();
            _run = null;
            _outbox?.Writer.TryComplete();
            _outbox = null;
            _pipe?.Dispose();
            _pipe = null;
            _view?.Dispose();
            _view = null;
            _map?.Dispose();
            _map = null;
        }

        Kill(process);
        process.Dispose();
        if (reason is not null)
        {
            Stopped?.Invoke(this, reason);
        }
    }

    private static void Kill(Process? process)
    {
        try
        {
            if (process is { HasExited: false })
            {
                process.Kill(entireProcessTree: true);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already gone
        }
    }
}
