using System.Security.Cryptography;
using System.Text.Json;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Infrastructure.Conversion;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

/// <summary>
/// M5 acceptance: every target converts a real asset and the result is checked with ffprobe; cancel leaves no partial file; the source is
/// unchanged (hash); failures are clean (spec/60, spec/70, spec/80).
/// </summary>
public class ConversionTests
{
    private static string Asset(string name) => Path.Combine(TestEnvironment.AssetsDir, name);

    private static Func<CancellationToken, Task<ToolPaths?>> Tools => _ => Task.FromResult<ToolPaths?>(new ToolPaths(TestEnvironment.FfmpegDir));

    private static FfprobeMediaProber Prober() => new(new ProcessRunner(), Tools, new MemoryLog());

    private sealed class FixedDisk(long? free) : IDiskSpace
    {
        public long? FreeBytes(string folder) => free;
    }

    private sealed class NoKeepAwake : IKeepAwake
    {
        public int Activations { get; private set; }

        public bool Active { get; private set; }

        public void SetActive(bool active)
        {
            if (active && !Active)
            {
                Activations++;
            }

            Active = active;
        }
    }

    private static (FfmpegConversionRunner Runner, PartialOutputJournal Journal, MemoryLog Log) Runner(TempFolder temp, IDiskSpace? disk = null, Func<bool>? allowOverwrite = null)
    {
        var log = new MemoryLog();
        var files = new PhysicalFileSystem();
        var journal = new PartialOutputJournal(temp.Combine("journal", "partial-outputs.txt"), files, log);
        return (new FfmpegConversionRunner(Tools, files, disk ?? new WindowsDiskSpace(), Prober(), journal, log, allowOverwrite), journal, log);
    }

    private static async Task<ConversionSource> Source(string path)
    {
        var result = await Prober().ProbeAsync(path, new FileInfo(path).Length, TestContext.Current.CancellationToken);
        Assert.NotNull(result.Info);
        return new ConversionSource(path, result.Info!);
    }

    /// <summary>The source copied into the test folder, so that outputs next to it never touch the shared assets.</summary>
    private static async Task<ConversionSource> CopiedSource(TempFolder temp, string asset)
    {
        var copy = temp.Combine("src", asset);
        Directory.CreateDirectory(Path.GetDirectoryName(copy)!);
        File.Copy(Asset(asset), copy, overwrite: true);
        return await Source(copy);
    }

    private static ConversionJob Job(ConversionSource source, string function, string folder, ConversionOptions? options = null, OutputPart? part = null, bool replace = false)
    {
        var rules = new OutputRules { SaveInSourceFolder = false, Folder = folder };
        var outputPart = part ?? OutputPart.Whole;
        var target = OutputNaming.Target(source.Path, ConversionCatalog.Find(function)!, outputPart, rules);
        Assert.True(target.IsValid, target.Problem);
        return new ConversionJob(new EquatableArray<ConversionSource>([source]), function, options ?? new ConversionOptions(), rules, target.Path!, outputPart.AudioTrack, replace);
    }

    private static Task<JobRunResult> Run(FfmpegConversionRunner runner, ConversionJob job, Action<double?, double?>? progress = null, CancellationToken? token = null, PauseGate? pause = null) =>
        runner.RunAsync(job, progress ?? ((_, _) => { }), _ => false, pause ?? new PauseGate(), token ?? TestContext.Current.CancellationToken);

    /// <summary>The streams of a file as ffprobe reports them.</summary>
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

    private static string Hash(string path)
    {
        using var stream = File.OpenRead(path);
        return Convert.ToHexString(SHA256.HashData(stream));
    }

    private static void NoPartialFiles(string folder) =>
        Assert.Empty(Directory.EnumerateFiles(folder, "*.part", SearchOption.AllDirectories));

