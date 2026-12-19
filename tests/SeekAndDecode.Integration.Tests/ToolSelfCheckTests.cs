using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

public class ToolSelfCheckTests
{
    [Fact]
    public async Task Pinned_ffmpeg_passes_the_self_check()
    {
        var report = await new ToolSelfCheck(new ProcessRunner()).RunAsync(new ToolPaths(TestEnvironment.FfmpegDir), TestContext.Current.CancellationToken);

        Assert.True(report.Passed, string.Join(Environment.NewLine, report.Problems));
        Assert.StartsWith("9.0.2", report.FfmpegVersion, StringComparison.Ordinal);
        Assert.StartsWith("9.0.2", report.FfprobeVersion, StringComparison.Ordinal);
        Assert.True(report.HapEncoder);
        Assert.True(report.Snappy);
        Assert.True(report.PlayerPresent);
    }

    [Fact]
    public async Task Missing_tools_are_reported_not_thrown()
    {
        using var temp = new TempFolder();

        var report = await new ToolSelfCheck(new ProcessRunner()).RunAsync(new ToolPaths(temp.Path), TestContext.Current.CancellationToken);

        Assert.False(report.Passed);
        Assert.Null(report.FfmpegVersion);
        Assert.Contains(report.Problems, p => p.Contains("ffmpeg did not report a version", StringComparison.Ordinal));
        Assert.Contains(report.Problems, p => p.Contains("mpv.exe is missing", StringComparison.Ordinal));
    }
}
