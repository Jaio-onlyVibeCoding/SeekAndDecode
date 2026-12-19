using System.Diagnostics;
using System.Globalization;
using System.Text;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Infrastructure.Frames;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

/// <summary>
/// Measures how fast the Frame viewer steps and jumps on a 1080p long-GOP H.264 clip (spec/50, M4b acceptance). Opt-in because it takes time
/// and the numbers depend on the PC: set SAD_MEASURE_FRAMES=1. The results go to the test output and to frame-speed.txt in the temp folder.
/// </summary>
public class FrameViewerSpeedTests
{
    private static CancellationToken Token => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Stepping_and_jumping_on_1080p_long_gop()
    {
        Assert.SkipUnless(Environment.GetEnvironmentVariable("SAD_MEASURE_FRAMES") == "1", "Measurement only: set SAD_MEASURE_FRAMES=1");
        var folder = Path.Combine(Path.GetTempPath(), "sad-frame-speed");
        Directory.CreateDirectory(folder);
        var clip = Path.Combine(folder, "h264_1080p_gop250.mp4");
        if (!File.Exists(clip))
        {
            var made = await new ProcessRunner().RunAsync(
                new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe"),
                    ["-v", "error", "-y", "-f", "lavfi", "-i", "testsrc2=size=1920x1080:rate=25:duration=60", "-c:v", "libx264", "-preset", "veryfast",
                     "-g", "250", "-bf", "3", "-pix_fmt", "yuv420p", clip],
                    TimeSpan.FromMinutes(5)),
                Token);
            Assert.True(File.Exists(clip), made.StandardError);
        }

        var report = new StringBuilder();
        var watch = Stopwatch.StartNew();
        var opened = await new FfmpegFrameService(new ProcessRunner(), _ => Task.FromResult<ToolPaths?>(new ToolPaths(TestEnvironment.FfmpegDir)), new NullLog())
            .OpenAsync(clip, Token);
        using var source = opened.Source!;
        Line(report, "open", watch.Elapsed.TotalMilliseconds);

        watch.Restart();
        var index = await source.ReadIndexAsync(null, Token);
        Line(report, $"index of {index.Count} frames", watch.Elapsed.TotalMilliseconds);

        var size = new PixelSize(1920, 1080);
        watch.Restart();
        Assert.NotNull(await source.GetFrameAsync(index.TimeOf(0), null, size, Token));
        Line(report, "first frame", watch.Elapsed.TotalMilliseconds);

        var forward = new List<double>();
        for (var i = 1; i <= 50; i++)
        {
            watch.Restart();
            Assert.NotNull(await source.GetFrameAsync(index.TimeOf(i), null, size, Token));
            forward.Add(watch.Elapsed.TotalMilliseconds);
        }

        Summary(report, "step forward (50)", forward);

        // Into the middle of a GOP, then back: the first step back decodes from the keyframe, the next ones come from the back-fill.
        watch.Restart();
        Assert.NotNull(await source.GetFrameAsync(index.TimeOf(1200), null, size, Token));
        Line(report, "jump to frame 1201 (mid-GOP)", watch.Elapsed.TotalMilliseconds);
        var back = new List<double>();
        for (var i = 1199; i >= 1180; i--)
        {
            watch.Restart();
            Assert.NotNull(await source.GetFrameAsync(index.TimeOf(i), index.TimeOf(Math.Max(0, i - 12)), size, Token));
            back.Add(watch.Elapsed.TotalMilliseconds);
        }

        Summary(report, "step back (20)", back);

        var jumps = new List<double>();
        var random = new Random(7);
        for (var i = 0; i < 10; i++)
        {
            var frame = random.Next(index.Count);
            watch.Restart();
            Assert.NotNull(await source.GetFrameAsync(index.TimeOf(frame), null, size, Token));
            jumps.Add(watch.Elapsed.TotalMilliseconds);
        }

        Summary(report, "random jump (10)", jumps);

        var previews = new List<double>();
        for (var i = 0; i < 10; i++)
        {
            watch.Restart();
            Assert.NotNull(await source.GetPreviewAsync(random.NextDouble() * 59, new PixelSize(640, 360), Token));
            previews.Add(watch.Elapsed.TotalMilliseconds);
        }

        Summary(report, "timeline preview (10)", previews);

        TestContext.Current.SendDiagnosticMessage(report.ToString());
        await File.WriteAllTextAsync(Path.Combine(folder, "frame-speed.txt"), report.ToString(), Token);
    }

    private static void Line(StringBuilder report, string what, double ms) =>
        report.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{what}: {ms:0} ms"));

    private static void Summary(StringBuilder report, string what, List<double> ms)
    {
        var sorted = ms.Order().ToList();
        report.AppendLine(string.Create(CultureInfo.InvariantCulture, $"{what}: median {sorted[sorted.Count / 2]:0} ms, max {sorted[^1]:0} ms"));
    }

    private sealed class NullLog : IAppLog
    {
        public void Write(LogLevel level, string message, Exception? exception = null)
        {
        }
    }
}