    [Theory]
    [InlineData("h264_aac.mp4", "hap", "hap", "160", "92", "Hap1")]
    [InlineData("prores_4444_alpha.mov", "hap_alpha", "hap", "160", "92", "Hap5")]
    [InlineData("h264_aac.mp4", "hap_q", "hap", "160", "92", "HapY")]
    public async Task Hap_targets_are_hap_in_mov_padded_to_multiples_of_4(string asset, string function, string codec, string width, string height, string tag)
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset(asset));
        var before = Hash(source.Path);

        var result = await Run(runner, Job(source, function, temp.Path, new ConversionOptions { HapChunksEnabled = true, HapChunkCount = 4 }));

        Assert.Equal(JobStatus.Done, result.Status);
        var video = (await Streams(result.OutputPath!)).First(s => Text(s, "codec_type") == "video");
        Assert.Equal(codec, Text(video, "codec_name"));
        Assert.Equal(tag, Text(video, "codec_tag_string"));
        Assert.Equal(width, Text(video, "width"));
        Assert.Equal(height, Text(video, "height"));
        if (source.Info.Height == 90)
        {
            Assert.Contains(result.Notes, n => n.StartsWith("Padded from 160x90 to 160x92", StringComparison.Ordinal));
        }
        Assert.Contains(result.Notes, n => n.StartsWith("Chunks: 4", StringComparison.Ordinal));
        Assert.Equal(before, Hash(source.Path));
        NoPartialFiles(temp.Path);
    }

    [Fact]
    public async Task Hap_keeps_pcm_audio_and_the_frame_count()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("h264_aac.mp4"));

        var result = await Run(runner, Job(source, "hap", temp.Path));

        var streams = await Streams(result.OutputPath!);
        Assert.Equal("pcm_s24le", Text(streams.Single(s => Text(s, "codec_type") == "audio"), "codec_name"));
        Assert.Equal(source.Info.DurationFrames?.ToString(System.Globalization.CultureInfo.InvariantCulture), Text(streams.Single(s => Text(s, "codec_type") == "video"), "nb_read_frames"));
        Assert.Equal(".mov", Path.GetExtension(result.OutputPath));
    }

    [Fact]
    public async Task A_new_frame_rate_halves_the_frames_and_keeps_the_duration()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("h264_aac.mp4"));
        var half = (source.Info.FrameRate ?? 25) / 2;
        var label = half.ToString("0.###", System.Globalization.CultureInfo.InvariantCulture);

        var result = await Run(runner, Job(source, "hap", temp.Path, new ConversionOptions { VideoFrameRate = label }));

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Contains(result.Notes, n => n.Contains($"to {label} fps", StringComparison.Ordinal));
        var video = (await Streams(result.OutputPath!)).Single(s => Text(s, "codec_type") == "video");
        var expected = (long)Math.Round(source.Info.DurationSeconds!.Value * half, MidpointRounding.AwayFromZero);
        var frames = long.Parse(Text(video, "nb_read_frames"), System.Globalization.CultureInfo.InvariantCulture);
        Assert.InRange(frames, expected - 1, expected + 1);
        var rate = Text(video, "avg_frame_rate").Split('/');
        Assert.Equal(half, double.Parse(rate[0], System.Globalization.CultureInfo.InvariantCulture) / double.Parse(rate[1], System.Globalization.CultureInfo.InvariantCulture), 2);
    }

    [Theory]
    [InlineData(ProResProfile.Hq, "yuv422p10le", "HQ")]
    [InlineData(ProResProfile.Proxy, "yuv422p10le", "Proxy")]
    [InlineData(ProResProfile.P4444, "yuva444p", "4444")]
    public async Task ProRes_profiles(ProResProfile profile, string pixelPrefix, string ffprobeProfile)
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("prores_alpha_ramp.mov"));

        var result = await Run(runner, Job(source, "prores", temp.Path, new ConversionOptions { ProResProfile = profile }));

        Assert.Equal(JobStatus.Done, result.Status);
        var video = (await Streams(result.OutputPath!)).First(s => Text(s, "codec_type") == "video");
        Assert.Equal("prores", Text(video, "codec_name"));
        Assert.StartsWith(pixelPrefix, Text(video, "pix_fmt"), StringComparison.Ordinal);
        Assert.Equal(ffprobeProfile, Text(video, "profile"));
    }

    [Theory]
    [InlineData(Mp4Quality.Standard)]
    [InlineData(Mp4Quality.Low)]
    public async Task Mp4_is_h264_and_aac(Mp4Quality quality)
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("hevc_aac.mp4"));

        var result = await Run(runner, Job(source, "mp4", temp.Path, new ConversionOptions { Mp4Quality = quality }));

        Assert.Equal(JobStatus.Done, result.Status);
        var streams = await Streams(result.OutputPath!);
        Assert.Equal("h264", Text(streams.Single(s => Text(s, "codec_type") == "video"), "codec_name"));
        Assert.Equal("yuv420p", Text(streams.Single(s => Text(s, "codec_type") == "video"), "pix_fmt"));
        Assert.Equal("aac", Text(streams.Single(s => Text(s, "codec_type") == "audio"), "codec_name"));
    }

    [Fact]
    public async Task Mp4_h265_is_hevc_tagged_hvc1_with_aac()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("h264_aac.mp4"));

        var result = await Run(runner, Job(source, "mp4_h265", temp.Path, new ConversionOptions { Mp4Quality = Mp4Quality.Low }));

        Assert.Equal(JobStatus.Done, result.Status);
        var streams = await Streams(result.OutputPath!);
        var video = streams.Single(s => Text(s, "codec_type") == "video");
        Assert.Equal("hevc", Text(video, "codec_name"));
        Assert.Equal("hvc1", Text(video, "codec_tag_string"));
        Assert.Equal("yuv420p", Text(video, "pix_fmt"));
        Assert.Equal("aac", Text(streams.Single(s => Text(s, "codec_type") == "audio"), "codec_name"));
    }

    [Fact]
    public async Task Wav_from_video_and_from_audio_keeps_the_sample_rate()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        foreach (var asset in new[] { "h264_aac.mp4", "audio_only.mp3" })
        {
            var source = await Source(Asset(asset));

            var result = await Run(runner, Job(source, "wav", temp.Path));

            Assert.Equal(JobStatus.Done, result.Status);
            var audio = (await Streams(result.OutputPath!)).Single();
            Assert.StartsWith("pcm_", Text(audio, "codec_name"), StringComparison.Ordinal);
            Assert.Equal(source.Info.SampleRate?.ToString(System.Globalization.CultureInfo.InvariantCulture), Text(audio, "sample_rate"));
        }
    }

    [Fact]
    public async Task Wav_from_two_tracks_merged_or_one_per_track()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("h264_two_audio.mp4"));
        Assert.Equal(2, source.AudioTrackCount);

        var merged = await Run(runner, Job(source, "wav", temp.Path, new ConversionOptions { WavAudioTracks = WavAudioTracks.AllInOne }));
        Assert.Equal(JobStatus.Done, merged.Status);
        var mergedStream = (await Streams(merged.OutputPath!)).Single();

        var options = new ConversionOptions { WavAudioTracks = WavAudioTracks.OnePerTrack };
        var parts = ConversionCatalog.Find("wav")!.Outputs(source, options);
        var channels = 0;
        foreach (var part in parts)
        {
            var result = await Run(runner, Job(source, "wav", temp.Path, options, part));
            Assert.Equal(JobStatus.Done, result.Status);
            Assert.EndsWith(part.NameSuffix + ".wav", result.OutputPath, StringComparison.Ordinal);
            channels += int.Parse(Text((await Streams(result.OutputPath!)).Single(), "channels"), System.Globalization.CultureInfo.InvariantCulture);
        }

        Assert.Equal(2, parts.Count);
        Assert.Equal(channels.ToString(System.Globalization.CultureInfo.InvariantCulture), Text(mergedStream, "channels"));
    }

    [Fact]
    public async Task Png_and_tiff_are_lossless_images_with_alpha()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var png = await Run(runner, Job(await Source(Asset("image.tiff")), "png", temp.Path));
        var tiff = await Run(runner, Job(await Source(Asset("image_alpha.png")), "tiff", temp.Path));

        Assert.Equal("png", Text((await Streams(png.OutputPath!)).Single(), "codec_name"));
        var tiffStream = (await Streams(tiff.OutputPath!)).Single();
        Assert.Equal("tiff", Text(tiffStream, "codec_name"));
        Assert.Contains("a", Text(tiffStream, "pix_fmt"), StringComparison.Ordinal);
        Assert.Equal(".tif", Path.GetExtension(tiff.OutputPath));
    }

    [Fact]
    public async Task An_image_becomes_a_still_video_with_an_exact_frame_count()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("image_alpha.png"));
        var options = new ConversionOptions { ImageDurationSeconds = 2, ImageFrameRate = "29.97" };

        foreach (var function in new[] { "hap_alpha", "prores", "mp4" })
        {
            var result = await Run(runner, Job(source, function, temp.Path, options));

            Assert.Equal(JobStatus.Done, result.Status);
            var streams = await Streams(result.OutputPath!);
            var video = streams.Single();
            Assert.Equal("60", Text(video, "nb_read_frames"));
            Assert.Equal("30000/1001", Text(video, "r_frame_rate"));
        }
    }

    [Fact]
    public async Task Source_in_the_same_folder_is_unchanged_and_the_output_sits_next_to_it()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await CopiedSource(temp, "audio_only.wav");
        var before = Hash(source.Path);
        var rules = new OutputRules { Suffix = "_copy" };
        var target = OutputNaming.Target(source.Path, ConversionCatalog.Find("wav")!, OutputPart.Whole, rules);
        Assert.Equal(OutputNaming.SameAsSource, OutputNaming.Target(source.Path, ConversionCatalog.Find("wav")!, OutputPart.Whole, new OutputRules()).Problem);

        var result = await Run(runner, new ConversionJob(new EquatableArray<ConversionSource>([source]), "wav", new ConversionOptions(), rules, target.Path!));

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal(Path.Combine(Path.GetDirectoryName(source.Path)!, "audio_only_copy.wav"), result.OutputPath);
        Assert.Equal(before, Hash(source.Path));
    }

    [Fact]
    public async Task Cancel_stops_ffmpeg_and_leaves_no_partial_file()
    {
        using var temp = new TempFolder();
        var (runner, journal, log) = Runner(temp);
        var source = await Source(Asset("image.png"));

        // An hour of 60 fps ProRes XQ: far longer than the test waits.
        var job = Job(source, "prores", temp.Path, new ConversionOptions { ImageDurationSeconds = 3600, ImageFrameRate = "60", ProResProfile = ProResProfile.Xq });
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var progressed = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var run = Run(runner, job, (fraction, _) =>
        {
            if (fraction > 0)
            {
                progressed.TrySetResult();
            }
        }, cts.Token);

        await progressed.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken);
        Assert.NotEmpty(Directory.EnumerateFiles(temp.Path, "*.part"));
        var watch = System.Diagnostics.Stopwatch.StartNew();
        await cts.CancelAsync();
        var ended = await Task.WhenAny(run, Task.Delay(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        Assert.True(ended == run, $"Not ended {watch.ElapsedMilliseconds} ms after cancel. ffmpeg processes: {System.Diagnostics.Process.GetProcessesByName("ffmpeg").Length}; "
            + $"run status {run.Status}; parts: {string.Join(", ", Directory.EnumerateFiles(temp.Path, "*.part"))}. Log:\n{string.Join("\n", log.Entries.Select(e => $"{e.Level} {e.Message}"))}");
        var result = await run;
        TestContext.Current.SendDiagnosticMessage($"Cancel took {watch.ElapsedMilliseconds} ms");

        Assert.Equal(JobStatus.Cancelled, result.Status);
        NoPartialFiles(temp.Path);
        Assert.False(File.Exists(job.OutputPath));
        Assert.Equal(0, journal.CleanLeftovers());
        Assert.Equal("", File.ReadAllText(temp.Combine("journal", "partial-outputs.txt")));
    }

    [Fact]
    public async Task A_failing_conversion_reports_ffmpeg_and_deletes_its_file()
    {
        using var temp = new TempFolder();
        var (runner, _, log) = Runner(temp);
        var info = new MediaInfo { Kind = Core.Listing.MediaKind.Video, Width = 160, Height = 90, DurationSeconds = 1, HasAudio = false };
        var job = Job(new ConversionSource(Asset("not_media.mp4"), info), "mp4", temp.Path);

        var result = await Run(runner, job);

        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.StartsWith("ffmpeg", result.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.EnumerateFiles(temp.Path));
        Assert.True(log.Contains(LogLevel.Info, "Conversion MP4 (H.264): -hide_banner"));
        Assert.True(log.Contains(LogLevel.Warning, "Conversion failed (exit"));
    }

    [Fact]
    public async Task Preflight_failures_write_nothing()
    {
        using var temp = new TempFolder();
        var source = await Source(Asset("h264_aac.mp4"));

        var full = await Run(Runner(temp, new FixedDisk(1024)).Runner, Job(source, "hap", temp.Path));
        Assert.Equal(JobStatus.Failed, full.Status);
        Assert.StartsWith("Not enough free space in ", full.Message, StringComparison.Ordinal);

        var missingFolder = await Run(Runner(temp).Runner, Job(source, "hap", temp.Combine("gone")));
        Assert.Contains("does not exist", missingFolder.Message, StringComparison.Ordinal);

        var missingSource = await Run(Runner(temp).Runner, Job(source with { Path = temp.Combine("nothing.mp4") }, "hap", temp.Path));
        Assert.Equal("The source file is no longer there.", missingSource.Message);
        Assert.Empty(Directory.EnumerateFiles(temp.Path));
    }

    [Fact]
    public async Task An_output_that_appears_meanwhile_is_never_replaced_unless_overwrite_was_chosen()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("audio_only.mp3"));
        var job = Job(source, "wav", temp.Path);
        await File.WriteAllTextAsync(job.OutputPath, "user file", TestContext.Current.CancellationToken);

        var kept = await Run(runner, job);
        Assert.Equal(temp.Combine("audio_only_2.wav"), kept.OutputPath);
        Assert.Equal("user file", await File.ReadAllTextAsync(job.OutputPath, TestContext.Current.CancellationToken));

        var replaced = await Run(runner, job with { MayReplaceOutput = true });
        Assert.Equal(job.OutputPath, replaced.OutputPath);
        Assert.NotEqual("user file", await File.ReadAllTextAsync(job.OutputPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Overwrite_chosen_but_the_setting_turned_off_before_the_end_keeps_the_existing_file()
    {
        // Decision R2-3: the setting is read again when the output is published
        using var temp = new TempFolder();
        var allow = true;
        var (runner, _, _) = Runner(temp, allowOverwrite: () => allow);
        var source = await Source(Asset("audio_only.mp3"));
        var job = Job(source, "wav", temp.Path) with { MayReplaceOutput = true };
        await File.WriteAllTextAsync(job.OutputPath, "user file", TestContext.Current.CancellationToken);
        allow = false;

        var result = await Run(runner, job);

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal(temp.Combine("audio_only_2.wav"), result.OutputPath);
        Assert.Equal("user file", await File.ReadAllTextAsync(job.OutputPath, TestContext.Current.CancellationToken));
        Assert.Contains(result.Notes, n => n.Contains("Allow overwriting files was turned off", StringComparison.Ordinal));

        allow = true;
        var replaced = await Run(runner, job);
        Assert.Equal(job.OutputPath, replaced.OutputPath);
        Assert.NotEqual("user file", await File.ReadAllTextAsync(job.OutputPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task Overwrite_never_replaces_a_file_another_job_of_the_queue_uses()
    {
        using var temp = new TempFolder();
        var (runner, _, _) = Runner(temp);
        var source = await Source(Asset("audio_only.mp3"));
        var job = Job(source, "wav", temp.Path) with { MayReplaceOutput = true };
        await File.WriteAllTextAsync(job.OutputPath, "next job's source", TestContext.Current.CancellationToken);

        var result = await runner.RunAsync(job, (_, _) => { }, p => string.Equals(p, job.OutputPath, StringComparison.OrdinalIgnoreCase), new PauseGate(), TestContext.Current.CancellationToken);

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal(temp.Combine("audio_only_2.wav"), result.OutputPath);
        Assert.Equal("next job's source", await File.ReadAllTextAsync(job.OutputPath, TestContext.Current.CancellationToken));
        Assert.Contains(result.Notes, n => n.Contains("used by another job", StringComparison.Ordinal));
    }

    [Fact]
    public async Task The_queue_service_runs_jobs_in_parallel_and_tells_the_outcome()
    {
        using var temp = new TempFolder();
        var (runner, _, log) = Runner(temp);
        var keepAwake = new NoKeepAwake();
        using var service = new RenderQueueService([runner], new SystemClock(), log, keepAwake) { ParallelJobs = 2 };
        var ended = new List<QueueEntry>();
        var outcome = new TaskCompletionSource<QueueOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.JobEnded += (entry, _) =>
        {
            lock (ended)
            {
                ended.Add(entry);
            }
        };
        service.QueueEnded += o => outcome.TrySetResult(o);
        var source = await Source(Asset("h264_aac.mp4"));

        service.Add([Job(source, "hap", temp.Path), Job(source, "mp4", temp.Path), Job(source, "wav", temp.Path)]);
        service.Start();

        Assert.Equal(QueueOutcome.Success, await outcome.Task.WaitAsync(TimeSpan.FromSeconds(120), TestContext.Current.CancellationToken));
        Assert.Equal(3, ended.Count);
        Assert.All(ended, e => Assert.Equal(JobStatus.Done, e.Status));
        Assert.Equal(1, keepAwake.Activations);
        Assert.False(keepAwake.Active);
        Assert.Equal(3, Directory.EnumerateFiles(temp.Path).Count());
    }

    [Fact]
    public async Task Cancel_all_in_the_service_ends_running_and_queued_jobs_with_no_sound()
    {
        using var temp = new TempFolder();
        var (runner, _, log) = Runner(temp);
        using var service = new RenderQueueService([runner], new SystemClock(), log, new NoKeepAwake());
        var outcome = new TaskCompletionSource<QueueOutcome>(TaskCreationOptions.RunContinuationsAsynchronously);
        service.QueueEnded += o => outcome.TrySetResult(o);
        var source = await Source(Asset("image.png"));
        var options = new ConversionOptions { ImageDurationSeconds = 3600, ImageFrameRate = "60", ProResProfile = ProResProfile.Xq };

        service.Add([Job(source, "prores", temp.Path, options), Job(source, "hap", temp.Path, options)]);
        service.Start();
        for (var i = 0; i < 600 && service.State.Snapshot()[0].Progress is not > 0; i++)
        {
            await Task.Delay(50, TestContext.Current.CancellationToken);
        }

        service.CancelAll();

        Assert.Equal(QueueOutcome.None, await outcome.Task.WaitAsync(TimeSpan.FromSeconds(60), TestContext.Current.CancellationToken));
        await service.WhenIdleAsync(TimeSpan.FromSeconds(60));
        Assert.All(service.State.Snapshot(), e => Assert.Equal(JobStatus.Cancelled, e.Status));
        Assert.Empty(Directory.EnumerateFiles(temp.Path));
    }

    [Fact]
    public async Task Jobs_wait_for_start_and_pause_freezes_ffmpeg_until_resume()
    {
        using var temp = new TempFolder();
        var (runner, _, log) = Runner(temp);
        var keepAwake = new NoKeepAwake();
        using var service = new RenderQueueService([runner], new SystemClock(), log, keepAwake);
        var source = await Source(Asset("image.png"));
        var options = new ConversionOptions { ImageDurationSeconds = 3600, ImageFrameRate = "60", ProResProfile = ProResProfile.Xq };
        var token = TestContext.Current.CancellationToken;

        service.Add([Job(source, "prores", temp.Path, options)]);
        await Task.Delay(500, token);
        Assert.Equal(JobStatus.Queued, service.State.Snapshot()[0].Status);
        Assert.False(keepAwake.Active);

        service.Start();
        for (var i = 0; i < 600 && service.State.Snapshot()[0].Progress is not > 0; i++)
        {
            await Task.Delay(50, token);
        }

        service.Pause();
        Assert.True(service.State.IsPaused);
        Assert.False(keepAwake.Active);

        // Lines already written by ffmpeg may still arrive; after that nothing moves
        await Task.Delay(700, token);
        var frozen = service.State.Snapshot()[0].Progress;
        await Task.Delay(1500, token);
        Assert.Equal(frozen, service.State.Snapshot()[0].Progress);
        Assert.Equal(JobStatus.Running, service.State.Snapshot()[0].Status);

        service.Start();
        Assert.True(keepAwake.Active);
        for (var i = 0; i < 200 && service.State.Snapshot()[0].Progress <= frozen; i++)
        {
            await Task.Delay(50, token);
        }

        Assert.True(service.State.Snapshot()[0].Progress > frozen, "the job goes on after Resume");

        // Cancel while paused still ends ffmpeg and deletes its file
        service.Pause();
        service.CancelAll();
        await service.WhenIdleAsync(TimeSpan.FromSeconds(60));
        Assert.Equal(JobStatus.Cancelled, service.State.Snapshot()[0].Status);
        Assert.False(service.State.IsPaused);
        Assert.Empty(Directory.EnumerateFiles(temp.Path));
    }

    [Fact]
    public void The_journal_deletes_only_listed_part_files_of_ended_instances()
    {
        using var temp = new TempFolder();
        var leftover = temp.Combine("a.mov.part");
        var running = temp.Combine("b.mov.part");
        var notPart = temp.Combine("c.mov");
        foreach (var file in new[] { leftover, running, notPart, temp.Combine("unlisted.mov.part") })
        {
            File.WriteAllText(file, "x");
        }

        var journalPath = temp.Combine("partial-outputs.txt");
        File.WriteAllText(journalPath, $"999991\t{leftover}\n999992\t{running}\n999991\t{notPart}\n");
        var journal = new PartialOutputJournal(journalPath, new PhysicalFileSystem(), new MemoryLog(), pid => pid == 999992);

        Assert.Equal(1, journal.CleanLeftovers());

        Assert.False(File.Exists(leftover));
        Assert.True(File.Exists(running));
        Assert.True(File.Exists(notPart));
        Assert.True(File.Exists(temp.Combine("unlisted.mov.part")));
        Assert.Contains("999992", File.ReadAllText(journalPath), StringComparison.Ordinal);
    }

    [Fact]
    public void Free_space_is_read_for_local_folders()
    {
        Assert.True(new WindowsDiskSpace().FreeBytes(Path.GetTempPath()) > 0);
        Assert.Null(new WindowsDiskSpace().FreeBytes(@"Q:\surely\not\here\" + Guid.NewGuid().ToString("N")));
    }
}
