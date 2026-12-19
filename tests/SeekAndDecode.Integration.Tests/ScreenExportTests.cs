using System.Diagnostics;
using System.Text.Json;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Pixelmap;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Integration.Tests;

/// <summary>M5c acceptance: Screen Builder canvas, projector crops and blend masks written to disk and verified with ffprobe (spec/56).</summary>
public class ScreenExportTests
{
    private static PatternFileExporter Exporter() => new(new PhysicalFileSystem(), new WindowsDiskSpace(), new MemoryLog());

    private static async Task<JsonElement> VideoStream(string path)
    {
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffprobe.exe"), ["-v", "error", "-print_format", "json", "-show_streams", "file:" + path], TimeSpan.FromSeconds(60)),
            TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.StandardError);
        using var json = JsonDocument.Parse(result.StandardOutput);
        return json.RootElement.GetProperty("streams")[0].Clone();
    }

    private static async Task<byte[]> RawFrame(string path, string pixFmt)
    {
        var raw = path + "." + pixFmt;
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe"),
                ["-v", "error", "-i", "file:" + path, "-f", "rawvideo", "-pix_fmt", pixFmt, "-y", "file:" + raw], TimeSpan.FromSeconds(60)),
            TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.StandardError);
        var bytes = await File.ReadAllBytesAsync(raw, TestContext.Current.CancellationToken);
        File.Delete(raw);
        return bytes;
    }

    [Fact]
    public async Task Canvas_crops_and_masks_have_their_sizes_and_pixel_formats()
    {
        using var temp = new TempFolder();
        var canvas = ScreenCanvas.Build(new ScreenLayout { Name = "Hall", Columns = 2, Rows = 2, ProjectorWidth = 640, ProjectorHeight = 360, OverlapH = 96, OverlapV = 54 });
        var scene = canvas.Scene();
        var exporter = Exporter();
        var ct = TestContext.Current.CancellationToken;

        var canvasPath = temp.Combine(canvas.CanvasFileName);
        Assert.True((await exporter.ExportAsync(scene, canvasPath, false, null, ct)).Succeeded);
        for (var i = 0; i < canvas.Projectors.Count; i++)
        {
            var crop = await exporter.ExportAsync(canvas.CropPng(scene, i), temp.Combine(canvas.ProjectorFileName(i)), false, null, ct);
            Assert.True(crop.Succeeded, crop.Error);
            var mask = await exporter.ExportAsync(canvas.MaskPng(i), temp.Combine(canvas.MaskFileName(i)), false, null, ct);
            Assert.True(mask.Succeeded, mask.Error);
        }

        Assert.Equal(
            ["Hall_1184x666.png", "Hall_P01.png", "Hall_P01_mask.png", "Hall_P02.png", "Hall_P02_mask.png", "Hall_P03.png", "Hall_P03_mask.png", "Hall_P04.png", "Hall_P04_mask.png"],
            Directory.GetFiles(temp.Path).Select(Path.GetFileName).Order(StringComparer.Ordinal));
        var c = await VideoStream(canvasPath);
        Assert.Equal(("rgb24", 1184, 666), (c.GetProperty("pix_fmt").GetString(), c.GetProperty("width").GetInt32(), c.GetProperty("height").GetInt32()));
        var p = await VideoStream(temp.Combine("Hall_P04.png"));
        Assert.Equal(("rgb24", 640, 360), (p.GetProperty("pix_fmt").GetString(), p.GetProperty("width").GetInt32(), p.GetProperty("height").GetInt32()));
        var m = await VideoStream(temp.Combine("Hall_P04_mask.png"));
        Assert.Equal(("gray", 640, 360), (m.GetProperty("pix_fmt").GetString(), m.GetProperty("width").GetInt32(), m.GetProperty("height").GetInt32()));
    }

    [Fact]
    public async Task A_crop_holds_the_canvas_pixels_under_its_projector_and_a_mask_the_ramp()
    {
        using var temp = new TempFolder();
        var canvas = ScreenCanvas.Build(new ScreenLayout { Columns = 2, Rows = 1, ProjectorWidth = 320, ProjectorHeight = 180, OverlapH = 64, Curve = BlendCurve.Linear });
        var scene = canvas.Scene();
        var ct = TestContext.Current.CancellationToken;
        var canvasPath = temp.Combine("canvas.png");
        var cropPath = temp.Combine("p2.png");
        var maskPath = temp.Combine("p2_mask.png");
        Assert.True((await Exporter().ExportAsync(scene, canvasPath, false, null, ct)).Succeeded);
        Assert.True((await Exporter().ExportAsync(canvas.CropPng(scene, 1), cropPath, false, null, ct)).Succeeded);
        Assert.True((await Exporter().ExportAsync(canvas.MaskPng(1), maskPath, false, null, ct)).Succeeded);

        var whole = await RawFrame(canvasPath, "rgb24");
        var crop = await RawFrame(cropPath, "rgb24");
        var mask = await RawFrame(maskPath, "gray");

        Assert.Equal(576 * 180 * 3, whole.Length);
        for (var y = 0; y < 180; y += 7)
        {
            for (var x = 0; x < 320; x += 5)
            {
                var a = ((y * 576) + 256 + x) * 3;
                var b = ((y * 320) + x) * 3;
                Assert.True(whole.AsSpan(a, 3).SequenceEqual(crop.AsSpan(b, 3)), $"pixel {x},{y}");
            }
        }

        Assert.Equal(320 * 180, mask.Length);
        Assert.Equal(2, mask[0]); // (0.5 / 64) * 255 = 1.99
        Assert.Equal(253, mask[63]);
        Assert.Equal(255, mask[64]);
        Assert.Equal(255, mask[319]);
    }

    [Fact]
    public async Task Cancelled_mask_leaves_no_file_behind()
    {
        using var temp = new TempFolder();
        var canvas = ScreenCanvas.Build(new ScreenLayout { ProjectorWidth = 3840, ProjectorHeight = 2160, OverlapH = 600 });
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p > 0.2)
            {
                cts.Cancel();
            }
        });

        var result = await Exporter().ExportAsync(canvas.MaskPng(0), temp.Combine(canvas.MaskFileName(0)), false, progress, cts.Token);

        Assert.True(result.Canceled);
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public async Task A_16384_wide_screen_exports_in_bounded_memory()
    {
        using var temp = new TempFolder();
        var canvas = ScreenCanvas.Build(new ScreenLayout { Columns = 5, Rows = 2, ProjectorWidth = 3840, ProjectorHeight = 2160, OverlapH = 704, OverlapV = 400, CellSize = 128 });
        Assert.Equal((16384, 3920), (canvas.Width, canvas.Height));
        var scene = canvas.Scene();
        var path = temp.Combine(canvas.CanvasFileName);
        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapBefore = GC.GetTotalMemory(false);
        long peakHeap = heapBefore;
        var progress = new SyncProgress(_ => peakHeap = Math.Max(peakHeap, GC.GetTotalMemory(false)));
        var watch = Stopwatch.StartNew();

        var result = await Exporter().ExportAsync(scene, path, false, progress, TestContext.Current.CancellationToken);
        var canvasSeconds = watch.Elapsed.TotalSeconds;
        watch.Restart();
        var masks = 0;
        for (var i = 0; i < canvas.Projectors.Count; i++)
        {
            masks += (await Exporter().ExportAsync(canvas.MaskPng(i), temp.Combine(canvas.MaskFileName(i)), false, null, TestContext.Current.CancellationToken)).Succeeded ? 1 : 0;
        }

        watch.Stop();
        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(10, masks);
        var growthMb = (peakHeap - heapBefore) / (1024.0 * 1024.0);
        var line = $"Screen 16384x3920 export: canvas {canvasSeconds:0.0} s, {new FileInfo(path).Length / (1024.0 * 1024.0):0.0} MB, managed heap growth at most {growthMb:0.0} MB; " +
            $"10 masks 3840x2160 in {watch.Elapsed.TotalSeconds:0.0} s";
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        File.WriteAllText(Path.Combine(TestEnvironment.ArtifactsDir, "screen-16k-export.txt"), line + Environment.NewLine);
        Assert.True(growthMb < 128, line);
        var s = await VideoStream(path);
        Assert.Equal((16384, 3920), (s.GetProperty("width").GetInt32(), s.GetProperty("height").GetInt32()));
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
