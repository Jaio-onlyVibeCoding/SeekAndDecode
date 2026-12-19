using System.Diagnostics;
using System.Threading.Channels;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Frames;

/// <summary>
/// The frames of one file through one long-lived ffmpeg (measured: a process per frame costs about 100 ms even on a tiny clip).
/// Stepping forward reads the next frame of the running decoder; anything else starts it again just before the frame wanted
/// (ffmpeg goes to the keyframe before and drops the rest), identifying each frame by the timestamp showinfo reports.
/// A seek that lands past the frame (MPEG-TS) is retried from further back, then from the start.
/// </summary>
public sealed class FfmpegFrameSource : IFrameSource
{
    public const long DefaultCacheBytes = 256L * 1024 * 1024;

    /// <summary>A frame at most this far ahead of the running decoder is reached by decoding on, not by seeking.</summary>
    private const double ReadOnSeconds = 1.0;

    /// <summary>How far back the first retry starts when a seek lands past the frame.</summary>
    private const double RetrySeconds = 3.0;

    private static readonly TimeSpan IndexReportInterval = TimeSpan.FromMilliseconds(250);

    private readonly ToolPaths _tools;
    private readonly IAppLog _log;
    private readonly FrameCache _cache;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly SemaphoreSlim _previewGate = new(1, 1);
    private DecodeSession? _session;
    private volatile bool _disposed;

    public FfmpegFrameSource(string path, FrameSourceInfo info, ToolPaths tools, IAppLog log, long cacheBytes = DefaultCacheBytes)
    {
        Path = path ?? throw new ArgumentNullException(nameof(path));
        Info = info ?? throw new ArgumentNullException(nameof(info));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _cache = new FrameCache(cacheBytes);
    }

    public string Path { get; }

    public FrameSourceInfo Info { get; }

    /// <summary>For tests and the log: decoders started so far.</summary>
    public int DecodersStarted { get; private set; }

    public async Task<FrameIndex> ReadIndexAsync(IProgress<FrameIndex>? progress, CancellationToken cancellationToken)
    {
        var watch = Stopwatch.StartNew();
        var errors = new RecentLines();
        using var process = StreamingProcess.TryStart(_tools.Ffprobe, FrameCommands.IndexArguments(Path), errors.Add, out var startError);
        if (process is null)
        {
            _log.Warn($"Frame viewer: ffprobe did not start to index {Path}: {startError}");
            return new FrameIndex([], true);
        }

        var builder = new FrameIndexBuilder();
        var lastReport = Stopwatch.StartNew();
        await foreach (var line in process.ReadLinesAsync(cancellationToken).ConfigureAwait(false))
        {
            builder.Add(line);
            if (progress is not null && lastReport.Elapsed >= IndexReportInterval)
            {
                lastReport.Restart();
                progress.Report(builder.Snapshot(complete: false));
            }
        }

        var exit = await process.WaitForExitAsync(ProcessRunner.DrainTimeout).ConfigureAwait(false);
        var index = builder.Snapshot(complete: true);
        _log.Info($"Frame viewer: index of {Path}: {index.Count} frames in {watch.Elapsed.TotalSeconds:0.00} s" +
                  (exit is 0 ? "." : $", ffprobe exit {exit?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "unknown"}: {errors}"));
        progress?.Report(index);
        return index;
    }

    public async Task<DecodedFrame?> GetFrameAsync(double time, double? cacheFrom, PixelSize size, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_cache.TryGet(time, size) is { } cached)
        {
            return cached;
        }

        await _gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (_cache.TryGet(time, size) is { } hit)
            {
                return hit;
            }

            if (_session is { Ended: false } running && running.Size == size && running.LastTime is { } last
                && last < time - FrameIndex.MatchTolerance && time - last <= ReadOnSeconds)
            {
                var (frame, _) = await ReadUntilAsync(running, time, last, cancellationToken).ConfigureAwait(false);
                if (frame is not null)
                {
                    return frame;
                }
            }

            // A time past the end (an estimate while the index is read) shows the last frame: start where the last frames are.
            if (Info.DurationSeconds is { } duration && time > Info.StartTime + duration)
            {
                time = Info.StartTime + duration;
            }

            var from = Math.Min(cacheFrom ?? time, time);
            foreach (var (seek, keepFrom) in Attempts(from))
            {
                var session = StartSession(seek, keepFrom, size);
                if (session is null)
                {
                    return null;
                }

                var (frame, overshot) = await ReadUntilAsync(session, time, keepFrom, cancellationToken).ConfigureAwait(false);
                if (!overshot)
                {
                    return frame;
                }

                _log.Info($"Frame viewer: decoding from {seek.SeekSeconds ?? 0:0.000} s in {Path} gave no frame at {time:0.000000} s; trying from further back.");
            }

