using System.Runtime.InteropServices;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Sound;

/// <summary>
/// The Cutter's sound while an arrow key is held (decision M5f-9, spec/59): the one in-app sound of the app. Never throws: a problem is
/// logged and the sound simply does not play.
/// </summary>
public interface IAudioScrubber
{
    /// <summary>
    /// Plays <paramref name="track"/> from <paramref name="fromSeconds"/> (seconds ffmpeg counts from) forwards (+1) or backwards (-1, reversed),
    /// until <see cref="StopSound"/> or the end of the file. <paramref name="played"/> gets the seconds heard so far, on a worker thread.
    /// </summary>
    void Start(string path, int track, double fromSeconds, int direction, Action<double> played);

    /// <summary>Stops the sound at once (the key was released, the file closed).</summary>
    void StopSound();
}

/// <summary>ffmpeg decodes 16-bit stereo PCM; winmm's waveOut plays it on the default device (no new dependency).</summary>
public sealed class WinmmAudioScrubber : IAudioScrubber, IDisposable
{
    /// <summary>Seconds in one waveOut buffer; a few are queued so the sound never runs dry.</summary>
    private const double BufferSeconds = 0.05;
    private const int QueuedBuffers = 4;

    private readonly Func<CancellationToken, Task<ToolPaths?>> _tools;
    private readonly IAppLog _log;
    private readonly Lock _gate = new();
    private CancellationTokenSource? _cancel;
    private Task _running = Task.CompletedTask;

    public WinmmAudioScrubber(Func<CancellationToken, Task<ToolPaths?>> tools, IAppLog log)
    {
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    public void Start(string path, int track, double fromSeconds, int direction, Action<double> played)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(played);
        StopSound();
        lock (_gate)
        {
            var cancel = _cancel = new CancellationTokenSource();
            _running = Task.Run(() => RunAsync(path, track, fromSeconds, direction, played, cancel.Token));
        }
    }

    public void StopSound()
    {
        lock (_gate)
        {
            _cancel?.Cancel();
            _cancel?.Dispose();
            _cancel = null;
        }
    }

    public void Dispose() => StopSound();

    private async Task RunAsync(string path, int track, double from, int direction, Action<double> played, CancellationToken cancellationToken)
    {
        try
        {
            if (await _tools(cancellationToken).ConfigureAwait(false) is not { } tools)
            {
                _log.Warn("Cutter sound: ffmpeg is not available");
                return;
            }

            using var output = WaveOut.Open(ScrubCommand.SampleRate, ScrubCommand.Channels);
            if (output is null)
            {
                _log.Warn("Cutter sound: no sound device could be opened");
                return;
            }

            if (direction >= 0)
            {
                await PlayForwardAsync(tools.Ffmpeg, path, track, from, output, played, cancellationToken).ConfigureAwait(false);
            }
            else
            {
                await PlayBackwardAsync(tools.Ffmpeg, path, track, from, output, played, cancellationToken).ConfigureAwait(false);
            }
        }
        catch (OperationCanceledException)
        {
            // The key was released.
        }
        catch (Exception ex)
        {
            _log.Warn("Cutter sound: playing failed", ex);
        }
    }

    private static async Task PlayForwardAsync(string ffmpeg, string path, int track, double from, WaveOut output, Action<double> played, CancellationToken cancellationToken)
    {
        using var process = StreamingProcess.TryStart(ffmpeg, ScrubCommand.Arguments(path, track, from), null, out _);
        if (process is null)
        {
            return;
        }

        var size = BufferBytes();
        while (!cancellationToken.IsCancellationRequested)
        {
            var buffer = new byte[size];
            var filled = await ReadFullAsync(process.Output, buffer, cancellationToken).ConfigureAwait(false);
            if (filled <= 0)
            {
                break;
            }

            await output.WriteAsync(buffer.AsMemory(0, filled - (filled % ScrubCommand.BytesPerFrame)), QueuedBuffers, cancellationToken).ConfigureAwait(false);
            played(output.PlayedSeconds);
        }

        await output.DrainAsync(s => played(s), cancellationToken).ConfigureAwait(false);
    }

