using System.Diagnostics;
using System.Text.Json;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Pixelmap;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Integration.Tests;

/// <summary>M5b acceptance: exported PNGs verified with ffprobe (size, pixel format); a 16384 x 16384 export stays within a bounded memory budget.</summary>
public class PatternExportTests
{
    private static PatternFileExporter Exporter() => new(new PhysicalFileSystem(), new WindowsDiskSpace(), new MemoryLog());

    private static LedCanvas Canvas(params LedDisplayLayout[] displays) => LedCanvas.Build(new LedCanvasLayout { Displays = [.. displays] });

    private static async Task<JsonElement> VideoStream(string path)
    {
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffprobe.exe"), ["-v", "error", "-print_format", "json", "-show_streams", "file:" + path], TimeSpan.FromSeconds(60)),
            TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.StandardError);
        using var json = JsonDocument.Parse(result.StandardOutput);
        return json.RootElement.GetProperty("streams")[0].Clone();
    }

    [Fact]
    public async Task Exported_display_png_has_the_display_size_and_8_bit_rgb()
    {
        using var temp = new TempFolder();
        var canvas = Canvas(new LedDisplayLayout { Name = "Test wall", Columns = 5, Rows = 3 });
        var path = temp.Combine(canvas.Selected.DefaultFileName);

        var result = await Exporter().ExportAsync(canvas.Scene(LedSceneKind.Display), path, false, null, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal("Test wall_640x384.png", Path.GetFileName(path));
        var stream = await VideoStream(path);
        Assert.Equal("png", stream.GetProperty("codec_name").GetString());
        Assert.Equal("rgb24", stream.GetProperty("pix_fmt").GetString());
        Assert.Equal(640, stream.GetProperty("width").GetInt32());
        Assert.Equal(384, stream.GetProperty("height").GetInt32());
        Assert.Equal([Path.GetFileName(path)], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Exported_canvas_holds_the_displays_side_by_side_and_a_transparent_scene_gives_rgba()
    {
        using var temp = new TempFolder();
        var canvas = Canvas(new LedDisplayLayout { Name = "Left", Columns = 2, Rows = 2 }, new LedDisplayLayout { Name = "Right", Columns = 3, Rows = 1 });
        Assert.Equal((640, 256), (canvas.Width, canvas.Height));
        var opaque = temp.Combine(canvas.DefaultFileName);
        var scene = canvas.Scene(LedSceneKind.Canvas);
        Assert.True((await Exporter().ExportAsync(scene, opaque, false, null, TestContext.Current.CancellationToken)).Succeeded);
        var clearPath = temp.Combine("clear.png");
        Assert.True((await Exporter().ExportAsync(scene with { Transparent = true }, clearPath, false, null, TestContext.Current.CancellationToken)).Succeeded);

        Assert.Equal("Canvas_640x256.png", Path.GetFileName(opaque));
        var stream = await VideoStream(opaque);
        Assert.Equal("rgb24", stream.GetProperty("pix_fmt").GetString());
        Assert.Equal(640, stream.GetProperty("width").GetInt32());
        var alpha = await VideoStream(clearPath);
        Assert.Equal("rgba", alpha.GetProperty("pix_fmt").GetString());
        Assert.Equal(256, alpha.GetProperty("height").GetInt32());
    }

    [Fact]
    public async Task Logos_are_written_into_the_exported_png()
    {
        using var temp = new TempFolder();
        var red = new byte[40 * 20 * 4];
        for (var i = 0; i < red.Length; i += 4)
        {
            (red[i], red[i + 3]) = (255, 255);
        }

        var logo = new PatternImage(40, 20, red);
        var canvas = Canvas(new LedDisplayLayout
        {
            Columns = 2,
            Rows = 1,
            Background = DisplayBackground.Black,
            Overlays = new DisplayOverlays { Borders = false, Numbers = false, Name = false, Circle = false, Diagonals = false, Info = false },
            CornerLogo = new DisplayLogo { On = true, Path = "logo.png" },
        });
        var path = temp.Combine("logo.png");

        var result = await Exporter().ExportAsync(canvas.Scene(LedSceneKind.Display, new LedResources(null, _ => logo)), path, false, null, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(256, (await VideoStream(path)).GetProperty("width").GetInt32());

        // The top-left logo starts half a tile in (64, 64): ffmpeg crops one pixel there and one just outside.
        Assert.Equal([255, 0, 0], await Pixel(path, 64, 64));
        Assert.Equal([0, 0, 0], await Pixel(path, 63, 64));
    }

    private static async Task<byte[]> Pixel(string path, int x, int y)
    {
        var raw = path + $".{x}-{y}.raw";
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe"),
                ["-v", "error", "-y", "-i", "file:" + path, "-vf", $"crop=1:1:{x}:{y}", "-f", "rawvideo", "-pix_fmt", "rgb24", "file:" + raw], TimeSpan.FromSeconds(60)),
            TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.StandardError);
        return await File.ReadAllBytesAsync(raw, TestContext.Current.CancellationToken);
    }

    [Fact]
    public async Task An_existing_file_is_replaced_only_on_overwrite_and_rename_finds_a_free_name()
    {
        using var temp = new TempFolder();
        var scene = Canvas(new LedDisplayLayout { Columns = 1, Rows = 1 }).Scene(LedSceneKind.Display);
        var path = temp.Combine("wall.png");
        await File.WriteAllTextAsync(path, "keep me", TestContext.Current.CancellationToken);
        var exporter = Exporter();

        Assert.True(await exporter.ExistsAsync(path, TestContext.Current.CancellationToken));
        var refused = await exporter.ExportAsync(scene, path, false, null, TestContext.Current.CancellationToken);
        Assert.False(refused.Succeeded);
        Assert.Equal("keep me", await File.ReadAllTextAsync(path, TestContext.Current.CancellationToken));

        var free = await exporter.FreeNameAsync(path, TestContext.Current.CancellationToken);
        Assert.NotEqual(path, free);
        Assert.False(File.Exists(free));
        Assert.Equal(temp.Path, Path.GetDirectoryName(free));

        var replaced = await exporter.ExportAsync(scene, path, true, null, TestContext.Current.CancellationToken);
        Assert.True(replaced.Succeeded, replaced.Error);
        Assert.Equal("png", (await VideoStream(path)).GetProperty("codec_name").GetString());
        Assert.Single(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public async Task Cancel_leaves_no_file_behind()
    {
        using var temp = new TempFolder();
        var scene = Canvas(new LedDisplayLayout { Columns = 32, Rows = 32 }).Scene(LedSceneKind.Display); // 4096 x 4096
        using var cts = new CancellationTokenSource();
        var progress = new SyncProgress(p =>
        {
            if (p > 0.2)
            {
                cts.Cancel();
            }
        });

        var result = await Exporter().ExportAsync(scene, temp.Combine("big.png"), false, progress, cts.Token);

        Assert.True(result.Canceled);
        Assert.Empty(Directory.GetFiles(temp.Path));
    }

    [Fact]
    public async Task A_missing_or_unwritable_folder_is_reported_not_thrown()
    {
        var exporter = Exporter();
        var missing = Path.Combine(Path.GetTempPath(), "sad-tests", "missing-" + Guid.NewGuid().ToString("N"));

        Assert.False(await exporter.CanWriteAsync(missing, TestContext.Current.CancellationToken));
        var result = await exporter.ExportAsync(Canvas(new LedDisplayLayout()).Scene(LedSceneKind.Display), Path.Combine(missing, "x.png"), false, null, TestContext.Current.CancellationToken);
        Assert.False(result.Succeeded);
        Assert.NotNull(result.Error);
    }

    [Fact]
    public async Task Export_16384_square_stays_within_a_bounded_memory_budget()
    {
        using var temp = new TempFolder();
        var layout = new LedCanvasLayout
        {
            Numbering = TileNumbering.Serpentine,
            Displays =
            [
                new LedDisplayLayout
                {
                    Columns = 128,
                    Rows = 128,
                    Background = DisplayBackground.HueSweepHorizontal,
                },
            ],
        };
        LedCanvas.Build(layout).Scene(LedSceneKind.Canvas); // warm up
        var buildWatch = Stopwatch.StartNew();
        var canvas = LedCanvas.Build(layout);
        Assert.Equal((16384, 16384), (canvas.Width, canvas.Height));
        var scene = canvas.Scene(LedSceneKind.Canvas);
        buildWatch.Stop();
        var path = temp.Combine(canvas.DefaultFileName);

        GC.Collect();
        GC.WaitForPendingFinalizers();
        GC.Collect();
        var heapBefore = GC.GetTotalMemory(false);
        long peakHeap = heapBefore;
        var progress = new SyncProgress(_ => peakHeap = Math.Max(peakHeap, GC.GetTotalMemory(false)));
        var watch = Stopwatch.StartNew();

        var result = await Exporter().ExportAsync(scene, path, false, progress, TestContext.Current.CancellationToken);

        watch.Stop();
        Assert.True(result.Succeeded, result.Error);
        var growthMb = (peakHeap - heapBefore) / (1024.0 * 1024.0);
        var sizeMb = new FileInfo(path).Length / (1024.0 * 1024.0);
        var line = $"16384x16384 export: {watch.Elapsed.TotalSeconds:0.0} s, file {sizeMb:0.0} MB, managed heap growth at most {growthMb:0.0} MB, {scene.Shapes.Count} shapes, canvas and scene built in {buildWatch.Elapsed.TotalMilliseconds:0} ms";
        TestContext.Current.TestOutputHelper?.WriteLine(line);
        File.WriteAllText(Path.Combine(TestEnvironment.ArtifactsDir, "pixelmap-16k-export.txt"), line + Environment.NewLine);

        // The whole image would be 1 GB as RGBA: a band renderer must stay far below that.
        Assert.True(growthMb < 128, line);

        // ffmpeg refuses pictures over about 268 million pixels ("Picture size 16384x16384 is invalid", also for its own color source),
        // so the maximum size is checked here by reading the PNG as a stream; ffprobe checks the largest size it can open below.
        CheckPngStream(path, 16384, 16384);
    }

    [Fact]
    public async Task Export_16384_wide_is_read_by_ffprobe()
    {
        using var temp = new TempFolder();
        var canvas = Canvas(new LedDisplayLayout { Columns = 128, Rows = 64 });
        var path = temp.Combine(canvas.Selected.DefaultFileName);

        var result = await Exporter().ExportAsync(canvas.Scene(LedSceneKind.Display), path, false, null, TestContext.Current.CancellationToken);

        Assert.True(result.Succeeded, result.Error);
        var stream = await VideoStream(path);
        Assert.Equal(16384, stream.GetProperty("width").GetInt32());
        Assert.Equal(8192, stream.GetProperty("height").GetInt32());
        Assert.Equal("rgb24", stream.GetProperty("pix_fmt").GetString());
    }

    /// <summary>Reads a PNG without holding the image: signature, IHDR (size, 8-bit RGB), every CRC, and exactly height rows after inflating.</summary>
    private static void CheckPngStream(string path, int width, int height)
    {
        var data = File.ReadAllBytes(path);
        Assert.True(data.AsSpan(0, 8).SequenceEqual(new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }));
        using var idat = new MemoryStream();
        var pos = 8;
        var sawEnd = false;
        while (pos < data.Length)
        {
            var length = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
            var type = System.Text.Encoding.ASCII.GetString(data, pos + 4, 4);
            var crc = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos + 8 + length));
            Assert.Equal(Crc(data.AsSpan(pos + 4, length + 4)), crc);
            if (type == "IHDR")
            {
                Assert.Equal(width, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos + 8)));
                Assert.Equal(height, System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos + 12)));
                Assert.Equal(8, data[pos + 16]);
                Assert.Equal(2, data[pos + 17]);
            }
            else if (type == "IDAT")
            {
                idat.Write(data, pos + 8, length);
            }
            else if (type == "IEND")
            {
                sawEnd = true;
            }

            pos += 12 + length;
        }

        Assert.True(sawEnd);
        idat.Position = 0;
        using var z = new System.IO.Compression.ZLibStream(idat, System.IO.Compression.CompressionMode.Decompress);
        var row = new byte[(width * 3) + 1];
        for (var y = 0; y < height; y++)
        {
            z.ReadExactly(row);
            Assert.InRange(row[0], 0, 4);
        }

        Assert.Equal(0, z.Read(row, 0, 1));
    }

    private static uint Crc(ReadOnlySpan<byte> bytes)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var b in bytes)
        {
            crc ^= b;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }

    private sealed class SyncProgress(Action<double> report) : IProgress<double>
    {
        public void Report(double value) => report(value);
    }
}
