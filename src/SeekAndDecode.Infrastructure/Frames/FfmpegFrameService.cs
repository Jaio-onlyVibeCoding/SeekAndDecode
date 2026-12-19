using SeekAndDecode.Core.Media;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Infrastructure.Frames;

/// <summary>Opens a file for the Frame viewer with the bundled ffprobe and ffmpeg.</summary>
public sealed class FfmpegFrameService : IFrameService
{
    private static readonly TimeSpan ProbeTimeout = TimeSpan.FromSeconds(30);

    private readonly IProcessRunner _runner;
    private readonly Func<CancellationToken, Task<ToolPaths?>> _tools;
    private readonly IAppLog _log;

    public FfmpegFrameService(IProcessRunner runner, Func<CancellationToken, Task<ToolPaths?>> tools, IAppLog log)
    {
        _runner = runner ?? throw new ArgumentNullException(nameof(runner));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _log = log ?? throw new ArgumentNullException(nameof(log));
    }

    /// <summary>Bytes of decoded frames each open file keeps (spec/50 "a small cache").</summary>
    public long CacheBytesPerFile { get; init; } = FfmpegFrameSource.DefaultCacheBytes;

    public async Task<FrameOpenResult> OpenAsync(string path, CancellationToken cancellationToken)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        var tools = await _tools(cancellationToken).ConfigureAwait(false);
        if (tools is null)
        {
            return new FrameOpenResult(null, "ffmpeg is not available: see Help > Diagnostics.");
        }

        var result = await _runner.RunAsync(new ProcessRequest(tools.Ffprobe, FfprobeMediaProber.Arguments(path), ProbeTimeout), cancellationToken).ConfigureAwait(false);
        if (result.StartError is not null)
        {
            _log.Warn($"Frame viewer: ffprobe did not start for {path}: {result.StartError}");
            return new FrameOpenResult(null, "ffprobe could not be started: see Help > Diagnostics.");
        }

        if (result.TimedOut)
        {
            return new FrameOpenResult(null, "The file did not answer within 30 seconds.");
        }

        var info = FfprobeParser.ParseFrameSource(result.StandardOutput);
        if (info is null)
        {
            _log.Info($"Frame viewer: no picture in {path} (ffprobe exit {result.ExitCode}).");
            return new FrameOpenResult(null, result.ExitCode == 0 ? "This file has no picture to show." : "This file cannot be read.");
        }

        _log.Info($"Frame viewer: opened {path} ({info.CodedWidth}x{info.CodedHeight}, shown {info.DisplaySize}, {info.BitDepth}-bit, alpha {info.HasAlpha?.ToString() ?? "not known"}).");
        return new FrameOpenResult(new FfmpegFrameSource(path, info, tools, _log, CacheBytesPerFile), null);
    }
}
