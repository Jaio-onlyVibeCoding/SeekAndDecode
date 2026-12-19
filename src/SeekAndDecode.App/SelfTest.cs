using Microsoft.Extensions.DependencyInjection;
using SeekAndDecode.App.Services;
using SeekAndDecode.App.Theme;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Settings.Transfer;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Infrastructure.Import;
using SeekAndDecode.Infrastructure.Frames;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Network;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Settings;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.App;

/// <summary>
/// `--selftest`: headless checks run by scripts/build.ps1 on the PUBLISHED exe (spec/80).
/// ffmpeg is prepared exactly as at a normal start (real cache folder); settings are exercised in a temporary folder
/// so the user's settings are never touched.
/// </summary>
internal static class SelfTest
{
    public static int Run(TextWriter output)
    {
        var failures = 0;
        void Report(string check, bool ok, string detail)
        {
            output.WriteLine($"selftest: {(ok ? "OK  " : "FAIL")} {check}: {detail}");
            if (!ok)
            {
                failures++;
            }
        }

        output.WriteLine($"Seek and Decode {AppInfo.Version} selftest: started");
        try
        {
            using var services = AppServices.Build(AppDataLocation.Default);
            var log = services.GetRequiredService<IAppLog>();
            log.Info($"Selftest started (version {AppInfo.Version}).");

            var payload = services.GetRequiredService<IToolPayloadSource>();
            Report("embedded ffmpeg package", payload.Manifest is not null || payload.ManifestError is null,
                payload.Manifest is { } m ? $"ffmpeg {m.Version} ({m.Build}), {m.Files.Count} files"
                : payload.ManifestError ?? "not embedded (development build)");

            var tools = services.GetRequiredService<IToolsService>().RefreshAsync(CancellationToken.None).GetAwaiter().GetResult();
            Report("ffmpeg extraction", tools.Preparation?.Succeeded == true,
                tools.Preparation?.Succeeded == true ? $"{tools.Preparation.Origin} -> {tools.Paths!.Folder}" : tools.Preparation?.Error ?? "unknown");
            if (tools.Report is { } report)
            {
                Report("ffmpeg version", report.FfmpegVersion is not null, report.FfmpegVersion ?? "missing");
                Report("ffprobe version", report.FfprobeVersion is not null, report.FfprobeVersion ?? "missing");
                Report("hap encoder + snappy", report.HapEncoder && report.Snappy, $"hap={report.HapEncoder}, snappy={report.Snappy}");
                Report("mpv", report.PlayerPresent, report.PlayerPresent ? "present" : "missing");
                Report("MediaInfo", report.MediaInfoPresent, report.MediaInfoPresent ? "present" : "missing");
            }

            CheckSettings(Report);
            CheckImport(Report);
            CheckAnalysis(Report, services.GetRequiredService<IMediaProber>(), services.GetRequiredService<FrameViewerServices>(), services.GetRequiredService<SeekAndDecode.Infrastructure.Conversion.RenderQueueService>(), tools.Paths);
            CheckTimecode(Report, services.GetRequiredService<SeekAndDecode.Infrastructure.Conversion.RenderQueueService>(), services.GetRequiredService<SeekAndDecode.Infrastructure.Ltc.ILtcFileReader>());
            CheckCredentialManager(Report);
            CheckPixelmapExport(Report, services);
            CheckScreenExport(Report, services);
            CheckMinigame(Report);
            try
            {
                CheckSidebarArtwork(Report);
            }
#pragma warning disable CA1031 // Reported as a failed check (e.g. native Skia missing) so the remaining checks still run
            catch (Exception ex)
#pragma warning restore CA1031
            {
                Report("sidebar artwork", false, ex.ToString());
            }

            var fileLog = services.GetRequiredService<FileAppLog>();
            log.Info("Selftest finished.");
            Report("log file", fileLog.LastError is null && File.Exists(fileLog.CurrentFile), fileLog.LastError ?? fileLog.CurrentFile);
        }
#pragma warning disable CA1031 // The selftest reports every failure instead of crashing
        catch (Exception ex)
#pragma warning restore CA1031
        {
            Report("unexpected exception", false, ex.ToString());
        }

        output.WriteLine(failures == 0 ? "selftest: PASSED" : $"selftest: FAILED ({failures} problem(s))");
        return failures == 0 ? 0 : 1;
    }

