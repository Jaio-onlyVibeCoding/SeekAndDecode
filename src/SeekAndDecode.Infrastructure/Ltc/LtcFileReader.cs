using System.Diagnostics;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Text.Json;
using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Ltc;

/// <summary>An audio stream of a file: <paramref name="Ordinal"/> is its place among the audio streams (ffmpeg <c>0:a:N</c>).</summary>
public sealed record LtcAudioTrack(int Ordinal, int Index, string Codec, int SampleRate, int Channels)
{
    public bool IsMono => Channels == 1;

    /// <summary><c>#1  PCM 48 kHz stereo</c>.</summary>
    public string Label => string.Create(CultureInfo.InvariantCulture,
        $"#{Ordinal + 1}  {Codec} {LtcReport.KiloHertz(SampleRate)} {(Channels == 1 ? "mono" : Channels == 2 ? "stereo" : $"{Channels} channels")}");
}

/// <summary>What ffprobe says about a file for the Read tab, or why it cannot be read.</summary>
public sealed record LtcFileInfo(string Path, string Container, double? DurationSeconds, IReadOnlyList<LtcAudioTrack> Streams, LtcDeclaredTimecode? Declared, string? Error)
{
    public const string NoAudio = "No audio in this file";
    public const string NotReadable = "Not a readable media file: it may be damaged or of another type.";
}

/// <summary>The end of a read: the result, or the reason it stopped.</summary>
public sealed record LtcReadOutcome(LtcReadResult? Result, string? Error, bool Cancelled);

/// <summary>Reads files for the Timecoder Read tab (spec/58). Behind an interface so the UI tests can fake it.</summary>
public interface ILtcFileReader
{
    Task<LtcFileInfo> ProbeAsync(string path, CancellationToken cancellationToken);