    private static async Task PlayBackwardAsync(string ffmpeg, string path, int track, double from, WaveOut output, Action<double> played, CancellationToken cancellationToken)
    {
        var end = from;
        var next = DecodeChunkAsync(ffmpeg, path, track, end, cancellationToken);
        while (!cancellationToken.IsCancellationRequested)
        {
            var (chunk, start) = await next.ConfigureAwait(false);
            if (chunk is null)
            {
                break;
            }

            // The next chunk is decoded while this one plays
            next = DecodeChunkAsync(ffmpeg, path, track, start, cancellationToken);
            var length = ScrubCommand.Reverse(chunk);
            var size = BufferBytes();
            for (var offset = 0; offset < length && !cancellationToken.IsCancellationRequested; offset += size)
            {
                await output.WriteAsync(chunk.AsMemory(offset, Math.Min(size, length - offset)), QueuedBuffers, cancellationToken).ConfigureAwait(false);
                played(output.PlayedSeconds);
            }
        }

        await output.DrainAsync(s => played(s), cancellationToken).ConfigureAwait(false);
    }

    /// <summary>The chunk before <paramref name="end"/>, decoded whole; null at the start of the file or when it cannot be read.</summary>
    private static async Task<(byte[]? Pcm, double Start)> DecodeChunkAsync(string ffmpeg, string path, int track, double end, CancellationToken cancellationToken)
    {
        if (ScrubCommand.ChunkBefore(end) is not { } chunk)
        {
            return (null, 0);
        }

        using var process = StreamingProcess.TryStart(ffmpeg, ScrubCommand.Arguments(path, track, chunk.From, chunk.Length), null, out _);
        if (process is null)
        {
            return (null, 0);
        }

        using var memory = new MemoryStream();
        await process.Output.CopyToAsync(memory, cancellationToken).ConfigureAwait(false);
        return memory.Length == 0 ? (null, 0) : (memory.ToArray(), chunk.From);
    }

    private static int BufferBytes() => (int)(ScrubCommand.SampleRate * BufferSeconds) * ScrubCommand.BytesPerFrame;

    private static async Task<int> ReadFullAsync(Stream stream, byte[] buffer, CancellationToken cancellationToken)
    {
        var filled = 0;
        while (filled < buffer.Length)
        {
            var read = await stream.ReadAsync(buffer.AsMemory(filled), cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                break;
            }

            filled += read;
        }

        return filled;
    }
}

/// <summary>A winmm waveOut device with its queued buffers in unmanaged memory. One user at a time.</summary>
internal sealed partial class WaveOut : IDisposable
{
    private const int WaveMapper = -1;
    private const int TimeSamples = 0x0002;
    private const int Done = 0x0001;

    private readonly nint _handle;
    private readonly int _sampleRate;
    private readonly Queue<(nint Header, nint Data)> _queued = new();
    private readonly int _headerSize = Marshal.SizeOf<WaveHeader>();
    private readonly int _flagsOffset = (int)Marshal.OffsetOf<WaveHeader>(nameof(WaveHeader.Flags));

    private WaveOut(nint handle, int sampleRate)
    {
        _handle = handle;
        _sampleRate = sampleRate;
    }

    /// <summary>Seconds the device has played since it was opened.</summary>
    public double PlayedSeconds
    {
        get
        {
            var time = new MmTime { Type = TimeSamples };
            return waveOutGetPosition(_handle, ref time, Marshal.SizeOf<MmTime>()) == 0 && time.Type == TimeSamples ? (double)time.Value / _sampleRate : 0;
        }
    }

    public static WaveOut? Open(int sampleRate, int channels)
    {
        var format = new WaveFormat
        {
            FormatTag = 1,
            Channels = (ushort)channels,
            SamplesPerSec = (uint)sampleRate,
            BitsPerSample = 16,
            BlockAlign = (ushort)(channels * 2),
            AvgBytesPerSec = (uint)(sampleRate * channels * 2),
        };
        return waveOutOpen(out var handle, WaveMapper, ref format, 0, 0, 0) == 0 ? new WaveOut(handle, sampleRate) : null;
    }

