using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Infrastructure.Frames;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

/// <summary>
/// M4b acceptance: frames from the Frame viewer are the exact frames of the file. Each is compared byte for byte with the same frame
/// extracted independently: decoded from the start and picked by its decoding count (<c>select=eq(n,k)</c>), with the same conversion.
/// </summary>
public class FrameViewerTests
{
    private static readonly string Ffmpeg = Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe");

    private static string Asset(string name) => Path.Combine(TestEnvironment.AssetsDir, name);

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static Task<ToolPaths?> Tools(CancellationToken _) => Task.FromResult<ToolPaths?>(new ToolPaths(TestEnvironment.FfmpegDir));

    private static async Task<IFrameSource> OpenAsync(string asset, RecordingLog? log = null)
    {
        var opened = await new FfmpegFrameService(new ProcessRunner(), Tools, log ?? new RecordingLog()).OpenAsync(Asset(asset), Token);
        Assert.Null(opened.Error);
        return opened.Source!;
    }

    private static async Task<byte[]> ReferenceAsync(string asset, int frame, PixelSize size, string format = "bgra", string flags = "bicubic+accurate_rnd+full_chroma_int")
    {
        var result = await RawAsync(
            ["-v", "error", "-i", "file:" + Asset(asset), "-map", "0:v:0",
             "-vf", string.Create(CultureInfo.InvariantCulture, $"select=eq(n\\,{frame}),scale={size.Width}:{size.Height}:flags={flags},setsar=1,format={format}"),
             "-fps_mode", "passthrough", "-frames:v", "1", "-f", "rawvideo", "pipe:1"]);
        return result;
    }