    /// <summary>Decodes the chosen stream and channel with ffmpeg and reads the LTC; <paramref name="progress"/> gets 0..1 about 10 times a second.</summary>
    Task<LtcReadOutcome> ReadAsync(LtcFileInfo file, LtcAudioTrack stream, LtcChannel channel, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>
/// ffprobe for the streams and the declared timecode, ffmpeg for the audio: the chosen stream decoded to 32-bit float mono at its own rate,
/// streamed through a pipe in chunks into the Core reader (bounded memory for any length). Cancel ends ffmpeg. Never throws for a tool failure.
/// </summary>
public sealed class LtcFileReader(IProcessRunner runner, Func<CancellationToken, Task<ToolPaths?>> tools, IAppLog log) : ILtcFileReader
{
    private const int ChunkBytes = 256 * 1024;

    public async Task<LtcFileInfo> ProbeAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        var paths = await tools(cancellationToken).ConfigureAwait(false);
        if (paths is null)
        {
            return Failed(path, "ffprobe is not ready");
        }

        string[] arguments =
        [
            "-v", "error", "-show_entries",
            "format=format_name,duration:format_tags=time_reference,timecode:stream=index,codec_type,codec_name,sample_rate,channels:stream_tags=timecode",
            "-of", "json", .. FfmpegInput.LiteralOptions(path), "file:" + path,
        ];
        var result = await runner.RunAsync(new ProcessRequest(paths.Ffprobe, arguments, TimeSpan.FromSeconds(60)), cancellationToken).ConfigureAwait(false);
        if (!result.Succeeded)
        {
            log.Warn($"Timecode reader: ffprobe could not read {path}: {result.StartError ?? LastLine(result.StandardError)}");
            return Failed(path, NotReadableReason(result));
        }

        return Parse(path, result.StandardOutput);
    }

    /// <summary>The ffprobe JSON as a file description (public for the tests).</summary>
    public static LtcFileInfo Parse(string path, string json)
    {
        try
        {
            using var document = JsonDocument.Parse(json);
            var root = document.RootElement;
            var format = root.TryGetProperty("format", out var f) ? f : default;
            var container = format.ValueKind == JsonValueKind.Object && format.TryGetProperty("format_name", out var name) ? name.GetString() ?? "" : "";
            double? duration = format.ValueKind == JsonValueKind.Object && format.TryGetProperty("duration", out var d)
                && double.TryParse(d.GetString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var seconds) ? seconds : null;
            var streams = new List<LtcAudioTrack>();
            LtcDeclaredTimecode? declared = null;
            LtcDeclaredTimecode? streamTag = null;
            if (root.TryGetProperty("streams", out var list))
            {
                foreach (var stream in list.EnumerateArray())
                {
                    var index = stream.TryGetProperty("index", out var i) ? i.GetInt32() : -1;
                    var type = stream.TryGetProperty("codec_type", out var t) ? t.GetString() : null;
                    if (type == "audio")
                    {
                        var codec = stream.TryGetProperty("codec_name", out var c) ? c.GetString() ?? "" : "";
                        var rate = stream.TryGetProperty("sample_rate", out var r) && int.TryParse(r.GetString(), CultureInfo.InvariantCulture, out var hz) ? hz : 0;
                        var channels = stream.TryGetProperty("channels", out var ch) ? ch.GetInt32() : 0;
                        if (rate > 0 && channels > 0)
                        {
                            streams.Add(new LtcAudioTrack(streams.Count, index, CodecName(codec), rate, channels));
                        }
                    }

                    if (streamTag is null && Tag(stream, "timecode") is { } text)
                    {
                        streamTag = new LtcDeclaredTimecode(type == "data" ? $"timecode track (stream {index})" : $"timecode tag (stream {index})", text);
                    }
                }
            }

            if (format.ValueKind == JsonValueKind.Object)
            {
                if (Tag(format, "time_reference") is { } reference && long.TryParse(reference, CultureInfo.InvariantCulture, out var samples) && streams.Count > 0)
                {
                    declared = new LtcDeclaredTimecode("bext time reference", null, samples, streams[0].SampleRate);
                }
                else if (Tag(format, "timecode") is { } text)
                {
                    declared = new LtcDeclaredTimecode("timecode tag", text);
                }
            }

            declared ??= streamTag;
            return new LtcFileInfo(path, container, duration, streams, declared, streams.Count == 0 ? LtcFileInfo.NoAudio : null);
        }
        catch (Exception ex) when (ex is JsonException or InvalidOperationException or FormatException)
        {
            return Failed(path, LtcFileInfo.NotReadable);
        }
    }

    public async Task<LtcReadOutcome> ReadAsync(LtcFileInfo file, LtcAudioTrack stream, LtcChannel channel, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(file);
        ArgumentNullException.ThrowIfNull(stream);
        var paths = await tools(cancellationToken).ConfigureAwait(false);
        if (paths is null)
        {
            return new LtcReadOutcome(null, "ffmpeg is not ready", false);
        }

        var errors = new RecentErrors();
        using var process = StreamingProcess.TryStart(paths.Ffmpeg, Arguments(file.Path, stream, channel), errors.Add, out var startError);
        if (process is null)
        {
            log.Warn($"Timecode reader: ffmpeg did not start: {startError}");
            return new LtcReadOutcome(null, "ffmpeg did not start: " + startError, false);
        }

        var analysis = new LtcAnalysis(stream.SampleRate);
        var reader = new LtcReader(stream.SampleRate, analysis.Add);
        var expected = file.DurationSeconds is > 0 ? file.DurationSeconds.Value * stream.SampleRate : 0;
        var buffer = new byte[ChunkBytes];
        var carry = 0;
        var clock = Stopwatch.StartNew();
        try
        {
            using var stop = cancellationToken.Register(process.Dispose);
            while (true)
            {
                var read = await process.Output.ReadAsync(buffer.AsMemory(carry), cancellationToken).ConfigureAwait(false);
                if (read == 0)
                {
                    break;
                }

                var available = carry + read;
                var whole = available - (available % sizeof(float));
                reader.Feed(MemoryMarshal.Cast<byte, float>(buffer.AsSpan(0, whole)));
                carry = available - whole;
                buffer.AsSpan(whole, carry).CopyTo(buffer);
                if (progress is not null && expected > 0 && clock.ElapsedMilliseconds >= 100)
                {
                    clock.Restart();
                    progress.Report(Math.Min(1, reader.SamplesRead / expected));
                }
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException or OperationCanceledException)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return new LtcReadOutcome(null, null, true);
            }

            log.Warn($"Timecode reader: reading {file.Path} stopped: {ex.Message}");
            return new LtcReadOutcome(null, "The audio stopped: " + ex.Message, false);
        }

        if (cancellationToken.IsCancellationRequested)
        {
            return new LtcReadOutcome(null, null, true);
        }

        var exit = await process.WaitForExitAsync(TimeSpan.FromSeconds(10)).ConfigureAwait(false);
        if (exit is not 0)
        {
            log.Warn($"Timecode reader: ffmpeg ended with {exit?.ToString(CultureInfo.InvariantCulture) ?? "no exit code"} on {file.Path}: {errors}");
            return new LtcReadOutcome(null, "ffmpeg could not decode the audio" + (errors.Last is { } last ? ": " + last : ""), false);
        }

        reader.Finish();
        progress?.Report(1);
        var result = analysis.Finish(reader.SamplesRead, reader.Peak);
        log.Info(string.Create(CultureInfo.InvariantCulture,
            $"Timecode reader: {file.Path} stream {stream.Ordinal + 1} {channel}: {result.Segments.Count} segment(s), {analysis.FramesRead} frames, start {(result.Start is { } s ? LtcReport.StartText(s) : "none")}."));
        return new LtcReadOutcome(result, null, false);
    }