            _log.Warn($"Frame viewer: no frame at {time:0.000000} s in {Path}: {_session?.Errors}");
            return null;
        }
        catch (OperationCanceledException)
        {
            // A stale request: the decoder is somewhere in the middle of a frame, start clean next time.
            DropSession();
            throw;
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<DecodedFrame?> GetPreviewAsync(double time, PixelSize size, CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _previewGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var seek = FrameSeek.To(time, Info.StartTime);
            using var session = DecodeSession.Start(_tools.Ffmpeg, FrameCommands.PreviewArguments(Path, seek, size), seek, size, _log);
            if (session is null)
            {
                return null;
            }

            return await session.NextAsync(Info.FrameRate, cancellationToken).ConfigureAwait(false) is { } frame
                ? new DecodedFrame(frame.Time, size, frame.Pixels, seek)
                : null;
        }
        finally
        {
            _previewGate.Release();
        }
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        DropSession();
        _cache.Clear();
    }

    /// <summary>
    /// Where decoding starts, in order: just before the frame; further back (MPEG-TS can land past it); from the start of the file;
    /// a little before the time keeping everything (a time between the last frame and the end of the file).
    /// </summary>
    private IEnumerable<(FrameSeek Seek, double KeepFrom)> Attempts(double from)
    {
        var seek = FrameSeek.To(from, Info.StartTime);
        yield return (seek, from);
        if (seek.SeekSeconds is not null)
        {
            yield return (seek.EarlierBy(RetrySeconds), from);
            yield return (seek with { SeekSeconds = null }, from);
        }

        var before = from - EndWindowSeconds;
        yield return (FrameSeek.To(before, Info.StartTime).EarlierBy(RetrySeconds), before);
    }

    /// <summary>How far back the last attempt keeps frames, to find the last one before a time.</summary>
    private const double EndWindowSeconds = 2.0;

    private DecodeSession? StartSession(FrameSeek seek, double from, PixelSize size)
    {
        DropSession();
        if (_disposed)
        {
            return null;
        }

        _session = DecodeSession.Start(_tools.Ffmpeg, FrameCommands.DecodeArguments(Path, seek, from, size), seek, size, _log);
        DecodersStarted++;
        if (_disposed)
        {
            // Closed while starting: Dispose may have missed this session.
            DropSession();
            return null;
        }

        return _session;
    }

    private void DropSession()
    {
        var session = Interlocked.Exchange(ref _session, null);
        session?.Dispose();
    }

    /// <summary>
    /// Decodes on until the frame at <paramref name="time"/>, keeping the frames from <paramref name="keepFrom"/> on.
    /// Overshot: the decoder's first frame is already past the one wanted, or it gave nothing at all.
    /// </summary>
    private async Task<(DecodedFrame? Frame, bool Overshot)> ReadUntilAsync(DecodeSession session, double time, double keepFrom, CancellationToken cancellationToken)
    {
        DecodedFrame? latest = null;
        while (true)
        {
            var wasFirst = session.FramesRead == 0;
            var next = await session.NextAsync(Info.FrameRate, cancellationToken).ConfigureAwait(false);
            if (next is not { } read)
            {
                // The end of the file: a time past it shows the last frame.
                return latest is not null || session.Last is null ? (latest, latest is null) : (session.Last, false);
            }

            var frame = new DecodedFrame(read.Time, session.Size, read.Pixels, session.Seek);
            session.Last = frame;
            // Decoding from the very start, a time before the first frame simply shows the first frame.
            if (wasFirst && read.Time > time + FrameIndex.MatchTolerance && session.Seek.SeekSeconds is not null)
            {
                return (null, true);
            }

            if (read.Time >= keepFrom - FrameIndex.MatchTolerance)
            {
                _cache.Add(frame);
            }

            latest = frame;
            if (read.Time >= time - FrameIndex.MatchTolerance)
            {
                return (frame, false);
            }
        }
    }

    /// <summary>One running ffmpeg writing raw frames; showinfo on stderr says the time of each.</summary>
    private sealed class DecodeSession : IDisposable
    {
        private readonly Channel<double?> _times = Channel.CreateUnbounded<double?>(new UnboundedChannelOptions { SingleReader = true, SingleWriter = true });
        private StreamingProcess _process = null!;
        private long _timeBaseNumerator;
        private long _timeBaseDenominator;

        private DecodeSession(FrameSeek seek, PixelSize size)
        {
            Seek = seek;
            Size = size;
        }

        public FrameSeek Seek { get; }

        public PixelSize Size { get; }

        public int FramesRead { get; private set; }

        public double? LastTime { get; private set; }

        public bool Ended { get; private set; }

        /// <summary>The last frame read: where a time past the end lands.</summary>
        public DecodedFrame? Last { get; set; }

        public RecentLines Errors { get; } = new();

        public static DecodeSession? Start(string ffmpeg, IReadOnlyList<string> arguments, FrameSeek seek, PixelSize size, IAppLog log)
        {
            // The session exists before the process: its first stderr lines (the time base) must not be lost.
            var session = new DecodeSession(seek, size);
            var process = StreamingProcess.TryStart(ffmpeg, arguments, session.OnErrorLine, out var error);
            if (process is null)
            {
                log.Warn($"Frame viewer: ffmpeg did not start: {error}");
                return null;
            }

            session._process = process;
            _ = process.ErrorClosed.ContinueWith(_ => session._times.Writer.TryComplete(), TaskScheduler.Default);
            return session;
        }

        /// <summary>The next frame, or null at the end of the output.</summary>
        public async Task<(double Time, byte[] Pixels)?> NextAsync(double? frameRate, CancellationToken cancellationToken)
        {
            if (Ended)
            {
                return null;
            }

            var pixels = new byte[Size.Bytes];
            if (!await _process.ReadExactlyAsync(pixels, cancellationToken).ConfigureAwait(false))
            {
                Ended = true;
                return null;
            }

            double? time = null;
            try
            {
                time = await _times.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (ChannelClosedException)
            {
                // No showinfo line: estimated below.
            }

            // A frame without a timestamp follows the one before by one frame duration.
            var known = time ?? (LastTime ?? Seek.FileTime(0)) + (1 / (frameRate ?? 25));
            LastTime = known;
            FramesRead++;
            return (known, pixels);
        }

        public void Dispose()
        {
            Ended = true;
            _process.Dispose();
        }

        private void OnErrorLine(string line)
        {
            if (ShowInfoLine.TryParseTimeBase(line, out var numerator, out var denominator))
            {
                _timeBaseNumerator = numerator;
                _timeBaseDenominator = denominator;
            }
            else if (ShowInfoLine.TryParseFrame(line, out var pts))
            {
                _times.Writer.TryWrite(pts is { } value && _timeBaseDenominator > 0
                    ? Seek.FileTime((double)value * _timeBaseNumerator / _timeBaseDenominator)
                    : null);
            }
            else if (!line.Contains("showinfo", StringComparison.Ordinal))
            {
                Errors.Add(line);
            }
        }
    }
}