    /// <summary>Save, reload, corrupt and recover settings in a throw-away folder.</summary>
    private static void CheckSettings(Action<string, bool, string> report)
    {
        var root = Path.Combine(Path.GetTempPath(), "SeekAndDecode-selftest-" + Guid.NewGuid().ToString("N"));
        try
        {
            var location = new AppDataLocation(root);
            var log = new NullLog();
            var store = new SettingsStore(location, new PhysicalFileSystem(), log);
            var custom = AppSettings.Defaults with { Ui = new UiSettings { ConversionPanelHeight = 345 } };
            var saved = store.Save(AppSettings.Defaults) && store.Save(custom);
            var reloaded = new SettingsStore(location, new PhysicalFileSystem(), log).Load();
            report("settings save and load", saved && reloaded.Source == SettingsSource.Main && reloaded.Settings == custom, $"{reloaded.Source}");

            File.WriteAllText(location.SettingsFile, "{ corrupted");
            var recovered = new SettingsStore(location, new PhysicalFileSystem(), log).Load();
            report("settings corruption fallback", recovered.Source == SettingsSource.Backup && recovered.Settings == AppSettings.Defaults, $"{recovered.Source}");

            // File > Export / Import settings (spec/10): the transfer file on a real disk, read back, then only the theme imported
            var transferFile = new SettingsTransferFile(new PhysicalFileSystem(), log);
            var transferPath = Path.Combine(root, SettingsTransfer.FileName);
            var other = SettingsCodec.Normalize(AppSettings.Defaults with
            {
                Ui = new UiSettings { Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#2E7D32" }, ConversionPanelHeight = 600 },
                AllowOverwritingFiles = true,
            });
            var exportProblem = transferFile.Export(transferPath, other);
            var (text, readProblem) = transferFile.ReadText(transferPath);
            var reading = SettingsTransfer.Read(text, custom);
            var theme = reading.Groups.SelectMany(g => g.Items).Where(i => i.Id == "appearance/theme").ToList();
            var imported = SettingsTransfer.Apply(custom, theme);
            var transferOk = exportProblem is null && readProblem is null && reading.IsOk && theme.Count == 1
                && imported.Ui.Theme.CustomColor == "#2E7D32" && imported.Ui.ConversionPanelHeight == 345 && !imported.AllowOverwritingFiles
                && !File.Exists(transferPath + ".part");
            report("settings export and selective import", transferOk,
                $"{new FileInfo(transferPath).Length} bytes, {reading.Groups.Sum(g => g.Items.Count)} items, theme {imported.Ui.Theme.CustomColor}{((exportProblem ?? readProblem ?? reading.Problem) is { } problem ? "; " + problem : "")}");
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>
    /// The Screen Builder export of the published exe (spec/56): a 2x1 screen of 192x108 projectors with a 32 px overlap; the canvas, the crop of P1
    /// and the blend mask of P1 written through the real exporter and read back (size, PNG colour type, mask values at the edge and in the ramp).
    /// </summary>
    private static void CheckScreenExport(Action<string, bool, string> report, IServiceProvider services)
    {
        const string check = "pixelmap export (Screen Builder canvas, crop, mask)";
        var folder = Path.Combine(Path.GetTempPath(), "sad-selftest-screen-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var canvas = SeekAndDecode.Core.Pixelmap.ScreenCanvas.Build(new SeekAndDecode.Core.Pixelmap.ScreenLayout
            {
                Name = "Selftest",
                ProjectorWidth = 192,
                ProjectorHeight = 108,
                Columns = 2,
                Rows = 1,
                OverlapH = 32,
                OverlapV = 0,
            });
            if (!canvas.CanRender)
            {
                report(check, false, string.Join("; ", canvas.Problems.Select(p => p.Message)));
                return;
            }

            var exporter = new SeekAndDecode.Infrastructure.Pixelmap.PatternFileExporter(
                services.GetRequiredService<SeekAndDecode.Infrastructure.IO.IFileSystem>(), new SeekAndDecode.Infrastructure.IO.WindowsDiskSpace(), services.GetRequiredService<IAppLog>());
            var scene = canvas.Scene(SkiaGlyphSource.Instance);
            var files = new (string Path, SeekAndDecode.Core.Pixelmap.PatternPng Png, int Width, byte ColourType)[]
            {
                (Path.Combine(folder, canvas.CanvasFileName), SeekAndDecode.Core.Pixelmap.PatternPng.Of(scene), 352, 2),
                (Path.Combine(folder, canvas.ProjectorFileName(0)), canvas.CropPng(scene, 0), 192, 2),
                (Path.Combine(folder, canvas.MaskFileName(0)), canvas.MaskPng(0), 192, 0),
            };

            var ok = true;
            var details = new List<string>();
            foreach (var (path, png, width, colourType) in files)
            {
                var result = exporter.ExportAsync(png, path, false, null, CancellationToken.None).GetAwaiter().GetResult();
                var bytes = result.Succeeded ? File.ReadAllBytes(path) : [];
                var readBack = result.Succeeded ? SkiaLogoLoader.Load(path) : null;
                var fileOk = bytes.Length > 33 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G'
                    && System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)) == width
                    && System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)) == 108
                    && bytes[25] == colourType
                    && readBack is not null && readBack.Width == width && readBack.Height == 108;
                if (fileOk && colourType == 0)
                {
                    // P1 leaves the band at x 160..191: full light at the left edge, gamma 2.2 ramp inside (pixel 16 of 32: weight 1 - 16.5 / 32)
                    var expected = (int)Math.Round(255 * Math.Pow(1 - (16.5 / 32), 1 / 2.2));
                    int Grey(int x) => readBack!.Rgba[(54 * width + x) * 4];
                    fileOk = Grey(0) == 255 && Grey(159) == 255 && Math.Abs(Grey(176) - expected) <= 1 && Grey(191) < Grey(176);
                    details.Add(FormattableString.Invariant($"mask {Grey(0)}/{Grey(176)}/{Grey(191)}"));
                }

                ok &= fileOk;
                details.Add(FormattableString.Invariant($"{Path.GetFileName(path)} {(result.Succeeded ? bytes.Length + " bytes" : result.Error)}{(fileOk ? "" : " WRONG")}"));
            }

