using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Slideshow;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure.Conversion;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Real Slideshow Builder exports (spec/57 "Acceptance"), checked with ffprobe and decoded pixels.</summary>
public sealed class SlideshowExportTests
{
    private static string Asset(string name) => Path.Combine(TestEnvironment.AssetsDir, name);

    private static Func<CancellationToken, Task<ToolPaths?>> Tools => _ => Task.FromResult<ToolPaths?>(new ToolPaths(TestEnvironment.FfmpegDir));

    private static FfprobeMediaProber Prober() => new(new ProcessRunner(), Tools, new MemoryLog());

    private static (StepJobRunner Runner, PartialOutputJournal Journal) Runner(TempFolder temp)
    {
        var log = new MemoryLog();
        var files = new PhysicalFileSystem();
        var journal = new PartialOutputJournal(temp.Combine("journal", "partial-outputs.txt"), files, log);
        return (new StepJobRunner(Tools, files, new WindowsDiskSpace(), Prober(), journal, log), journal);
    }

    private static async Task<SlideshowItem> Item(string path, SlideshowOverrides? own = null)
    {
        var result = await Prober().ProbeAsync(path, new FileInfo(path).Length, TestContext.Current.CancellationToken);
        Assert.NotNull(result.Info);
        return new SlideshowItem(path, MediaProbeState.Done, result.Info, own);
    }

    private static async Task<JobRunResult> Export(TempFolder temp, SlideshowJob job, CancellationToken? token = null, Action<double?, double?>? progress = null)
    {
        var (runner, _) = Runner(temp);
        return await runner.RunAsync(job, progress ?? ((_, _) => { }), _ => false, new PauseGate(), token ?? TestContext.Current.CancellationToken);
    }

    private static SlideshowJob Job(TempFolder temp, SlideshowOutput output, SlideshowDefaults defaults, params SlideshowItem[] items) =>
        new(new EquatableArray<SlideshowItem>(items), defaults, output, temp.Combine("show" + output.Extension));