/// <summary>The last few lines a tool wrote, for the log when something fails.</summary>
internal sealed class RecentLines
{
    private const int Keep = 6;
    private readonly Queue<string> _lines = new();

    public void Add(string line)
    {
        if (string.IsNullOrWhiteSpace(line))
        {
            return;
        }

        lock (_lines)
        {
            _lines.Enqueue(line.Trim());
            while (_lines.Count > Keep)
            {
                _lines.Dequeue();
            }
        }
    }

    public override string ToString()
    {
        lock (_lines)
        {
            return _lines.Count == 0 ? "no message" : string.Join(" | ", _lines);
        }
    }
}

/// <summary>Recently decoded frames up to a number of bytes; the least recently used go first. Thread safe.</summary>
internal sealed class FrameCache(long maxBytes)
{
    private readonly LinkedList<DecodedFrame> _frames = new();
    private long _bytes;

    public DecodedFrame? TryGet(double time, PixelSize size)
    {
        lock (_frames)
        {
            for (var node = _frames.First; node is not null; node = node.Next)
            {
                if (node.Value.Size == size && Math.Abs(node.Value.Time - time) <= FrameIndex.MatchTolerance)
                {
                    _frames.Remove(node);
                    _frames.AddFirst(node);
                    return node.Value;
                }
            }
        }

        return null;
    }

    public void Add(DecodedFrame frame)
    {
        var bytes = frame.Pixels.LongLength;
        if (bytes > maxBytes)
        {
            return;
        }

        lock (_frames)
        {
            for (var node = _frames.First; node is not null; node = node.Next)
            {
                if (node.Value.Size == frame.Size && Math.Abs(node.Value.Time - frame.Time) <= FrameIndex.MatchTolerance)
                {
                    _bytes -= node.Value.Pixels.LongLength;
                    _frames.Remove(node);
                    break;
                }
            }

            _frames.AddFirst(frame);
            _bytes += bytes;
            while (_bytes > maxBytes && _frames.Last is { } oldest)
            {
                _bytes -= oldest.Value.Pixels.LongLength;
                _frames.RemoveLast();
            }
        }
    }

    public void Clear()
    {
        lock (_frames)
        {
            _frames.Clear();
            _bytes = 0;
        }
    }
}