            ok &= Directory.GetFiles(folder).Length == files.Length;
            report(check, ok, string.Join(", ", details));
        }
#pragma warning disable CA1031 // Reported as a failed check
        catch (Exception ex)
#pragma warning restore CA1031
        {
            report(check, false, ex.ToString());
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// The Display Builder export of the published exe (spec/55): a small display rendered and written as a PNG through the real exporter
    /// (temporary name, rename), read back (signature and size), and no temporary file left.
    /// </summary>
    private static void CheckPixelmapExport(Action<string, bool, string> report, IServiceProvider services)
    {
        var folder = Path.Combine(Path.GetTempPath(), "sad-selftest-pixelmap-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var canvas = SeekAndDecode.Core.Pixelmap.LedCanvas.Build(new SeekAndDecode.Core.Pixelmap.LedCanvasLayout
            {
                Displays =
                [
                    new SeekAndDecode.Core.Pixelmap.LedDisplayLayout
                    {
                        Name = "Selftest",
                        Columns = 3,
                        Rows = 2,
                    },
                ],
            });
            var wall = canvas.Selected;
            var exporter = new SeekAndDecode.Infrastructure.Pixelmap.PatternFileExporter(
                services.GetRequiredService<SeekAndDecode.Infrastructure.IO.IFileSystem>(), new SeekAndDecode.Infrastructure.IO.WindowsDiskSpace(), services.GetRequiredService<IAppLog>());
            var path = Path.Combine(folder, wall.DefaultFileName);

            // The text in Arial through the native Skia library of the published exe (decision M5b-4).
            var scene = canvas.Scene(SeekAndDecode.Core.Pixelmap.LedSceneKind.Display, new SeekAndDecode.Core.Pixelmap.LedResources(SkiaGlyphSource.Instance, null));
            var inked = scene.Shapes.OfType<SeekAndDecode.Core.Pixelmap.GlyphRunShape>().SelectMany(r => r.Glyphs).Sum(g => g.Mask.Alpha.Count(a => a > 0));
            var result = exporter.ExportAsync(scene, path, false, null, CancellationToken.None).GetAwaiter().GetResult();
            var bytes = result.Succeeded ? File.ReadAllBytes(path) : [];

            // Read back with the logo decoder, which must work in the published exe too.
            var readBack = result.Succeeded ? SkiaLogoLoader.Load(path) : null;
            var ok = bytes.Length > 33 && bytes[1] == (byte)'P' && bytes[2] == (byte)'N' && bytes[3] == (byte)'G'
                && System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(16)) == 384
                && System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(bytes.AsSpan(20)) == 256
                && Directory.GetFiles(folder).Length == 1
                && inked > 100 && readBack is { Width: 384, Height: 256 };
            report("pixelmap export (Display Builder PNG)", ok, result.Succeeded
                ? FormattableString.Invariant($"{Path.GetFileName(path)}, {bytes.Length} bytes, {inked} text pixels in Arial, read back {readBack?.Width}x{readBack?.Height}")
                : result.Error ?? "failed");
        }
#pragma warning disable CA1031 // Reported as a failed check
        catch (Exception ex)