    /// <summary>Queues a buffer, first waiting until fewer than <paramref name="maxQueued"/> are playing.</summary>
    public async Task WriteAsync(ReadOnlyMemory<byte> pcm, int maxQueued, CancellationToken cancellationToken)
    {
        while (true)
        {
            ReleaseDone();
            if (_queued.Count < maxQueued)
            {
                break;
            }

            await Task.Delay(10, cancellationToken).ConfigureAwait(false);
        }

        var data = Marshal.AllocHGlobal(pcm.Length);
        Marshal.Copy(pcm.ToArray(), 0, data, pcm.Length);
        var header = Marshal.AllocHGlobal(_headerSize);
        Marshal.StructureToPtr(new WaveHeader { Data = data, BufferLength = (uint)pcm.Length }, header, false);
        if (waveOutPrepareHeader(_handle, header, _headerSize) != 0 || waveOutWrite(_handle, header, _headerSize) != 0)
        {
            _ = waveOutUnprepareHeader(_handle, header, _headerSize);
            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(data);
            throw new IOException("The sound device refused a buffer.");
        }

        _queued.Enqueue((header, data));
    }

    /// <summary>Waits for the queued sound to end, reporting the position.</summary>
    public async Task DrainAsync(Action<double> played, CancellationToken cancellationToken)
    {
        while (true)
        {
            ReleaseDone();
            played(PlayedSeconds);
            if (_queued.Count == 0)
            {
                return;
            }

            await Task.Delay(20, cancellationToken).ConfigureAwait(false);
        }
    }

    private void ReleaseDone()
    {
        while (_queued.Count > 0 && (Marshal.ReadInt32(_queued.Peek().Header, _flagsOffset) & Done) != 0)
        {
            var (header, data) = _queued.Dequeue();
            _ = waveOutUnprepareHeader(_handle, header, _headerSize);
            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(data);
        }
    }

    public void Dispose()
    {
        // Reset marks every buffer done at once; then they can be released
        _ = waveOutReset(_handle);
        ReleaseDone();
        while (_queued.Count > 0)
        {
            var (header, data) = _queued.Dequeue();
            _ = waveOutUnprepareHeader(_handle, header, _headerSize);
            Marshal.FreeHGlobal(header);
            Marshal.FreeHGlobal(data);
        }

        _ = waveOutClose(_handle);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormat
    {
        public ushort FormatTag;
        public ushort Channels;
        public uint SamplesPerSec;
        public uint AvgBytesPerSec;
        public ushort BlockAlign;
        public ushort BitsPerSample;
        public ushort ExtraSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHeader
    {
        public nint Data;
        public uint BufferLength;
        public uint BytesRecorded;
        public nint User;
        public uint Flags;
        public uint Loops;
        public nint Next;
        public nint Reserved;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MmTime
    {
        public uint Type;
        public uint Value;
        public uint Padding;
    }

    [LibraryImport("winmm.dll")]
    private static partial int waveOutOpen(out nint handle, int deviceId, ref WaveFormat format, nint callback, nint instance, int flags);

    [LibraryImport("winmm.dll")]
    private static partial int waveOutPrepareHeader(nint handle, nint header, int size);

    [LibraryImport("winmm.dll")]
    private static partial int waveOutUnprepareHeader(nint handle, nint header, int size);

    [LibraryImport("winmm.dll")]
    private static partial int waveOutWrite(nint handle, nint header, int size);

    [LibraryImport("winmm.dll")]
    private static partial int waveOutReset(nint handle);

    [LibraryImport("winmm.dll")]
    private static partial int waveOutClose(nint handle);

    [LibraryImport("winmm.dll")]
    private static partial int waveOutGetPosition(nint handle, ref MmTime time, int size);
}