    private static async Task<JsonElement[]> Streams(string path)
    {
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffprobe.exe"), ["-v", "error", "-print_format", "json", "-count_frames", "-show_streams", "-show_format", "file:" + path], TimeSpan.FromSeconds(60)),
            TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.StandardError);
        using var json = JsonDocument.Parse(result.StandardOutput);
        return [.. json.RootElement.GetProperty("streams").EnumerateArray().Select(s => s.Clone())];
    }

    private static string Text(JsonElement stream, string name) => stream.TryGetProperty(name, out var value) ? value.ToString() : "";

    private static double Seconds(JsonElement stream) => double.Parse(Text(stream, "duration"), CultureInfo.InvariantCulture);

    /// <summary>One decoded frame as RGBA, taken at <paramref name="at"/> seconds.</summary>
    private static async Task<byte[]> Frame(string path, double at)
    {
        var raw = path + ".rgba";
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe"),
                ["-v", "error", "-ss", at.ToString(CultureInfo.InvariantCulture), "-i", "file:" + path, "-frames:v", "1", "-f", "rawvideo", "-pix_fmt", "rgba", "-y", "file:" + raw],
                TimeSpan.FromSeconds(60)),
            TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.StandardError);
        var bytes = await File.ReadAllBytesAsync(raw, TestContext.Current.CancellationToken);
        File.Delete(raw);
        return bytes;
    }

    private static (int R, int G, int B, int A) Pixel(byte[] frame, int width, int x, int y)
    {
        var i = ((y * width) + x) * 4;
        return (frame[i], frame[i + 1], frame[i + 2], frame[i + 3]);
    }

    private static void Near((int R, int G, int B, int A) actual, (int R, int G, int B) expected, int tolerance = 40)
    {
        Assert.True(Math.Abs(actual.R - expected.R) <= tolerance && Math.Abs(actual.G - expected.G) <= tolerance && Math.Abs(actual.B - expected.B) <= tolerance,
            $"Expected about {expected}, got {actual}");
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    [Fact]
    public async Task Mixed_sizes_rates_and_audio_layouts_give_one_hap_file_in_sync()
    {
        using var temp = new TempFolder();
        var sources = new[] { Asset("slide_red_2997_mono44.mp4"), Asset("slide_white_wide.png"), Asset("slide_blue_50_51.mov"), Asset("audio_only.wav"), Asset("h264_vfr.mp4") };
        var hashes = sources.Select(Hash).ToList();
        var items = new List<SlideshowItem>();
        foreach (var source in sources)
        {
            items.Add(await Item(source));
        }

        items[1] = items[1] with { Own = new SlideshowOverrides { LengthSeconds = 1, GapSeconds = 0.4 } };
        var output = new SlideshowOutput { Width = 320, Height = 180 };
        var job = Job(temp, output, new SlideshowDefaults { CrossfadeSeconds = 0.4 }, [.. items]);
        var expected = job.Timeline.TotalSeconds!.Value;

        var fractions = new List<double>();
        var result = await Export(temp, job, progress: (f, _) => { if (f is { } v) { lock (fractions) { fractions.Add(v); } } });

        Assert.True(result.Status == JobStatus.Done, result.Message);
        var streams = await Streams(result.OutputPath!);
        var video = streams.Single(s => Text(s, "codec_type") == "video");
        var audio = streams.Single(s => Text(s, "codec_type") == "audio");
        Assert.Equal(("hap", "320", "180", "25/1"), (Text(video, "codec_name"), Text(video, "width"), Text(video, "height"), Text(video, "r_frame_rate")));
        Assert.Equal(((long)Math.Round(expected * 25)).ToString(CultureInfo.InvariantCulture), Text(video, "nb_read_frames"));
        Assert.Equal(("pcm_s16le", "48000", "2"), (Text(audio, "codec_name"), Text(audio, "sample_rate"), Text(audio, "channels")));
        Assert.True(Math.Abs(Seconds(audio) - Seconds(video)) < 0.04, $"audio {Seconds(audio)} s, video {Seconds(video)} s");
        Assert.Equal(expected, Seconds(video), 2);
        Assert.Equal(1, fractions.Max(), 2);

        // First picture: the red clip (no fade); 2 s later the wide white picture (after the 0.4 s crossfade), with black bars over and under it.
        var first = await Frame(result.OutputPath!, 0.2);
        Near(Pixel(first, 320, 160, 90), (255, 0, 0));
        var white = await Frame(result.OutputPath!, 2.2);
        Near(Pixel(white, 320, 160, 90), (255, 255, 255));
        Near(Pixel(white, 320, 160, 10), (0, 0, 0));
        // In the gap after the picture: black.
        Near(Pixel(await Frame(result.OutputPath!, 2.8), 320, 160, 90), (0, 0, 0));
        // The tall blue clip is fitted: blue in the middle, black at the sides.
        var blue = await Frame(result.OutputPath!, 3.3);
        Near(Pixel(blue, 320, 160, 90), (0, 0, 255));
        Near(Pixel(blue, 320, 10, 90), (0, 0, 0));

        Assert.Equal(hashes, sources.Select(Hash));
        Assert.Empty(Directory.GetFiles(temp.Path, "*.part*"));
    }

    [Theory]
    [InlineData(CanvasFill.Fit, "slide_white_wide.png", true, false)]
    [InlineData(CanvasFill.Stretch, "slide_white_wide.png", true, true)]
    [InlineData(CanvasFill.ClipHorizontal, "slide_white_wide.png", true, true)]
    [InlineData(CanvasFill.ClipVertical, "slide_white_wide.png", true, false)]
    [InlineData(CanvasFill.PixelPerfect, "slide_white_wide.png", true, false)]
    [InlineData(CanvasFill.ClipHorizontal, "slide_white_tall.png", false, true)]
    [InlineData(CanvasFill.ClipVertical, "slide_white_tall.png", true, true)]
    public async Task Fill_modes_at_known_pixels(CanvasFill fill, string asset, bool whiteAtSide, bool whiteAtTop)
    {
        using var temp = new TempFolder();
        var output = new SlideshowOutput { Width = 320, Height = 180, VideoFunction = HapFunction.HapQ, Background = new Rgb(255, 0, 0) };
        var job = Job(temp, output, new SlideshowDefaults { ImageSeconds = 0.2, Fill = fill }, await Item(Asset(asset)));

        var result = await Export(temp, job);

        Assert.True(result.Status == JobStatus.Done, result.Message);
        var frame = await Frame(result.OutputPath!, 0);
        Near(Pixel(frame, 320, 160, 90), (255, 255, 255));
        Near(Pixel(frame, 320, 4, 90), whiteAtSide ? (255, 255, 255) : (255, 0, 0));
        Near(Pixel(frame, 320, 160, 4), whiteAtTop ? (255, 255, 255) : (255, 0, 0));
    }

    [Fact]
    public async Task Pixel_perfect_keeps_one_to_one_pixels()
    {
        using var temp = new TempFolder();
        var output = new SlideshowOutput { Width = 320, Height = 180, VideoFunction = HapFunction.HapQ, Background = new Rgb(255, 0, 0) };
        var job = Job(temp, output, new SlideshowDefaults { ImageSeconds = 0.2, Fill = CanvasFill.PixelPerfect }, await Item(Asset("slide_white_wide.png")));

        var frame = await Frame((await Export(temp, job)).OutputPath!, 0);

        // 400 x 100 cut to 320 x 100 and centred: white from y = 40 to 139.
        Near(Pixel(frame, 320, 160, 41), (255, 255, 255));
        Near(Pixel(frame, 320, 160, 138), (255, 255, 255));
        Near(Pixel(frame, 320, 160, 36), (255, 0, 0));
        Near(Pixel(frame, 320, 160, 143), (255, 0, 0));
    }

    [Fact]
    public async Task Transparency_is_kept_with_an_alpha_codec_and_flattened_on_a_colour()
    {
        using var temp = new TempFolder();
        var picture = await Item(Asset("slide_green_half_alpha.png"));
        var defaults = new SlideshowDefaults { ImageSeconds = 0.2, Fill = CanvasFill.PixelPerfect };

        var kept = await Export(temp, Job(temp, new SlideshowOutput { Width = 320, Height = 180, VideoFunction = HapFunction.HapAlpha, Background = null }, defaults, picture));
        Assert.Equal(JobStatus.Done, kept.Status);
        var alpha = await Frame(kept.OutputPath!, 0);
        Assert.True(Pixel(alpha, 320, 100, 90).A > 200, "left half opaque");
        Near(Pixel(alpha, 320, 100, 90), (0, 128, 0));
        Assert.True(Pixel(alpha, 320, 220, 90).A < 30, "right half transparent");
        Assert.True(Pixel(alpha, 320, 10, 10).A < 30, "empty canvas transparent");

        using var other = new TempFolder();
        var flat = await Export(other, Job(other, new SlideshowOutput { Width = 320, Height = 180, VideoFunction = "prores", Background = new Rgb(0, 0, 255) }, defaults, picture));
        Assert.Equal(JobStatus.Done, flat.Status);
        var blue = await Frame(flat.OutputPath!, 0);
        Near(Pixel(blue, 320, 100, 90), (0, 128, 0));
        Near(Pixel(blue, 320, 220, 90), (0, 0, 255));
        Near(Pixel(blue, 320, 10, 10), (0, 0, 255));
    }

    public static TheoryData<string, ProResProfile> AlphaCodecs => new()
    {
        { HapFunction.HapAlpha, ProResProfile.Hq },
        { "prores", ProResProfile.P4444 },
        { "prores", ProResProfile.Xq },
    };

    /// <summary>
    /// Every path the alpha takes (decision M5e-3), with the alpha codecs: fade in from transparent, Fit with transparent bars, a crossfade between
    /// a half-transparent picture and a video with an alpha ramp, the ramp kept, a transparent gap, and a picture again.
    /// </summary>
    [Theory]
    [MemberData(nameof(AlphaCodecs))]
    public async Task Alpha_is_kept_through_fades_bars_crossfades_alpha_video_and_gaps(string function, ProResProfile profile)
    {
        using var temp = new TempFolder();
        var picture = await Item(Asset("slide_green_half_alpha.png"));
        var ramp = await Item(Asset("prores_alpha_ramp.mov"), new SlideshowOverrides { GapSeconds = 0.2, FadeInSeconds = 0 });
        var output = new SlideshowOutput { Width = 320, Height = 180, VideoFunction = function, CodecOptions = new ConversionOptions { ProResProfile = profile }, Background = null };
        var job = Job(temp, output, new SlideshowDefaults { ImageSeconds = 1, FadeInSeconds = 0.2, CrossfadeSeconds = 0.4, Fill = CanvasFill.Fit }, picture, ramp, picture);

        var result = await Export(temp, job);

        Assert.True(result.Status == JobStatus.Done, result.Message);
        Assert.Equal(2.8, job.Timeline.TotalSeconds!.Value, 3);
        Assert.True(Pixel(await Frame(result.OutputPath!, 0), 320, 80, 90).A < 30, "the fade in starts transparent");

        var shown = await Frame(result.OutputPath!, 0.4);
        Assert.True(Pixel(shown, 320, 80, 90).A > 200, "opaque half of the picture");
        Near(Pixel(shown, 320, 80, 90), (0, 128, 0));
        Assert.True(Pixel(shown, 320, 240, 90).A < 30, "transparent half of the picture");
        Assert.True(Pixel(shown, 320, 160, 3).A < 30, "Fit bar");

        var crossfade = Pixel(await Frame(result.OutputPath!, 0.8), 320, 240, 90).A;
        Assert.InRange(crossfade, 40, 170);

        var video = await Frame(result.OutputPath!, 1.3);
        Assert.True(Pixel(video, 320, 20, 90).A < 70, "alpha ramp: left transparent");
        Assert.True(Pixel(video, 320, 300, 90).A > 190, "alpha ramp: right opaque");

        Assert.True(Pixel(await Frame(result.OutputPath!, 1.7), 320, 160, 90).A < 30, "the gap is transparent");
        Assert.True(Pixel(await Frame(result.OutputPath!, 2.4), 320, 80, 90).A > 200, "the last picture");
    }

    [Fact]
    public async Task Alpha_is_kept_in_a_long_list_rendered_in_groups()
    {
        using var temp = new TempFolder();
        var picture = await Item(Asset("slide_green_half_alpha.png"));
        var job = Job(temp, new SlideshowOutput { Width = 160, Height = 92, VideoFunction = HapFunction.HapAlpha, Background = null },
            new SlideshowDefaults { ImageSeconds = 0.2, CrossfadeSeconds = 0.08, Fill = CanvasFill.Fit }, [.. Enumerable.Repeat(picture, 60)]);
        Assert.True(job.Steps("x", i => "g" + i).Count > 2);

        var result = await Export(temp, job);

        Assert.True(result.Status == JobStatus.Done, result.Message);
        foreach (var at in new[] { 0.1, 5.0, job.Timeline.TotalSeconds!.Value - 0.1 })
        {
            var frame = await Frame(result.OutputPath!, at);
            Assert.True(Pixel(frame, 160, 40, 46).A > 200, $"opaque half at {at} s");
            Assert.True(Pixel(frame, 160, 120, 46).A < 30, $"transparent half at {at} s");
            Assert.True(Pixel(frame, 160, 80, 2).A < 30, $"Fit bar at {at} s");
        }
    }

    [Fact]
    public async Task A_transparent_background_with_an_opaque_codec_becomes_black_with_a_note()
    {
        using var temp = new TempFolder();
        var job = Job(temp, new SlideshowOutput { Width = 320, Height = 180, VideoFunction = Mp4Function.H265, Background = null },
            new SlideshowDefaults { ImageSeconds = 0.2, Fill = CanvasFill.PixelPerfect }, await Item(Asset("slide_green_half_alpha.png")));

        var result = await Export(temp, job);

        Assert.True(result.Status == JobStatus.Done, result.Message);
        Assert.Contains("MP4 (H.265) has no alpha: the transparent background becomes black.", result.Notes);
        Near(Pixel(await Frame(result.OutputPath!, 0), 320, 220, 90), (0, 0, 0));
    }

    [Theory]
    [InlineData(SlideshowAudioFormat.Wav, "pcm_s16le")]
    [InlineData(SlideshowAudioFormat.Mp3, "mp3")]
    [InlineData(SlideshowAudioFormat.Aac, "aac")]
    public async Task Audio_exports_join_sound_and_silence(SlideshowAudioFormat format, string codec)
    {
        using var temp = new TempFolder();
        var output = new SlideshowOutput { Kind = SlideshowOutputKind.Audio, AudioFormat = format };
        var job = Job(temp, output, new SlideshowDefaults { ImageSeconds = 0.5, CrossfadeSeconds = 0.25 },
            await Item(Asset("slide_red_2997_mono44.mp4")), await Item(Asset("image.png")), await Item(Asset("slide_blue_50_51.mov")));

        var result = await Export(temp, job);

        Assert.True(result.Status == JobStatus.Done, result.Message);
        var audio = Assert.Single(await Streams(result.OutputPath!));
        Assert.Equal((codec, "48000", "2"), (Text(audio, "codec_name"), Text(audio, "sample_rate"), Text(audio, "channels")));
        Assert.InRange(Seconds(audio), job.Timeline.TotalSeconds!.Value - 0.03, job.Timeline.TotalSeconds!.Value + 0.1);
    }

    [Fact]
    public async Task A_long_list_is_rendered_in_groups_joined_in_sync_and_leaves_nothing_behind()
    {
        using var temp = new TempFolder();
        var picture = await Item(Asset("image.png"));
        var clip = await Item(Asset("slide_red_2997_mono44.mp4"), new SlideshowOverrides { LengthSeconds = 0.4, CrossfadeShape = CrossfadeShape.DipToBackground });
        var items = Enumerable.Range(0, 60).Select(i => i % 5 == 4 ? clip : picture).ToArray();
        var job = Job(temp, new SlideshowOutput { Width = 160, Height = 92 }, new SlideshowDefaults { ImageSeconds = 0.2, CrossfadeSeconds = 0.08 }, items);
        var steps = job.Steps("x", i => "g" + i);
        Assert.True(steps.Count > 2);

        var result = await Export(temp, job);

        Assert.True(result.Status == JobStatus.Done, result.Message);
        Assert.Contains(result.Notes, n => n.StartsWith("Long list: rendered in", StringComparison.Ordinal));
        var streams = await Streams(result.OutputPath!);
        var video = streams.Single(s => Text(s, "codec_type") == "video");
        var audio = streams.Single(s => Text(s, "codec_type") == "audio");
        Assert.Equal(((long)Math.Round(job.Timeline.TotalSeconds!.Value * 25)).ToString(CultureInfo.InvariantCulture), Text(video, "nb_read_frames"));
        Assert.True(Math.Abs(Seconds(audio) - Seconds(video)) < 0.04, $"audio {Seconds(audio)} s, video {Seconds(video)} s");
        Assert.Equal([Path.GetFileName(result.OutputPath!)], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task A_long_sound_list_reads_its_graph_from_a_file_and_leaves_nothing_behind()
    {
        using var temp = new TempFolder();
        var folder = temp.Combine("sounds with a long folder name so that the command line gets long quickly");
        Directory.CreateDirectory(folder);
        var info = (await Item(Asset("audio_only.wav"))).Info;
        var items = new List<SlideshowItem>();
        for (var i = 0; i < 120; i++)
        {
            var path = Path.Combine(folder, $"sound number {i:000} of the slideshow with a long name.wav");
            File.Copy(Asset("audio_only.wav"), path);
            items.Add(new SlideshowItem(path, MediaProbeState.Done, info, new SlideshowOverrides { LengthSeconds = 0.1 }));
        }

        var job = Job(temp, new SlideshowOutput { Kind = SlideshowOutputKind.Audio }, new SlideshowDefaults { CrossfadeSeconds = 0.02 }, [.. items]);
        Assert.True(job.Command("x").NeedsGraphFile);

        var result = await Export(temp, job);

        Assert.True(result.Status == JobStatus.Done, result.Message);
        var audio = Assert.Single(await Streams(result.OutputPath!));
        Assert.Equal(job.Timeline.TotalSeconds!.Value, Seconds(audio), 2);
        Assert.Equal([Path.GetFileName(result.OutputPath!)], Directory.GetFiles(temp.Path).Select(Path.GetFileName));
    }

    [Fact]
    public async Task Cancel_leaves_no_partial_file()
    {
        using var temp = new TempFolder();
        var items = new List<SlideshowItem>();
        for (var i = 0; i < 6; i++)
        {
            items.Add(await Item(Asset("slide_white_wide.png")));
        }

        var job = Job(temp, new SlideshowOutput { Width = 1920, Height = 1080, VideoFunction = "prores", CodecOptions = new ConversionOptions { ProResProfile = ProResProfile.Xq } },
            new SlideshowDefaults { ImageSeconds = 30, CrossfadeSeconds = 1 }, [.. items]);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var started = new TaskCompletionSource();

        var running = Export(temp, job, cancel.Token, (f, _) => { if (f > 0) { started.TrySetResult(); } });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        await cancel.CancelAsync();
        var result = await running;

        Assert.Equal(JobStatus.Cancelled, result.Status);
        Assert.Empty(Directory.GetFiles(temp.Path, "*", SearchOption.TopDirectoryOnly));
    }

    /// <summary>A long list (rendered in groups, spec/57 "Long lists") with the 60th item a copy in a sub-folder of the temporary folder.</summary>
    private static async Task<(SlideshowJob Job, string Late)> LongList(TempFolder temp)
    {
        var sources = temp.Combine("sources");
        Directory.CreateDirectory(sources);
        var late = Path.Combine(sources, "late.png");
        File.Copy(Asset("image.png"), late);
        var picture = await Item(Asset("image.png"));
        var items = Enumerable.Range(0, 59).Select(_ => picture).Append(await Item(late)).ToArray();
        var job = Job(temp, new SlideshowOutput { Width = 160, Height = 92 }, new SlideshowDefaults { ImageSeconds = 0.2, CrossfadeSeconds = 0.08 }, items);
        Assert.True(job.Steps("x", i => "g" + i).Count > 2);
        return (job, late);
    }

    private static void AssertNothingLeft(TempFolder temp)
    {
        Assert.Empty(Directory.GetFiles(temp.Path, "*", SearchOption.TopDirectoryOnly));
        var journal = temp.Combine("journal", "partial-outputs.txt");
        Assert.True(!File.Exists(journal) || File.ReadAllText(journal).Trim().Length == 0, "the journal still lists a partial output");
    }

    [Fact]
    public async Task Cancel_during_a_group_step_deletes_the_group_files_and_the_partial_output()
    {
        using var temp = new TempFolder();
        var (job, _) = await LongList(temp);
        var steps = job.Steps("x", i => "g" + i).Count;
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var secondStep = new TaskCompletionSource();

        // Past the first step: its group file is on the disk
        var running = Export(temp, job, cancel.Token, (f, _) => { if (f > 1.2 / steps) { secondStep.TrySetResult(); } });
        await secondStep.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        await cancel.CancelAsync();
        var result = await running;

        Assert.Equal(JobStatus.Cancelled, result.Status);
        AssertNothingLeft(temp);
    }

    [Fact]
    public async Task A_later_step_that_fails_deletes_the_group_files_and_the_partial_output()
    {
        using var temp = new TempFolder();
        var (job, late) = await LongList(temp);
        var steps = job.Steps("x", i => "g" + i).Count;
        var deleted = false;

        // The last item goes away after the plan started: the step that reads it fails
        var result = await Export(temp, job, null, (f, _) =>
        {
            if (!deleted && f > 1.2 / steps)
            {
                deleted = true;
                File.Delete(late);
            }
        });

        Assert.True(deleted);
        Assert.Equal(JobStatus.Failed, result.Status);
        AssertNothingLeft(temp);
    }

    [Fact]
    public async Task An_output_that_is_one_of_the_items_is_refused_and_the_item_stays()
    {
        using var temp = new TempFolder();
        var source = temp.Combine("show.mov");
        File.Copy(Asset("slide_red_2997_mono44.mp4"), source);
        var bytes = await File.ReadAllBytesAsync(source, TestContext.Current.CancellationToken);
        var job = new SlideshowJob(new([await Item(source)]), new SlideshowDefaults(), new SlideshowOutput { Width = 160, Height = 92 }, source, MayReplaceOutput: true);

        var result = await Export(temp, job);

        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Equal("The output show.mov is a file of this slideshow: choose another name or folder.", result.Message);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(source, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_missing_input_fails_with_its_name()
    {
        using var temp = new TempFolder();
        var copy = temp.Combine("gone.png");
        File.Copy(Asset("image.png"), copy);
        var item = await Item(copy);
        File.Delete(copy);

        var result = await Export(temp, Job(temp, new SlideshowOutput(), new SlideshowDefaults(), item));

        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Equal("gone.png is no longer there.", result.Message);
    }
}