#pragma warning restore CA1031
        {
            report("pixelmap export (Display Builder PNG)", false, ex.ToString());
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
            }
        }
    }

    /// <summary>
    /// Renders the tile of the sidebar artwork (spec/25) at the usual scalings with the native Skia library of the published exe, and reports the
    /// render times (median of 3, after a warm-up). Fails only if rendering fails or the bitmap size is wrong; the time is reported
    /// against the 300 ms budget.
    /// </summary>
    /// <summary>
    /// The minigame process of the published exe (spec/90, decisions M6-8, M6-12): it starts with --minigame, draws its screen and beats; then
    /// it is ended. Checked also while the panel is hidden, so the framework stays ready for a future game.
    /// </summary>
    private static void CheckMinigame(Action<string, bool, string> report)
    {
        if (Environment.ProcessPath is not { } exe)
        {
            report("minigame process", false, "the path of the exe is unknown");
            return;
        }

        using var host = new SeekAndDecode.Infrastructure.Minigame.ChildProcessMinigameHost(exe) { NamedExeFolder = AppDataLocation.Default.MinigameFolder };
        using var frame = new ManualResetEventSlim();
        using var beat = new ManualResetEventSlim();
        SeekAndDecode.Core.Minigame.MinigameMessage? drawn = null;
        host.Received += (_, m) =>
        {
            if (m.Type == SeekAndDecode.Core.Minigame.MinigameMessage.Frame)
            {
                drawn = m;
                frame.Set();
            }
            else if (m.Type == SeekAndDecode.Core.Minigame.MinigameMessage.Heartbeat)
            {
                beat.Set();
            }
        };
        var watch = System.Diagnostics.Stopwatch.StartNew();
        var started = host.StartAsync(
            new SeekAndDecode.Core.Minigame.MinigameMessage { Type = SeekAndDecode.Core.Minigame.MinigameMessage.Start, Width = 300, Height = 500 },
            CancellationToken.None).GetAwaiter().GetResult();
        var ok = started && frame.Wait(TimeSpan.FromSeconds(10)) && beat.Wait(TimeSpan.FromSeconds(5));
        var pixels = new byte[300 * 500 * 4];
        ok &= drawn is { Width: 300, Height: 500 } && host.CopyFrame(drawn.X, 300, 500, pixels) && pixels.Any(b => b != 0);

        var name = "?";
        if (host.ProcessId is { } id)
        {
            using var child = System.Diagnostics.Process.GetProcessById(id);
            name = child.ProcessName;
        }

        ok &= name == Path.GetFileNameWithoutExtension(SeekAndDecode.Infrastructure.Minigame.MinigameExe.FileName);
        host.Shutdown();
        report("minigame process", ok, FormattableString.Invariant($"{name} started, first frame and heartbeat in {watch.ElapsedMilliseconds} ms"));
    }

    private static void CheckSidebarArtwork(Action<string, bool, string> report)
    {
        var rasterizer = new SkiaSidebarArtRasterizer();
        using (rasterizer.Render(1, 1.0, ThemeColors.Fallback, CancellationToken.None))
        {
        }

        (string Name, double Scale)[] sizes = [("@100%", 1.0), ("@150%", 1.5), ("@200%", 2.0)];
        foreach (var (name, scale) in sizes)
        {
            var times = new List<long>();
            var expected = SidebarArtRenderer.PixelSize(scale);
            var sizeOk = true;
            for (var i = 0; i < 3; i++)
            {
                var watch = System.Diagnostics.Stopwatch.StartNew();
                using var bitmap = rasterizer.Render((ulong)(i + 7), scale, ThemeColors.Fallback, CancellationToken.None);
                times.Add(watch.ElapsedMilliseconds);
                sizeOk &= bitmap.Width == expected.Width && bitmap.Height == expected.Height;
            }

            times.Sort();
            report($"sidebar artwork {name}", sizeOk,
                FormattableString.Invariant($"tile {expected.Width}x{expected.Height} px in {times[1]} ms (budget 300 ms)"));
        }
    }

    /// <summary>
    /// Real scan of a throw-away tree (spec/30): nested folders, an NFD name, an unsupported file and a junction loop back to the root,
    /// plus 5,000 files to report the scan time of the published exe.
    /// </summary>
    /// <summary>
    /// The Frame viewer pipeline of the published exe (spec/50): index, an exact frame, and a PNG export next to the clip that leaves the clip as it was.
    /// </summary>
    private static void CheckFrames(Action<string, bool, string> report, FrameViewerServices frames, string clip, string folder)
    {
        var before = new FileInfo(clip).Length;
        var opened = frames.Frames.OpenAsync(clip, CancellationToken.None).GetAwaiter().GetResult();
        if (opened.Source is not { } source)
        {
            report("frame viewer", false, opened.Error ?? "not opened");
            return;
        }

        using (source)
        {
            var index = source.ReadIndexAsync(null, CancellationToken.None).GetAwaiter().GetResult();
            var frame = index.Count == 5
                ? source.GetFrameAsync(index.TimeOf(3), null, new Core.Frames.PixelSize(64, 32), CancellationToken.None).GetAwaiter().GetResult()
                : null;
            var exact = frame is not null && index.Find(frame.Time) == 3;
            report("frame viewer: index and exact frame", exact,
                FormattableString.Invariant($"{index.Count} frames, frame 4 at {frame?.Time.ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) ?? "-"} s"));
            if (frame is null)
            {
                return;
            }

            var export = frames.Exporter.ExportAsync(
                new FrameExportRequest(Core.Frames.FrameExportKind.OneFile, new FrameExportSide(clip, source.Info, 4, frame.Time, frame.Seek), null, folder, null),
                CancellationToken.None).GetAwaiter().GetResult();
            var saved = export.File is { } file && File.Exists(file) && Path.GetFileName(file) == "probe clip_f000004.png";
            report("frame viewer: PNG export", saved && new FileInfo(clip).Length == before,
                export.File is { } name ? $"{Path.GetFileName(name)}, source unchanged" : export.Error ?? "no file");
        }
    }

    /// <summary>
    /// A real conversion through the Render Queue service of the app (spec/60): HAP Q clip to MP4 next to it, then the output checked with
    /// ffprobe and the source checked unchanged. No temporary file may be left.
    /// </summary>
    private static void CheckConversion(Action<string, bool, string> report, SeekAndDecode.Infrastructure.Conversion.RenderQueueService queue, IMediaProber prober, string clip, SeekAndDecode.Core.Media.MediaInfo info, string folder)
    {
        var output = Path.Combine(folder, "probe clip.mp4");
        var sourceBytes = File.ReadAllBytes(clip);
        SeekAndDecode.Infrastructure.Conversion.JobRunResult? result = null;
        queue.JobEnded += (_, r) => result = r;
        var job = new SeekAndDecode.Core.Queue.ConversionJob(
            new SeekAndDecode.Core.Collections.EquatableArray<SeekAndDecode.Core.Conversion.ConversionSource>([new(clip, info)]),
            "mp4", new SeekAndDecode.Core.Conversion.ConversionOptions(), new SeekAndDecode.Core.Conversion.OutputRules(), output);
        queue.Add([job]);
        queue.Start();
        queue.WhenIdleAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();

        var converted = File.Exists(output) ? prober.ProbeAsync(output, new FileInfo(output).Length, CancellationToken.None).GetAwaiter().GetResult().Info : null;
        report("conversion (Render Queue, HAP Q to MP4)", result?.Status == SeekAndDecode.Core.Queue.JobStatus.Done && converted is { VideoCodec: "H.264", Width: 64, Height: 32 },
            converted is { } c ? $"{c.VideoCodec} {c.Width}x{c.Height}" : result?.Message ?? "no output");
        var leftovers = Directory.GetFiles(folder, "*.part");
        report("conversion leaves the source and no temporary file", File.ReadAllBytes(clip).AsSpan().SequenceEqual(sourceBytes) && leftovers.Length == 0,
            leftovers.Length == 0 ? "source unchanged" : string.Join(", ", leftovers));
    }

    /// <summary>
    /// Slideshow Builder (spec/57): the probe clip (no sound) twice with a crossfade, written by the Render Queue as HAP, then
    /// analysed: codec, size, length (two clips minus the crossfade), no sound track (no item has sound); no temporary file left, the source unchanged.
    /// </summary>
    private static void CheckSlideshow(Action<string, bool, string> report, SeekAndDecode.Infrastructure.Conversion.RenderQueueService queue, IMediaProber prober,
        string clip, SeekAndDecode.Core.Media.MediaInfo info, string folder)
    {
        var sourceBytes = File.ReadAllBytes(clip);
        var item = new SeekAndDecode.Core.Slideshow.SlideshowItem(clip, SeekAndDecode.Core.Listing.MediaProbeState.Done, info);
        var output = Path.Combine(folder, "slideshow.mov");
        var job = new SeekAndDecode.Core.Queue.SlideshowJob(new([item, item]), new SeekAndDecode.Core.Slideshow.SlideshowDefaults { CrossfadeSeconds = 0.08 },
            new SeekAndDecode.Core.Slideshow.SlideshowOutput { Width = 64, Height = 32 }, output);
        SeekAndDecode.Infrastructure.Conversion.JobRunResult? result = null;
        void OnEnded(object? sender, SeekAndDecode.Infrastructure.Conversion.JobRunResult r) => result = r;
        queue.JobEnded += OnEnded;
        try
        {
            queue.Add([job]);
            queue.Start();
            queue.WhenIdleAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
        }
        finally
        {
            queue.JobEnded -= OnEnded;
        }

        var made = File.Exists(output) ? prober.ProbeAsync(output, new FileInfo(output).Length, CancellationToken.None).GetAwaiter().GetResult().Info : null;
        var expected = job.Timeline.TotalSeconds ?? 0;
        report("slideshow (Render Queue, HAP, crossfade)",
            result?.Status == SeekAndDecode.Core.Queue.JobStatus.Done && made is { VideoCodec: "HAP", Width: 64, Height: 32, HasAudio: false, DurationSeconds: { } length }
                && Math.Abs(length - expected) < 0.05,
            made is { } m ? $"{m.VideoCodec} {m.Width}x{m.Height}, {m.DurationSeconds:0.00} s (expected {expected:0.00} s), audio {m.HasAudio}" : result?.Message ?? "no output");
        var leftovers = Directory.GetFiles(folder, "*.part*").Concat(Directory.GetFiles(folder, "*.mkv")).ToList();
        report("slideshow leaves the source and no temporary file", File.ReadAllBytes(clip).AsSpan().SequenceEqual(sourceBytes) && leftovers.Count == 0,
            leftovers.Count == 0 ? "source unchanged" : string.Join(", ", leftovers));
    }

    /// <summary>
    /// Cutter (spec/59): two parts of the probe clip, two frames each, the later one first, written by the Render Queue in Exact mode with Same as
    /// source, then analysed: still HAP Q at its size, the length of the two parts; no temporary file left, the source unchanged.
    /// </summary>
    private static void CheckCut(Action<string, bool, string> report, SeekAndDecode.Infrastructure.Conversion.RenderQueueService queue, IMediaProber prober,
        string clip, SeekAndDecode.Core.Media.MediaInfo info, string folder)
    {
        var sourceBytes = File.ReadAllBytes(clip);
        var source = SeekAndDecode.Core.Cutter.CutSource.From(clip, SeekAndDecode.Core.Listing.MediaProbeState.Done, info);
        if (source is null)
        {
            report("cut (Render Queue, Exact, same as source)", false, "the probe clip is not a source the Cutter can read");
            return;
        }

        var output = Path.Combine(folder, "cut.mov");
        var job = new SeekAndDecode.Core.Queue.CutJob(source, new([new(0.12, 0.2), new(0, 0.08)]), new SeekAndDecode.Core.Cutter.CutJoins(),
            new SeekAndDecode.Core.Cutter.CutExport(), output);
        SeekAndDecode.Infrastructure.Conversion.JobRunResult? result = null;
        void OnEnded(object? sender, SeekAndDecode.Infrastructure.Conversion.JobRunResult r) => result = r;
        queue.JobEnded += OnEnded;
        try
        {
            queue.Add([job]);
            queue.Start();
            queue.WhenIdleAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
        }
        finally
        {
            queue.JobEnded -= OnEnded;
        }

        var made = File.Exists(output) ? prober.ProbeAsync(output, new FileInfo(output).Length, CancellationToken.None).GetAwaiter().GetResult().Info : null;
        report("cut (Render Queue, Exact, same as source)",
            result?.Status == SeekAndDecode.Core.Queue.JobStatus.Done && made is { VideoCodec: "HAP Q", Width: 64, Height: 32, DurationSeconds: { } length } && Math.Abs(length - 0.16) < 0.03,
            made is { } m ? $"{m.VideoCodec} {m.Width}x{m.Height}, {m.DurationSeconds:0.00} s (expected 0.16 s)" : result?.Message ?? "no output");
        var leftovers = Directory.GetFiles(folder, "*.part*").Concat(Directory.GetFiles(folder, "*.txt")).ToList();
        report("cut leaves the source and no temporary file", File.ReadAllBytes(clip).AsSpan().SequenceEqual(sourceBytes) && leftovers.Count == 0,
            leftovers.Count == 0 ? "source unchanged" : string.Join(", ", leftovers));
    }

    /// <summary>
    /// Timecoder (spec/58): two seconds of 29.97 DF LTC written by the Render Queue into a throw-away folder,
    /// then read back: Broadcast WAV header, bext time reference and every frame decoded in order.
    /// </summary>
    private static void CheckTimecode(Action<string, bool, string> report, SeekAndDecode.Infrastructure.Conversion.RenderQueueService queue, SeekAndDecode.Infrastructure.Ltc.ILtcFileReader reader)
    {
        var folder = Path.Combine(Path.GetTempPath(), "SeekAndDecode-selftest-ltc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            var rate = SeekAndDecode.Core.Ltc.LtcRateInfo.Of(SeekAndDecode.Core.Ltc.LtcFrameRate.Fps29_97Df);
            var start = rate.FrameNumber(1, 0, 59, 28);
            var output = Path.Combine(folder, "selftest.wav");
            var job = new SeekAndDecode.Core.Queue.TimecodeJob(rate.Rate, start, 60, new SeekAndDecode.Core.Ltc.WaveFormat(48000, 24, 1), -18, 0x12345678u, output);
            SeekAndDecode.Infrastructure.Conversion.JobRunResult? result = null;
            void OnEnded(object? sender, SeekAndDecode.Infrastructure.Conversion.JobRunResult r) => result = r;
            queue.JobEnded += OnEnded;
            try
            {
                queue.Add([job]);
                queue.Start();
                queue.WhenIdleAsync(TimeSpan.FromSeconds(60)).GetAwaiter().GetResult();
            }
            finally
            {
                queue.JobEnded -= OnEnded;
            }

            var content = File.Exists(output) ? SeekAndDecode.Core.Ltc.BroadcastWaveReader.Read(File.ReadAllBytes(output)) : null;
            var frames = content is null ? [] : SeekAndDecode.Core.Ltc.LtcDecoder.Decode(content.FirstChannel, 48000, rate);
            var expected = Enumerable.Range(0, 60).Select(i => rate.LabelOf(start + i)).ToList();
            var ok = result?.Status == SeekAndDecode.Core.Queue.JobStatus.Done
                && content is { Format.SampleRate: 48000, Format.BitDepth: 24, IsRf64: false }
                && content.TimeReference == (long)rate.SampleAt(start, 48000)
                && frames.Count == 60
                && frames.Select(f => f.Label).SequenceEqual(expected)
                && frames.All(f => f.DropFrame && f.UserBits == 0x12345678u);
            report("timecode (Render Queue, LTC 29.97 DF read back)", ok,
                frames.Count > 0 ? $"{frames.Count} frames {frames[0].Label.Format(rate)} .. {frames[^1].Label.Format(rate)}, time reference {content?.TimeReference}"
                : result?.Message ?? "no output");

            // The Read tab (spec/58): the same file through ffprobe and ffmpeg into the reader, start of file and bext reference compared
            var file = reader.ProbeAsync(output, CancellationToken.None).GetAwaiter().GetResult();
            var read = file.Streams.Count > 0
                ? reader.ReadAsync(file, file.Streams[0], SeekAndDecode.Core.Ltc.LtcChannel.Left, null, CancellationToken.None).GetAwaiter().GetResult()
                : null;
            var begin = read?.Result?.Start;
            var difference = begin is not null ? file.Declared?.DifferenceFrames(begin) : null;
            report("timecode reader (ffmpeg, start of file, bext)",
                begin is not null && begin.Rate == rate && begin.Label == rate.LabelOf(start) && difference is { } d && Math.Abs(d) < 0.01
                    && read!.Result!.Segments.Count == 1 && read.Result.Segments[0].Rate == rate,
                begin is not null ? $"{SeekAndDecode.Core.Ltc.LtcReport.StartText(begin)}, declared {file.Declared?.Display(rate)}, {read!.Result!.Segments.Count} segment(s)"
                : file.Error ?? read?.Error ?? "nothing read");
            var leftovers = Directory.GetFiles(folder, "*.part");
            report("timecode leaves no temporary file", leftovers.Length == 0, leftovers.Length == 0 ? "none" : string.Join(", ", leftovers));
        }
        finally
        {
            try
            {
                Directory.Delete(folder, recursive: true);
            }
            catch (IOException)
            {
                // A throw-away folder in %TEMP%: Windows cleans it later
            }
        }
    }

    /// <summary>Real ffprobe on a clip made with the bundled ffmpeg and on a damaged file, in a throw-away folder.</summary>
    private static void CheckAnalysis(Action<string, bool, string> report, IMediaProber prober, FrameViewerServices frames, SeekAndDecode.Infrastructure.Conversion.RenderQueueService queue, ToolPaths? paths)
    {
        if (paths is null)
        {
            report("media analysis", false, "ffmpeg is not ready");
            return;
        }

        var root = Path.Combine(Path.GetTempPath(), "SeekAndDecode-selftest-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(root);
            var clip = Path.Combine(root, "probe clip.mov");
            var start = new System.Diagnostics.ProcessStartInfo(paths.Ffmpeg)
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var argument in new[] { "-v", "error", "-y", "-f", "lavfi", "-i", "testsrc=size=64x32:rate=25:duration=0.2", "-c:v", "hap", "-format", "hap_q", clip })
            {
                start.ArgumentList.Add(argument);
            }

            using (var ffmpeg = System.Diagnostics.Process.Start(start))
            {
                _ = ffmpeg?.StandardOutput.ReadToEndAsync();
                _ = ffmpeg?.StandardError.ReadToEndAsync();
                ffmpeg?.WaitForExit(30_000);
            }

            var good = prober.ProbeAsync(clip, new FileInfo(clip).Length, CancellationToken.None).GetAwaiter().GetResult();
            report("media analysis", good.Info is { VideoCodec: "HAP Q", Width: 64, Height: 32, FrameRate: 25 },
                good.Info is { } info ? $"{info.VideoCodec} {info.Width}x{info.Height} {info.FrameRate} fps" : good.Error ?? "no result");

            var damaged = Path.Combine(root, "damaged.mp4");
            File.WriteAllBytes(damaged, new byte[1000]);
            var bad = prober.ProbeAsync(damaged, 1000, CancellationToken.None).GetAwaiter().GetResult();
            report("media analysis of a damaged file", bad.Info is null && !string.IsNullOrEmpty(bad.Error), bad.Error ?? "no error reported");
            CheckFrames(report, frames, clip, root);
            if (good.Info is { } clipInfo)
            {
                CheckConversion(report, queue, prober, clip, clipInfo, root);
                CheckSlideshow(report, queue, prober, clip, clipInfo, root);
                CheckCut(report, queue, prober, clip, clipInfo, root);
            }
        }
        finally
        {
            try
            {
                Directory.Delete(root, recursive: true);
            }
#pragma warning disable CA1031 // A leftover in the temp folder must not fail the selftest
            catch (Exception)
#pragma warning restore CA1031
            {
            }
        }
    }

    private static void CheckImport(Action<string, bool, string> report)
    {
        var root = Path.Combine(Path.GetTempPath(), "SeekAndDecode-selftest-" + Guid.NewGuid().ToString("N"));
        var loop = Path.Combine(root, "Day 1", "loop");
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "Day 1"));
            File.WriteAllBytes(Path.Combine(root, "Day 1", "Intro café.mp4"), new byte[1000]);
            File.WriteAllText(Path.Combine(root, "readme.txt"), "not media");
            using (var mklink = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo("cmd.exe", $"/c mklink /J \"{loop}\" \"{root}\"")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardOutput = true,
            }))
            {
                mklink?.WaitForExit();
            }

            var list = new MediaList();
            var scanner = new MediaScanner(new PhysicalDirectoryLister());
            var classifier = new MediaTypeClassifier(new ImportSettings());
            var summary = scanner.Scan([root], classifier, b => list.Add(b.RootPath, b.Files), CancellationToken.None);
            var loopSkipped = summary.Skipped.Any(s => s.Reason == SkipReason.Loop);
            report("import scan", list.FileCount == 1 && list.TotalBytes == 1000 && list.AlertFileCount == 1 && loopSkipped && summary.SkippedFiles == 1,
                $"{list.FileCount} file, {list.AlertFileCount} alert, loop skipped={loopSkipped}, {summary.SkippedFiles} unsupported");

            var many = Path.Combine(root, "many");
            Directory.CreateDirectory(many);
            for (var i = 0; i < 5000; i++)
            {
                File.WriteAllBytes(Path.Combine(many, $"clip_{i:D4}.mp4"), []);
            }

            var bulk = new MediaList();
            var watch = System.Diagnostics.Stopwatch.StartNew();
            scanner.Scan([many], classifier, b => bulk.Add(b.RootPath, b.Files), CancellationToken.None);
            var rows = bulk.Flatten(onlyAlerts: false).Count;
            report("import 5,000 files", bulk.FileCount == 5000 && rows == 5001, $"scan + list + flatten in {watch.ElapsedMilliseconds} ms");
        }
        finally
        {
            try
            {
                if (Directory.Exists(loop))
                {
                    Directory.Delete(loop);
                }

                Directory.Delete(root, recursive: true);
            }
            catch (IOException)
            {
            }
            catch (UnauthorizedAccessException)
            {
            }
        }
    }

    /// <summary>Windows Credential Manager round trip with a fictitious server name (never a real host), always removed.</summary>
    private static void CheckCredentialManager(Action<string, bool, string> report)
    {
        var store = new WindowsCredentialStore();
        var server = $"sad-selftest-{Guid.NewGuid():N}.invalid";
        try
        {
            store.Save(server, "selftest", "not-a-password");
            var user = store.GetUserName(server);
            var deleted = store.Delete(server);
            report("credential manager", user == "selftest" && deleted && store.GetUserName(server) is null, $"save, read user, delete: user={user}, deleted={deleted}");
        }
        finally
        {
            store.Delete(server);
        }
    }

    private sealed class NullLog : IAppLog
    {
        public void Write(LogLevel level, string message, Exception? exception = null)
        {
        }
    }
}
