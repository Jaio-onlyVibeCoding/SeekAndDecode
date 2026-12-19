using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Infrastructure.Tools;

public sealed record SelfCheckReport(
    string? FfmpegVersion,
    string? FfprobeVersion,
    bool HapEncoder,
    bool Snappy,
    bool PlayerPresent,
    IReadOnlyList<string> Problems,
    bool MediaInfoPresent = true)
{
    public bool Passed => Problems.Count == 0;
}

/// <summary>Startup self-check (spec/70): ffmpeg and ffprobe run and report a version; the hap encoder with snappy is available.</summary>
public sealed class ToolSelfCheck
{
    public static readonly TimeSpan CommandTimeout = TimeSpan.FromSeconds(30);

    private readonly IProcessRunner _runner;

    public ToolSelfCheck(IProcessRunner runner) => _runner = runner ?? throw new ArgumentNullException(nameof(runner));

    public async Task<SelfCheckReport> RunAsync(ToolPaths paths, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(paths);
        var problems = new List<string>();

        var ffmpeg = await RunAsync(paths.Ffmpeg, ["-hide_banner", "-version"], cancellationToken).ConfigureAwait(false);
        var ffmpegVersion = ToolOutputParser.ParseVersion("ffmpeg", ffmpeg.StandardOutput);
        if (ffmpegVersion is null)
        {
            problems.Add($"ffmpeg did not report a version ({Describe(ffmpeg)}).");
        }

        var ffprobe = await RunAsync(paths.Ffprobe, ["-hide_banner", "-version"], cancellationToken).ConfigureAwait(false);
        var ffprobeVersion = ToolOutputParser.ParseVersion("ffprobe", ffprobe.StandardOutput);
        if (ffprobeVersion is null)
        {
            problems.Add($"ffprobe did not report a version ({Describe(ffprobe)}).");
        }

        var hap = new HapEncoderInfo(false, false);
        if (ffmpegVersion is not null)
        {
            var hapHelp = await RunAsync(paths.Ffmpeg, ["-hide_banner", "-h", "encoder=hap"], cancellationToken).ConfigureAwait(false);
            hap = ToolOutputParser.ParseHapEncoderHelp(hapHelp.StandardOutput);
            if (!hap.EncoderAvailable)
            {
                problems.Add("The ffmpeg build has no 'hap' encoder.");
            }
            else if (!hap.SnappyAvailable)
            {
                problems.Add("The ffmpeg 'hap' encoder has no snappy compressor (needed for chunks).");
            }
        }

        var playerPresent = File.Exists(paths.Player);
        if (!playerPresent)
        {
            problems.Add("mpv.exe is missing (needed for the default player).");
        }

        var mediaInfoPresent = File.Exists(paths.MediaInfo);
        if (!mediaInfoPresent)
        {
            problems.Add("MediaInfo.exe is missing (used when MediaInfo is not installed).");
        }

        return new SelfCheckReport(ffmpegVersion, ffprobeVersion, hap.EncoderAvailable, hap.SnappyAvailable, playerPresent, problems, mediaInfoPresent);
    }

    private Task<ProcessResult> RunAsync(string exe, IReadOnlyList<string> arguments, CancellationToken cancellationToken) =>
        _runner.RunAsync(new ProcessRequest(exe, arguments, CommandTimeout) { MaxCapturedChars = 64_000 }, cancellationToken);

    private static string Describe(ProcessResult result) =>
        result.StartError is not null ? $"could not start: {result.StartError}"
        : result.TimedOut ? $"no answer within {CommandTimeout.TotalSeconds:0} s"
        : $"exit code {result.ExitCode}";
}
