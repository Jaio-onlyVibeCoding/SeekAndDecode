using System.Diagnostics;

namespace SeekAndDecode.Integration.Tests;

public class ToolchainTests
{
    [Fact]
    public async Task Ffprobe_reads_the_generated_h264_asset()
    {
        var ffprobe = Path.Combine(TestEnvironment.FfmpegDir, "ffprobe.exe");
        var asset = Path.Combine(TestEnvironment.AssetsDir, "h264_aac.mp4");
        Assert.True(File.Exists(ffprobe), $"Missing {ffprobe}");
        Assert.True(File.Exists(asset), $"Missing {asset}");

        var psi = new ProcessStartInfo(ffprobe)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        foreach (var arg in new[] { "-v", "error", "-select_streams", "v:0", "-show_entries", "stream=codec_name", "-of", "csv=p=0", asset })
        {
            psi.ArgumentList.Add(arg);
        }

        using var process = Process.Start(psi)!;
        var output = await process.StandardOutput.ReadToEndAsync(TestContext.Current.CancellationToken);
        await process.WaitForExitAsync(TestContext.Current.CancellationToken);

        Assert.Equal(0, process.ExitCode);
        Assert.Equal("h264", output.Trim());
    }
}
