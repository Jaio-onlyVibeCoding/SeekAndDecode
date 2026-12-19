using System.Globalization;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Media;

/// <summary>Analyses one file. Never throws for a file problem: the reason comes back in the result. Cancellation does throw.</summary>
public interface IMediaProber
{
    Task<MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken);

    /// <summary>With another time limit than the normal one (Settings > Network shares).</summary>
    Task<MediaParseResult> ProbeAsync(string path, long size, TimeSpan timeout, CancellationToken cancellationToken) =>
        ProbeAsync(path, size, cancellationToken);

    /// <summary>Analyse again (spec/40): never answers from the saved results, and what it finds replaces them. Null timeout = the normal one.</summary>
    Task<MediaParseResult> ProbeFreshAsync(string path, long size, TimeSpan? timeout, CancellationToken cancellationToken) =>
        timeout is { } limit ? ProbeAsync(path, size, limit, cancellationToken) : ProbeAsync(path, size, cancellationToken);
}

/// <summary>Runs ffprobe with a timeout and reads its JSON (spec/40, spec/70).</summary>
public sealed class FfprobeMediaProber : IMediaProber
{
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(30);

    /// <summary>The date of a file on a share that stopped answering must not hold up the analysis any longer than this.</summary>
    private static readonly TimeSpan DateTimeout = TimeSpan.FromSeconds(5);

    private readonly IProcessRunner _runner;
    private readonly Func<CancellationToken, Task<ToolPaths?>> _tools;
    private readonly IAppLog _log;
    private readonly AnalysisCache? _cache;
    private readonly AnalysisCache? _watchCache;
    private readonly Func<string, bool>? _isWatched;

    /// <param name="runner">Runs the process.</param>
    /// <param name="tools">Waits until the tools are ready; null when they are not available.</param>
    /// <param name="log">Failures are logged with the reason.</param>
    /// <param name="cache">Results kept between sessions; used only while the user has it on.</param>
    /// <param name="watchCache">Results of the files of watched folders (spec/30 "Watch folders"), kept apart from <paramref name="cache"/>.</param>
    /// <param name="isWatched">True for a file of a watched folder; called on background threads.</param>
    public FfprobeMediaProber(IProcessRunner runner, Func<CancellationToken, Task<ToolPaths?>> tools, IAppLog log, AnalysisCache? cache = null,
        AnalysisCache? watchCache = null, Func<string, bool>? isWatched = null)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _cache = cache;
        _watchCache = watchCache;
        _isWatched = isWatched;
    }

    /// <summary>The "file:" prefix keeps a name that starts with "-" or looks like a protocol from being read as one. A % in an image name needs its own option: see <see cref="SeekAndDecode.Core.Media.FfmpegInput"/>.</summary>
    public static IReadOnlyList<string> Arguments(string path) =>
        ["-v", "error", "-print_format", "json", "-show_format", "-show_streams", .. SeekAndDecode.Core.Media.FfmpegInput.LiteralOptions(path), "-i", "file:" + path];

    public Task<MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken) =>
        ProbeAsync(path, size, Timeout, cancellationToken);

    public Task<MediaParseResult> ProbeAsync(string path, long size, TimeSpan timeout, CancellationToken cancellationToken) =>
        ProbeCoreAsync(path, size, timeout, useSaved: true, cancellationToken);

    public Task<MediaParseResult> ProbeFreshAsync(string path, long size, TimeSpan? timeout, CancellationToken cancellationToken) =>
        ProbeCoreAsync(path, size, timeout ?? Timeout, useSaved: false, cancellationToken);

    private async Task<MediaParseResult> ProbeCoreAsync(string path, long size, TimeSpan timeout, bool useSaved, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (size == 0)
        {
            return new MediaParseResult(null, "The file is empty (0 bytes).");
        }

        var tools = await _tools(cancellationToken).ConfigureAwait(false);
        if (tools is null)
        {
            return new MediaParseResult(null, "ffprobe is not available: see Help > Diagnostics.");
        }

        var toolId = Path.GetFileName(tools.Folder);
        // A file of a watched folder uses only the cache of the watched folders: the two choices are separate (decision R1-7)
        var cache = _isWatched?.Invoke(path) == true ? _watchCache : _cache;
        var lastWrite = cache is { IsEnabled: true } ? await LastWriteAsync(path, cancellationToken).ConfigureAwait(false) : null;
        if (useSaved && lastWrite is { } date)
        {
            var saved = await cache!.TryGetAsync(path, size, date, toolId, cancellationToken).ConfigureAwait(false);
            if (saved is not null && FfprobeParser.Parse(saved, size) is { Info: not null, Error: null } known)
            {
                return known with { FromCache = true };
            }
        }

        var result = await _runner.RunAsync(new ProcessRequest(tools.Ffprobe, Arguments(path), timeout), cancellationToken).ConfigureAwait(false);
        var parsed = Interpret(result, size, timeout);
        if (lastWrite is { } read && parsed is { Info: not null, Error: null })
        {
            // With the date from before the analysis: a file replaced meanwhile will not match next time
            cache!.Store(path, size, read, toolId, result.StandardOutput);
        }

        if (parsed.Error is not null)
        {
            _log.Warn($"Cannot analyse \"{path}\": {parsed.Error} (exit code {result.ExitCode}; {LastLine(result.StandardError)})");
        }

        return parsed;
    }

    /// <summary>Null when the date cannot be read in time: the file is then analysed as usual and not kept.</summary>
    private static async Task<DateTime?> LastWriteAsync(string path, CancellationToken cancellationToken)
    {
        try
        {
            var date = await Task.Run(() => File.GetLastWriteTimeUtc(path), cancellationToken).WaitAsync(DateTimeout, cancellationToken).ConfigureAwait(false);

            // Windows answers with the year 1601 when the file is not there
            return date.Year > 1601 ? date : null;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }

    private static MediaParseResult Interpret(ProcessResult result, long size, TimeSpan timeout)
    {
        if (result.TimedOut)
        {
            // Before the start error: a process that outlives its kill also reports one
            return new MediaParseResult(null, string.Create(CultureInfo.InvariantCulture, $"No answer after {timeout.TotalSeconds:0.#} seconds: the file or the network may be too slow."), TimedOut: true);
        }

        if (result.StartError is not null)
        {
            return new MediaParseResult(null, "ffprobe could not start: " + result.StartError);
        }

        return result.ExitCode == 0
            ? FfprobeParser.Parse(result.StandardOutput, size)
            : new MediaParseResult(null, ReasonFrom(result.StandardError));
    }

    private static string ReasonFrom(string standardError)
    {
        if (standardError.Contains("Permission denied", StringComparison.OrdinalIgnoreCase))
        {
            return "Access denied.";
        }

        if (standardError.Contains("No such file", StringComparison.OrdinalIgnoreCase))
        {
            return "The file is no longer there.";
        }

        return "Not a readable media file: it may be damaged or of another type.";
    }

    private static string LastLine(string text)
    {
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        return lines.Length == 0 ? "no message" : lines[^1];
    }
}