    /// <summary>Runs ffmpeg and returns its binary stdout.</summary>
    private static async Task<byte[]> RawAsync(IReadOnlyList<string> arguments)
    {
        var start = new ProcessStartInfo(Ffmpeg) { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
        foreach (var argument in arguments)
        {
            start.ArgumentList.Add(argument);
        }

        using var process = Process.Start(start)!;
        var error = process.StandardError.ReadToEndAsync(Token);
        using var output = new MemoryStream();
        await process.StandardOutput.BaseStream.CopyToAsync(output, Token);
        await process.WaitForExitAsync(Token);
        Assert.True(process.ExitCode == 0, await error);
        return output.ToArray();
    }

    private static async Task<int> CountFramesAsync(string asset)
    {
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffprobe.exe"),
                ["-v", "error", "-select_streams", "v:0", "-count_frames", "-show_entries", "stream=nb_read_frames", "-of", "csv=p=0", "-i", "file:" + Asset(asset)],
                TimeSpan.FromSeconds(60)),
            Token);
        // A rotated file adds its side data after a comma: "25,".
        return int.Parse(result.StandardOutput.Trim().Split('\n')[0].Trim().TrimEnd(','), CultureInfo.InvariantCulture);
    }

    private static async Task AssertFrameAsync(IFrameSource source, FrameIndex index, string asset, int frame, double? cacheFrom = null)
    {
        var size = source.Info.DisplaySize;
        var decoded = await source.GetFrameAsync(index.TimeOf(frame), cacheFrom, size, Token);
        Assert.NotNull(decoded);
        Assert.Equal(index.Find(decoded.Time), frame);
        var expected = await ReferenceAsync(asset, frame, size);
        Assert.True(expected.AsSpan().SequenceEqual(decoded.Pixels), $"{asset}: frame {frame + 1} differs from the independent extraction.");
    }

    [Theory]
    [InlineData("h264_long_gop.mp4")]
    [InlineData("hevc_aac.mp4")]
    [InlineData("h264_vfr.mp4")]
    [InlineData("prores_422.mov")]
    [InlineData("hap_alpha.mov")]
    [InlineData("vp9.webm")]
    [InlineData("h264_start_offset.ts")]
    [InlineData("h264_rotated90.mp4")]
    [InlineData("h264_sar_16x15.mp4")]
    [InlineData("prores_alpha_ramp.mov")]
    [InlineData("h264_10bit.mp4")]
    public async Task First_last_and_steps_both_ways_are_the_exact_frames(string asset)
    {
        using var source = await OpenAsync(asset);
        var index = await source.ReadIndexAsync(null, Token);

        Assert.True(index.IsComplete);
        Assert.Equal(await CountFramesAsync(asset), index.Count);
        var last = index.Count - 1;
        var middle = index.Count / 2;

        await AssertFrameAsync(source, index, asset, 0);
        await AssertFrameAsync(source, index, asset, 1);
        await AssertFrameAsync(source, index, asset, last);
        await AssertFrameAsync(source, index, asset, last - 1);
        await AssertFrameAsync(source, index, asset, middle);
        await AssertFrameAsync(source, index, asset, middle + 1);
        await AssertFrameAsync(source, index, asset, middle + 2);
        await AssertFrameAsync(source, index, asset, middle - 1);
        await AssertFrameAsync(source, index, asset, 0);
    }

    [Fact]
    public async Task Stepping_back_on_a_long_gop_decodes_once_and_then_answers_from_the_cache()
    {
        const string asset = "h264_long_gop.mp4";
        using var source = await OpenAsync(asset);
        var index = await source.ReadIndexAsync(null, Token);
        var frameSource = (FfmpegFrameSource)source;
        var last = index.Count - 1;

        await AssertFrameAsync(source, index, asset, last);
        var started = frameSource.DecodersStarted;
        for (var frame = last - 1; frame >= last - 10; frame--)
        {
            await AssertFrameAsync(source, index, asset, frame, cacheFrom: index.TimeOf(Math.Max(0, frame - 15)));
        }

        Assert.Equal(started + 1, frameSource.DecodersStarted);
    }

    [Fact]
    public async Task Stepping_forward_reads_on_without_a_new_decoder()
    {
        const string asset = "h264_long_gop.mp4";
        using var source = await OpenAsync(asset);
        var index = await source.ReadIndexAsync(null, Token);
        var frameSource = (FfmpegFrameSource)source;

        await AssertFrameAsync(source, index, asset, 40);
        var started = frameSource.DecodersStarted;
        for (var frame = 41; frame <= 50; frame++)
        {
            await AssertFrameAsync(source, index, asset, frame);
        }

        Assert.Equal(started, frameSource.DecodersStarted);
    }

    [Fact]
    public async Task A_time_past_the_end_gives_the_last_frame()
    {
        using var source = await OpenAsync("h264_long_gop.mp4");
        var index = await source.ReadIndexAsync(null, Token);

        var frame = await source.GetFrameAsync(index.TimeOf(index.Count - 1) + 50, null, source.Info.DisplaySize, Token);

        Assert.NotNull(frame);
        Assert.Equal(index.Count - 1, index.Find(frame.Time));
    }

    [Fact]
    public async Task A_still_image_has_one_frame()
    {
        using var source = await OpenAsync("image_alpha_ramp.png");
        var index = await source.ReadIndexAsync(null, Token);

        Assert.Equal(1, index.Count);
        await AssertFrameAsync(source, index, "image_alpha_ramp.png", 0);
        Assert.True(source.Info.AlphaModesAvailable);
    }

    [Fact]
    public async Task Alpha_modes_are_only_for_files_with_alpha()
    {
        using var opaque = await OpenAsync("h264_no_audio.mp4");
        using var alpha = await OpenAsync("prores_alpha_ramp.mov");

        Assert.False(opaque.Info.AlphaModesAvailable);
        Assert.True(alpha.Info.AlphaModesAvailable);
    }

    [Fact]
    public async Task Preview_gives_a_small_frame_near_the_time_quickly()
    {
        using var source = await OpenAsync("h264_start_offset.ts");
        var index = await source.ReadIndexAsync(null, Token);
        var size = new PixelSize(80, 45);

        var preview = await source.GetPreviewAsync(index.TimeOf(30), size, Token);

        Assert.NotNull(preview);
        Assert.Equal(size.Bytes, preview.Pixels.Length);
        // A keyframe near the time: MPEG-TS seeks can land on the next one (measured: 2.92 s for 2.68 s, GOP 0.48 s).
        Assert.InRange(preview.Time, index.TimeOf(30) - 1, index.TimeOf(30) + 1);
        Assert.NotNull(index.Find(preview.Time));
    }

    [Fact]
    public async Task A_cancelled_request_stops_and_the_next_one_still_works()
    {
        const string asset = "h264_long_gop.mp4";
        using var source = await OpenAsync(asset);
        var index = await source.ReadIndexAsync(null, Token);
        using var cancel = new CancellationTokenSource();
        await cancel.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => source.GetFrameAsync(index.TimeOf(80), null, source.Info.DisplaySize, cancel.Token));
        await AssertFrameAsync(source, index, asset, 80);
    }

    [Fact]
    public async Task The_index_reports_what_is_settled_and_ends_complete()
    {
        using var source = await OpenAsync("h264_long_gop.mp4");
        var reports = new ConcurrentQueue<FrameIndex>();

        var index = await source.ReadIndexAsync(new SyncProgress<FrameIndex>(reports.Enqueue), Token);

        Assert.True(reports.Last().IsComplete);
        Assert.All(reports, r => Assert.True(r.Count <= index.Count));
    }

    [Fact]
    public async Task A_file_without_picture_cannot_be_opened_and_says_why()
    {
        var opened = await new FfmpegFrameService(new ProcessRunner(), Tools, new RecordingLog()).OpenAsync(Asset("audio_only.mp3"), Token);

        Assert.Null(opened.Source);
        Assert.Equal("This file has no picture to show.", opened.Error);
    }

    // --- PNG export ---

    private static FfmpegFrameExporter Exporter(RecordingLog? log = null) => new(new ProcessRunner(), Tools, log ?? new RecordingLog());

    private static async Task<FrameExportSide> SideAsync(string asset, int frame)
    {
        using var source = await OpenAsync(asset);
        var index = await source.ReadIndexAsync(null, Token);
        var decoded = await source.GetFrameAsync(index.TimeOf(frame), null, source.Info.DisplaySize, Token);
        return new FrameExportSide(source.Path, source.Info, frame + 1, decoded!.Time, decoded.Seek);
    }

    /// <summary>Width, height, bit depth and colour type (2 RGB, 6 RGBA) from the PNG header.</summary>
    private static (int Width, int Height, int Depth, int ColourType) PngHeader(string file)
    {
        var bytes = File.ReadAllBytes(file);
        return (BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)), BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)), bytes[24], bytes[25]);
    }

    [Fact]
    public async Task Export_writes_the_exact_frame_in_the_source_folder_name_and_size()
    {
        using var temp = new TempFolder();
        var side = await SideAsync("h264_long_gop.mp4", 57);

        var result = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, side, null, temp.Path, null), Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal(temp.Combine("h264_long_gop_f000058.png"), result.File);
        Assert.Equal((160, 90, 8, 2), PngHeader(result.File!));
        var written = await RawAsync(["-v", "error", "-i", "file:" + result.File, "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1"]);
        Assert.Equal(await ReferenceAsync("h264_long_gop.mp4", 57, new PixelSize(160, 90), "rgb24", "lanczos+accurate_rnd+full_chroma_int"), written);
        Assert.Empty(Directory.GetFiles(temp.Path, ".sad-*"));
    }

    [Theory]
    [InlineData("h264_rotated90.mp4", 90, 160, 8, 2)]
    [InlineData("h264_sar_16x15.mp4", 171, 90, 8, 2)]
    [InlineData("h264_10bit.mp4", 160, 90, 16, 2)]
    [InlineData("prores_alpha_ramp.mov", 160, 92, 16, 6)]
    [InlineData("image_alpha_ramp.png", 160, 92, 8, 6)]
    public async Task Export_has_the_displayed_size_the_bit_depth_and_the_alpha_of_the_source(string asset, int width, int height, int depth, int colourType)
    {
        using var temp = new TempFolder();
        var side = await SideAsync(asset, 0);

        var result = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, side, null, temp.Path, null), Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.Equal((width, height, depth, colourType), PngHeader(result.File!));
    }

    [Fact]
    public async Task Alpha_is_kept_with_its_real_values()
    {
        using var temp = new TempFolder();
        var side = await SideAsync("image_alpha_ramp.png", 0);

        var result = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, side, null, temp.Path, null), Token);
        var rgba = await RawAsync(["-v", "error", "-i", "file:" + result.File, "-f", "rawvideo", "-pix_fmt", "rgba", "pipe:1"]);

        Assert.Equal(0, rgba[3]);
        Assert.True(rgba[(159 * 4) + 3] > 250);
    }

    [Fact]
    public async Task Export_never_overwrites_and_never_changes_the_source()
    {
        using var temp = new TempFolder();
        var source = temp.Combine("clip.mp4");
        File.Copy(Asset("h264_no_audio.mp4"), source);
        var before = Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source)));
        File.WriteAllText(temp.Combine("clip_f000001.png"), "keep me");
        using var opened = (await new FfmpegFrameService(new ProcessRunner(), Tools, new RecordingLog()).OpenAsync(source, Token)).Source!;
        var index = await opened.ReadIndexAsync(null, Token);
        var frame = await opened.GetFrameAsync(index.TimeOf(0), null, opened.Info.DisplaySize, Token);
        var side = new FrameExportSide(source, opened.Info, 1, frame!.Time, frame.Seek);

        var first = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, side, null, temp.Path, null), Token);
        var second = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, side, null, temp.Path, null), Token);

        Assert.Equal(temp.Combine("clip_f000001_2.png"), first.File);
        Assert.Equal(temp.Combine("clip_f000001_3.png"), second.File);
        Assert.Equal("keep me", File.ReadAllText(temp.Combine("clip_f000001.png")));
        Assert.Equal(before, Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(source))));
    }

    [Fact]
    public async Task A_path_with_accents_commas_and_percent_is_read_and_exported_as_named()
    {
        using var temp = new TempFolder();
        var folder = temp.Combine("100% été, 'final'");
        Directory.CreateDirectory(folder);
        var source = Path.Combine(folder, "Vidéo d'été, take %d (1).png");
        File.Copy(Asset("image_alpha_ramp.png"), source);
        File.Copy(Asset("image.png"), Path.Combine(folder, "Vidéo d'été, take 1 (1).png"));
        using var opened = (await new FfmpegFrameService(new ProcessRunner(), Tools, new RecordingLog()).OpenAsync(source, Token)).Source!;
        var index = await opened.ReadIndexAsync(null, Token);
        var frame = await opened.GetFrameAsync(index.TimeOf(0), null, opened.Info.DisplaySize, Token);

        var result = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, new FrameExportSide(source, opened.Info, 1, frame!.Time, frame.Seek), null, folder, null), Token);

        Assert.Equal(new PixelSize(160, 92), opened.Info.DisplaySize);
        Assert.Equal(Path.Combine(folder, "Vidéo d'été, take %d (1)_f000001.png"), result.File);
        Assert.Equal((160, 92, 8, 6), PngHeader(result.File!));
    }

    [Fact]
    public async Task A_custom_size_is_used_as_given()
    {
        using var temp = new TempFolder();
        var side = await SideAsync("h264_no_audio.mp4", 3);
        var size = LockedAspect.FromWidth(new PixelSize(160, 90), 1000);

        var result = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, side, null, temp.Path, size), Token);

        Assert.Equal((1000, 563, 8, 2), PngHeader(result.File!));
    }

    [Fact]
    public async Task Composites_have_the_sizes_of_the_spec_and_a_file_against_itself_is_black()
    {
        using var temp = new TempFolder();
        var a = await SideAsync("h264_no_audio.mp4", 10);
        var b = await SideAsync("h264_rotated90.mp4", 12);
        var same = await SideAsync("h264_no_audio.mp4", 10);
        var exporter = Exporter();

        var sbs = await exporter.ExportAsync(new FrameExportRequest(FrameExportKind.SideBySide, a, b, temp.Path, null), Token);
        var diff = await exporter.ExportAsync(new FrameExportRequest(FrameExportKind.Difference, a, b, temp.Path, null), Token);
        var scaled = await exporter.ExportAsync(new FrameExportRequest(FrameExportKind.SideBySide, a, b, temp.Path, new PixelSize(422, 180)), Token);
        var self = await exporter.ExportAsync(new FrameExportRequest(FrameExportKind.Difference, a, same, temp.Path, null), Token);

        Assert.Equal(temp.Combine("h264_no_audio_vs_h264_rotated90_f000011-000013_sbs.png"), sbs.File);
        Assert.Equal((211, 90, 8, 2), PngHeader(sbs.File!));
        Assert.Equal(temp.Combine("h264_no_audio_vs_h264_rotated90_f000011-000013_diff.png"), diff.File);
        Assert.Equal((160, 90, 8, 2), PngHeader(diff.File!));
        Assert.Equal((422, 180, 8, 2), PngHeader(scaled.File!));
        var black = await RawAsync(["-v", "error", "-i", "file:" + self.File, "-f", "rawvideo", "-pix_fmt", "rgb24", "pipe:1"]);
        Assert.All(black, value => Assert.Equal(0, value));
    }

    [Theory]
    [InlineData("image_alpha_ramp.png", 8, 0)]
    [InlineData("prores_alpha_ramp.mov", 16, 0)]
    public async Task Alpha_mask_export_is_the_alpha_as_grey(string asset, int depth, int colourType)
    {
        // Decision M4b-15: what the Alpha mask view shows, transparent black and opaque white, with the depth of the source.
        using var temp = new TempFolder();
        var side = await SideAsync(asset, 0);

        var result = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, side, null, temp.Path, null, AlphaMask: true), Token);

        Assert.True(result.Succeeded, result.Error);
        Assert.EndsWith("_alpha.png", result.File, StringComparison.Ordinal);
        var header = PngHeader(result.File!);
        Assert.Equal((depth, colourType), (header.Depth, header.ColourType));
        var grey = await RawAsync(["-v", "error", "-i", "file:" + result.File, "-f", "rawvideo", "-pix_fmt", "gray", "pipe:1"]);
        Assert.True(grey[0] < 5);
        Assert.True(grey[159] > 250);
    }

    [Fact]
    public async Task Alpha_mask_of_an_opaque_file_is_white_and_composites_work()
    {
        using var temp = new TempFolder();
        var opaque = await SideAsync("h264_no_audio.mp4", 0);
        var alpha = await SideAsync("prores_alpha_ramp.mov", 0);

        var single = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, opaque, null, temp.Path, null, AlphaMask: true), Token);
        var sbs = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.SideBySide, opaque, alpha, temp.Path, null, AlphaMask: true), Token);
        var diff = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.Difference, opaque, alpha, temp.Path, null, AlphaMask: true), Token);

        Assert.True(single.Succeeded, single.Error);
        Assert.True(sbs.Succeeded, sbs.Error);
        Assert.True(diff.Succeeded, diff.Error);
        var grey = await RawAsync(["-v", "error", "-i", "file:" + single.File, "-f", "rawvideo", "-pix_fmt", "gray", "pipe:1"]);
        Assert.All(grey, v => Assert.Equal(255, v));
        Assert.Equal(0, PngHeader(sbs.File!).ColourType);
        Assert.EndsWith("_diff_alpha.png", diff.File, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_composite_with_alpha_is_rgba()
    {
        using var temp = new TempFolder();
        var a = await SideAsync("h264_no_audio.mp4", 0);
        var b = await SideAsync("prores_alpha_ramp.mov", 0);

        var sbs = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.SideBySide, a, b, temp.Path, null), Token);

        Assert.True(sbs.Succeeded, sbs.Error);
        Assert.Equal(6, PngHeader(sbs.File!).ColourType);
    }

    [Fact]
    public async Task A_folder_that_cannot_be_written_is_refused_with_a_reason()
    {
        using var temp = new TempFolder();
        var side = await SideAsync("h264_no_audio.mp4", 0);
        var missing = temp.Combine("missing");

        Assert.False(await Exporter().CanWriteAsync(missing, Token));
        Assert.True(await Exporter().CanWriteAsync(temp.Path, Token));
        var result = await Exporter().ExportAsync(new FrameExportRequest(FrameExportKind.OneFile, side, null, missing, null), Token);
        Assert.Equal("This folder cannot be written to. Choose another folder.", result.Error);
    }

    /// <summary>Progress that calls back on the reporting thread (no synchronization context in tests).</summary>
    private sealed class SyncProgress<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }

    internal sealed class RecordingLog : IAppLog
    {
        public ConcurrentQueue<string> Lines { get; } = new();

        public void Write(LogLevel level, string message, Exception? exception = null) => Lines.Enqueue($"{level}: {message}");
    }
}
