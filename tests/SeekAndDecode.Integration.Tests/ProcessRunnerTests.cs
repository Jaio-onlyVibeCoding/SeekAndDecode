using System.Diagnostics;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Integration.Tests;

public class ProcessRunnerTests
{
    private static string Ffmpeg => Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe");

    [Fact]
    public async Task Captures_stdout_and_exit_code()
    {
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Ffmpeg, ["-hide_banner", "-version"], TimeSpan.FromSeconds(30)), TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded);
        Assert.StartsWith("ffmpeg version ", result.StandardOutput, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Large_stderr_output_does_not_deadlock_and_is_capped()
    {
        // -loglevel debug on a 2 s synthetic encode writes a lot to stderr.
        var request = new ProcessRequest(Ffmpeg,
            ["-hide_banner", "-loglevel", "debug", "-f", "lavfi", "-i", "testsrc=size=64x64:rate=25:duration=2", "-f", "null", "-"],
            TimeSpan.FromSeconds(60)) { MaxCapturedChars = 10_000 };

        var result = await new ProcessRunner().RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.StandardError);
        Assert.Equal(10_000, result.StandardError.Length);
    }

    [Fact]
    public async Task Timeout_kills_the_process()
    {
        var pid = 0;
        var request = new ProcessRequest(Ffmpeg,
            ["-hide_banner", "-re", "-f", "lavfi", "-i", "nullsrc=size=16x16", "-f", "null", "-"], TimeSpan.FromSeconds(2)) { OnStarted = id => pid = id };
        var watch = Stopwatch.StartNew();

        var result = await new ProcessRunner().RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.TimedOut);
        Assert.False(result.Succeeded);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(20));
        AssertExited(pid);
    }

    [Fact]
    public async Task Cancellation_kills_the_process_and_throws()
    {
        var pid = 0;
        using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(1));
        var request = new ProcessRequest(Ffmpeg,
            ["-hide_banner", "-re", "-f", "lavfi", "-i", "nullsrc=size=16x16", "-f", "null", "-"], TimeSpan.FromMinutes(5)) { OnStarted = id => pid = id };

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => new ProcessRunner().RunAsync(request, cts.Token));
        AssertExited(pid);
    }

    private static void AssertExited(int pid)
    {
        Assert.NotEqual(0, pid);
        try
        {
            using var process = Process.GetProcessById(pid);
            Assert.True(process.HasExited, $"ffmpeg (pid {pid}) is still running");
        }
        catch (ArgumentException)
        {
            // No process with that id any more: it was killed.
        }
    }

    [Fact]
    public async Task Missing_executable_is_a_start_error_not_an_exception()
    {
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(@"C:\does\not\exist\nothing.exe", [], TimeSpan.FromSeconds(5)), TestContext.Current.CancellationToken);

        Assert.NotNull(result.StartError);
        Assert.False(result.Succeeded);
    }

    [Fact]
    public async Task Arguments_with_spaces_and_accents_are_passed_verbatim()
    {
        using var temp = new TempFolder();
        var output = temp.Combine("città con spazi, e virgole.png");
        var request = new ProcessRequest(Ffmpeg,
            ["-hide_banner", "-loglevel", "error", "-f", "lavfi", "-i", "color=c=red:size=8x8", "-frames:v", "1", output], TimeSpan.FromSeconds(30));

        var result = await new ProcessRunner().RunAsync(request, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.StandardError);
        Assert.True(File.Exists(output));
    }
}