    /// <summary>The ffmpeg arguments: the chosen audio stream, one channel (or both summed), 32-bit float on stdout (public for the tests).</summary>
    public static IReadOnlyList<string> Arguments(string path, LtcAudioTrack stream, LtcChannel channel)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var arguments = new List<string> { "-v", "error", "-nostdin" };
        arguments.AddRange(FfmpegInput.LiteralOptions(path));
        arguments.AddRange(["-i", "file:" + path, "-map", string.Create(CultureInfo.InvariantCulture, $"0:a:{stream.Ordinal}"), "-vn", "-sn", "-dn"]);
        if (!stream.IsMono)
        {
            arguments.AddRange(["-af", channel switch
            {
                LtcChannel.Left => "pan=mono|c0=c0",
                LtcChannel.Right => "pan=mono|c0=c1",
                _ => "pan=mono|c0=0.5*c0+0.5*c1",
            }]);
        }

        arguments.AddRange(["-c:a", "pcm_f32le", "-f", "f32le", "pipe:1"]);
        return arguments;
    }

    private static string? Tag(JsonElement element, string name) =>
        element.TryGetProperty("tags", out var tags) && tags.ValueKind == JsonValueKind.Object && tags.TryGetProperty(name, out var value)
            && value.GetString() is { Length: > 0 } text ? text.Trim() : null;

    private static string CodecName(string codec) =>
        codec.StartsWith("pcm_", StringComparison.Ordinal) ? "PCM" : codec.ToUpperInvariant();

    private static LtcFileInfo Failed(string path, string error) => new(path, "", null, [], null, error);

    private static string NotReadableReason(ProcessResult result) =>
        result.StartError is not null ? "ffprobe did not start: " + result.StartError : LtcFileInfo.NotReadable;

    private static string LastLine(string text) =>
        text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).LastOrDefault() ?? "";

    /// <summary>The last stderr lines of ffmpeg (for the log and the message).</summary>
    private sealed class RecentErrors
    {
        private readonly Queue<string> _lines = new();

        public string? Last { get; private set; }

        public void Add(string line)
        {
            lock (_lines)
            {
                _lines.Enqueue(line);
                Last = line;
                if (_lines.Count > 5)
                {
                    _lines.Dequeue();
                }
            }
        }

        public override string ToString()
        {
            lock (_lines)
            {
                return string.Join(" | ", _lines);
            }
        }
    }
}
