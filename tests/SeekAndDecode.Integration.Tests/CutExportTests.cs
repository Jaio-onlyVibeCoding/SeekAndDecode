using System.Globalization;
using System.Security.Cryptography;
using System.Text.Json;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Slideshow;
using SeekAndDecode.Infrastructure.Conversion;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Real Cutter exports (spec/59 "Acceptance"): durations with ffprobe, first and last frames against frames decoded independently.</summary>
public sealed class CutExportTests
{
    private static string Asset(string name) => Path.Combine(TestEnvironment.AssetsDir, name);

    private static Func<CancellationToken, Task<ToolPaths?>> Tools => _ => Task.FromResult<ToolPaths?>(new ToolPaths(TestEnvironment.FfmpegDir));

    private static string Ffprobe => Path.Combine(TestEnvironment.FfmpegDir, "ffprobe.exe");

    private static string Ffmpeg => Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    private static async Task<string> Run(string exe, params string[] args)
    {
        var result = await new ProcessRunner().RunAsync(new ProcessRequest(exe, args, TimeSpan.FromSeconds(120)), Token);
        Assert.True(result.Succeeded, result.StandardError);
        return result.StandardOutput;
    }

    /// <summary>The file as the Cutter page sees it: its analysis, and for a video the seek offset and the key frames of the frame index.</summary>
    private static async Task<CutSource> Open(string path)
    {
        var probe = await new FfprobeMediaProber(new ProcessRunner(), Tools, new MemoryLog()).ProbeAsync(path, new FileInfo(path).Length, Token);
        var source = CutSource.From(path, MediaProbeState.Done, probe.Info)!;
        Assert.NotNull(source);
        if (source.Kind != MediaKind.Video)
        {
            return source;
        }

        var builder = new FrameIndexBuilder();
        foreach (var line in (await Run(Ffprobe, [.. FrameCommands.IndexArguments(path)])).Split('\n'))
        {
            builder.Add(line);
        }

        var index = builder.Snapshot(complete: true);
        using var format = JsonDocument.Parse(await Run(Ffprobe, "-v", "error", "-print_format", "json", "-show_entries", "format=start_time", "file:" + path));
        var start = double.Parse(format.RootElement.GetProperty("format").GetProperty("start_time").GetString()!, CultureInfo.InvariantCulture);
        var first = index.TimeOf(0);
        return source with { SeekOffset = first - start };
    }

    private static async Task<JobRunResult> Export(TempFolder temp, CutJob job, CancellationToken? token = null, Action<double?, double?>? progress = null)
    {
        var log = new MemoryLog();
        var files = new PhysicalFileSystem();
        var journal = new PartialOutputJournal(temp.Combine("journal", "partial-outputs.txt"), files, log);
        var runner = new StepJobRunner(Tools, files, new WindowsDiskSpace(), new FfprobeMediaProber(new ProcessRunner(), Tools, log), journal, log);
        Assert.True(runner.CanRun(job));
        return await runner.RunAsync(job, progress ?? ((_, _) => { }), _ => false, new PauseGate(), token ?? Token);
    }

    private static CutJob Job(TempFolder temp, CutSource source, IReadOnlyList<CutPart> parts, CutExport? export = null, CutJoins? joins = null, int? part = null)
    {
        export ??= new CutExport();
        var name = Path.GetFileNameWithoutExtension(source.Path) + "_cut" + (part is { } p ? $"_part{p + 1:00}" : "") + CutFormats.Extension(source, export);
        return new CutJob(source, new(parts), joins ?? new CutJoins(), export, temp.Combine(name), part);
    }

    private static async Task<JsonElement[]> Streams(string path)
    {
        using var json = JsonDocument.Parse(await Run(Ffprobe, "-v", "error", "-print_format", "json", "-count_frames", "-show_streams", "-show_format", "file:" + path));
        return [.. json.RootElement.GetProperty("streams").EnumerateArray().Select(s => s.Clone())];
    }

    private static string Text(JsonElement stream, string name) => stream.TryGetProperty(name, out var value) ? value.ToString() : "";

    private static JsonElement Video(JsonElement[] streams) => streams.Single(s => Text(s, "codec_type") == "video");

    private static int Frames(JsonElement[] streams) => int.Parse(Text(Video(streams), "nb_read_frames"), CultureInfo.InvariantCulture);

    private static double AudioSeconds(JsonElement[] streams) =>
        double.Parse(Text(streams.First(s => Text(s, "codec_type") == "audio"), "duration"), CultureInfo.InvariantCulture);

    /// <summary>Frame <paramref name="n"/> in presentation order, as small RGB, decoded from the start (exact, independent of the Cutter).</summary>
    private static async Task<byte[]> FrameAt(string path, int n) => await TryFrameAt(path, n) ?? throw new InvalidOperationException($"no frame {n} in {path}");

    private static async Task<byte[]?> TryFrameAt(string path, int n)
    {
        var raw = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".rgb");
        try
        {
            await Run(Ffmpeg, "-v", "error", "-i", "file:" + path, "-vf", $"select=eq(n\\,{n}),scale=80:46:flags=area", "-frames:v", "1", "-fps_mode", "passthrough",
                "-f", "rawvideo", "-pix_fmt", "rgb24", "-y", "file:" + raw);
            var bytes = File.Exists(raw) ? await File.ReadAllBytesAsync(raw, Token) : [];
            return bytes.Length > 0 ? bytes : null;
        }
        finally
        {
            File.Delete(raw);
        }
    }

    private static double Difference(byte[] a, byte[] b) => a.Zip(b).Average(p => Math.Abs(p.First - p.Second));

    /// <summary>The output frame is source frame <paramref name="expected"/>: closer to it than to the frames next to it, and close.</summary>
    private static async Task AssertSameFrame(string output, int outputFrame, string source, int expected, double limit)
    {
        var frame = await FrameAt(output, outputFrame);
        var same = Difference(frame, await FrameAt(source, expected));
        foreach (var neighbour in new[] { expected - 1, expected + 1 }.Where(n => n >= 0))
        {
            if (await TryFrameAt(source, neighbour) is { } next)
            {
                var other = Difference(frame, next);
                Assert.True(same < other, $"output frame {outputFrame} is closer to source frame {neighbour} ({other:0.00}) than to {expected} ({same:0.00})");
            }
        }

        Assert.True(same <= limit, $"output frame {outputFrame} differs from source frame {expected} by {same:0.00}");
    }

    private static string Hash(string path) => Convert.ToHexString(SHA256.HashData(File.ReadAllBytes(path)));

    private static void AssertNothingLeft(TempFolder temp, params string[] keep)
    {
        Assert.Equal(keep.Order(), Directory.GetFiles(temp.Path, "*", SearchOption.TopDirectoryOnly).Select(Path.GetFileName).Order());
        var journal = temp.Combine("journal", "partial-outputs.txt");
        Assert.True(!File.Exists(journal) || File.ReadAllText(journal).Trim().Length == 0, "the journal still lists a partial output");
    }

    [Theory]
    [InlineData("h264_aac.mp4", "h264", 8)]
    [InlineData("hevc_aac.mp4", "hevc", 8)]
    [InlineData("hap.mov", "hap", 10)]
    [InlineData("prores_422.mov", "prores", 4)]
    public async Task Exact_head_cut_keeps_the_marked_frames_in_the_source_format(string asset, string codec, double limit)
    {
        using var temp = new TempFolder();
        var source = await Open(Asset(asset));
        var hash = Hash(source.Path);

        // Frames 5 to 14 (0.2 s to 0.6 s at 25 fps).
        var job = Job(temp, source, [new CutPart(0.2, 0.6)]);
        var result = await Export(temp, job);

        Assert.Equal(JobStatus.Done, result.Status);
        var streams = await Streams(result.OutputPath!);
        Assert.Equal(codec, Text(Video(streams), "codec_name"));
        Assert.Equal(10, Frames(streams));
        await AssertSameFrame(result.OutputPath!, 0, source.Path, 5, limit);
        await AssertSameFrame(result.OutputPath!, 9, source.Path, 14, limit);
        if (source.HasAudio)
        {
            Assert.Equal(0.4, AudioSeconds(streams), 2);
        }

        Assert.Equal(hash, Hash(source.Path));
        AssertNothingLeft(temp, Path.GetFileName(result.OutputPath!));
    }

    [Fact]
    public async Task Exact_middle_cut_joins_head_and_tail()
    {
        using var temp = new TempFolder();
        var source = await Open(Asset("h264_aac.mp4"));

        // Remove frames 8 to 17: keep 0-7 and 18-24.
        var parts = CutParts.Remove([], 0.32, 0.72, source.DurationSeconds);
        var result = await Export(temp, Job(temp, source, parts));

        Assert.Equal(JobStatus.Done, result.Status);
        var streams = await Streams(result.OutputPath!);
        Assert.Equal(15, Frames(streams));
        Assert.Equal(0.6, AudioSeconds(streams), 2);
        await AssertSameFrame(result.OutputPath!, 7, source.Path, 7, 8);
        await AssertSameFrame(result.OutputPath!, 8, source.Path, 18, 8);
        await AssertSameFrame(result.OutputPath!, 14, source.Path, 24, 8);
    }

    [Fact]
    public async Task Exact_tail_cut_with_a_crossfade_and_fades_gets_shorter_by_the_crossfade()
    {
        using var temp = new TempFolder();
        var source = await Open(Asset("h264_aac.mp4"));
        var joins = new CutJoins { FadeInSeconds = 0.08, FadeOutSeconds = 0.08, Default = new CutJoin(CutJoinKind.Crossfade, 0.12) };

        var result = await Export(temp, Job(temp, source, [new CutPart(0, 0.4), new CutPart(0.6, 1.0)], joins: joins));

        Assert.Equal(JobStatus.Done, result.Status);
        var streams = await Streams(result.OutputPath!);
        Assert.Equal(17, Frames(streams));
        Assert.Equal(0.68, AudioSeconds(streams), 2);
    }

    [Fact]
    public async Task Exact_variable_frame_rate_becomes_constant_and_starts_on_the_mark()
    {
        using var temp = new TempFolder();
        var source = await Open(Asset("h264_vfr.mp4"));
        Assert.True(source.IsVariableFrameRate);

        // The source shows frames 0, 1, 5, 6, 10... of a 25 fps clock: 0.2 s is the 3rd frame shown (index 2).
        var result = await Export(temp, Job(temp, source, [new CutPart(0.2, 0.6)]));

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Contains(result.Notes, n => n.StartsWith("Variable frame rate", StringComparison.Ordinal));
        var streams = await Streams(result.OutputPath!);
        Assert.Equal(source.Rate!.Value.Value * 0.4, Frames(streams), 0);
        await AssertSameFrame(result.OutputPath!, 0, source.Path, 2, 8);
    }

    [Fact]
    public async Task Exact_seeks_from_the_container_start_of_a_file_that_starts_late()
    {
        using var temp = new TempFolder();
        var source = await Open(Asset("h264_start_offset.ts"));

        var result = await Export(temp, Job(temp, source, [new CutPart(0.4, 0.8)]));

        Assert.Equal(JobStatus.Done, result.Status);
        await AssertSameFrame(result.OutputPath!, 0, source.Path, 10, 8);
    }

    [Fact]
    public async Task Wav_cuts_land_on_the_sample()
    {
        using var temp = new TempFolder();
        var source = await Open(Asset("audio_only.wav"));
        var hash = Hash(source.Path);

        var result = await Export(temp, Job(temp, source, [new CutPart(0.25, 0.75)], new CutExport()));

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.EndsWith(".wav", result.OutputPath, StringComparison.Ordinal);
        Assert.Equal(0.5, AudioSeconds(await Streams(result.OutputPath!)), 3);
        Assert.Equal(hash, Hash(source.Path));
    }

    [Fact]
    public async Task All_audio_tracks_are_kept_when_asked()
    {
        using var temp = new TempFolder();
        var source = await Open(Asset("h264_two_audio.mp4"));
        Assert.Equal(2, source.AudioTracks);

        var all = await Export(temp, Job(temp, source, [new CutPart(0, 0.4)], new CutExport { AllAudioTracks = true }));

        Assert.Equal(JobStatus.Done, all.Status);
        Assert.Equal(2, (await Streams(all.OutputPath!)).Count(s => Text(s, "codec_type") == "audio"));
    }

    [Fact]
    public async Task A_video_exported_as_sound_only()
    {
        using var temp = new TempFolder();
        var source = await Open(Asset("h264_aac.mp4"));

        var result = await Export(temp, Job(temp, source, [new CutPart(0.2, 0.6)], new CutExport { AudioOnly = true }));

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.EndsWith(".m4a", result.OutputPath, StringComparison.Ordinal);
        var streams = await Streams(result.OutputPath!);
        Assert.DoesNotContain(streams, s => Text(s, "codec_type") == "video");
        Assert.Equal(0.4, AudioSeconds(streams), 1);
    }

    [Fact]
    public async Task Each_part_as_its_own_file_writes_one_file_per_job_with_its_fades()
    {
        using var temp = new TempFolder();
        var source = await Open(Asset("h264_aac.mp4"));
        IReadOnlyList<CutPart> parts = [new CutPart(0, 0.4), new CutPart(0.6, 1.0)];
        var export = new CutExport { EachPart = true };
        var joins = new CutJoins { FadeInSeconds = 0.08 };

        var second = await Export(temp, Job(temp, source, parts, export, joins, part: 1));

        Assert.Equal(JobStatus.Done, second.Status);
        Assert.EndsWith("h264_aac_cut_part02.mp4", second.OutputPath, StringComparison.Ordinal);
        Assert.Equal(10, Frames(await Streams(second.OutputPath!)));
        await AssertSameFrame(second.OutputPath!, 9, source.Path, 24, 8);
    }

    [Fact]
    public async Task An_output_that_is_the_source_is_refused_and_the_source_stays()
    {
        using var temp = new TempFolder();
        var copy = temp.Combine("clip.mp4");
        File.Copy(Asset("h264_aac.mp4"), copy);
        var source = await Open(copy);
        var bytes = await File.ReadAllBytesAsync(copy, Token);

        var job = new CutJob(source, new([new CutPart(0, 0.4)]), new CutJoins(), new CutExport(), copy, MayReplaceOutput: true);
        var result = await Export(temp, job);

        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Contains("file being cut", result.Message, StringComparison.Ordinal);
        Assert.Equal(bytes, await File.ReadAllBytesAsync(copy, Token));
    }

    [Theory]
    [InlineData("audio_only.wav")]
    [InlineData("h264_aac.mp4")]
    public async Task The_waveform_is_read_in_the_background(string asset)
    {
        var source = await Open(Asset(asset));

        var waveform = await new FfmpegWaveformReader(Tools, new MemoryLog()).ReadAsync(source.Path, 0, source.DurationSeconds!.Value, Token);

        Assert.NotNull(waveform);
        Assert.Equal(WaveformCommand.Columns, waveform.Peaks.Count);
        Assert.True(waveform.Peaks.Max() > 0.05f);
        Assert.Null(await new FfmpegWaveformReader(Tools, new MemoryLog()).ReadAsync(Asset("h264_no_audio.mp4"), 0, 1, Token));
    }

    [Theory]
    [InlineData("audio_only.wav")]
    [InlineData("h264_aac.mp4")]
    public async Task The_scrub_arguments_decode_stereo_pcm_of_the_chunk_asked(string asset)
    {
        // Decoding only: tests never make a sound (the winmm part is tried by hand at the checkpoint)
        using var process = StreamingProcess.TryStart(Ffmpeg, ScrubCommand.Arguments(Asset(asset), 0, 0.25, ScrubCommand.ReverseChunkSeconds), null, out var error);
        Assert.NotNull(process);
        using var memory = new MemoryStream();
        await process.Output.CopyToAsync(memory, Token);

        Assert.Equal(ScrubCommand.ReverseChunkSeconds, ScrubCommand.SecondsOf(memory.Length), 2);
        var pcm = memory.ToArray();
        Assert.Equal(pcm.Length - (pcm.Length % ScrubCommand.BytesPerFrame), ScrubCommand.Reverse(pcm));
    }

    [Theory]
    [InlineData(1)]
    [InlineData(-1)]
    public async Task The_scrubber_plays_through_winmm_and_reports_the_time_heard(int direction)
    {
        // A silent file: the real device plays, nobody hears it
        using var temp = new TempFolder();
        var silence = temp.Combine("silence.wav");
        await Run(Ffmpeg, "-v", "error", "-f", "lavfi", "-i", "anullsrc=r=48000:cl=stereo", "-t", "3", "-c:a", "pcm_s16le", "file:" + silence);
        var log = new MemoryLog();
        using var scrubber = new SeekAndDecode.Infrastructure.Sound.WinmmAudioScrubber(Tools, log);
        string LogText() => string.Join(Environment.NewLine, log.Entries.Select(e => e.Message + " " + e.Exception?.Message));
        var heard = 0.0;
        scrubber.Start(silence, 0, direction > 0 ? 0.5 : 2.5, direction, s => Volatile.Write(ref heard, s));

        var deadline = DateTime.UtcNow.AddSeconds(5);
        while (Volatile.Read(ref heard) < 0.3 && DateTime.UtcNow < deadline && !LogText().Contains("no sound device", StringComparison.Ordinal))
        {
            await Task.Delay(20, Token);
        }

        scrubber.StopSound();
        Assert.SkipWhen(LogText().Contains("no sound device", StringComparison.Ordinal), "No sound device on this machine");
        Assert.True(Volatile.Read(ref heard) >= 0.3, LogText());
        Assert.DoesNotContain("failed", LogText(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_preview_edl_starts_parts_at_the_files_own_timestamps()
    {
        // mpv's EDL reads the file's own timestamps, unlike ffmpeg's -ss: this file starts at 1.48 s, so 0.2 s into it is 1.68
        var path = Asset("h264_start_offset.ts");
        Assert.True(await FramesPlayed(CutterPage.PreviewUrl(path, [(1.48 + 0.2, 0.4)])) > 0);
        Assert.Equal(0, await FramesPlayed(CutterPage.PreviewUrl(path, [(0.2, 0.4)])));

        static async Task<int> FramesPlayed(string url)
        {
            using var temp = new TempFolder();
            var mpv = Path.Combine(TestEnvironment.FfmpegDir, "mpv.exe");
            // No frames is an error for mpv: its exit code is not looked at
            await new ProcessRunner().RunAsync(new ProcessRequest(mpv, ["--no-config", "--ao=null", "--vo=image", "--vo-image-format=png", "--vo-image-outdir=" + temp.Path, url], TimeSpan.FromSeconds(60)), Token);
            return Directory.GetFiles(temp.Path, "*.png").Length;
        }
    }

    [Fact]
    public async Task Cancel_leaves_no_partial_file()
    {
        using var temp = new TempFolder();
        var sources = temp.Combine("sources");
        Directory.CreateDirectory(sources);
        var longClip = Path.Combine(sources, "long.mp4");
        await Run(Ffmpeg, "-v", "error", "-f", "lavfi", "-i", "testsrc2=size=1280x720:rate=25:duration=40", "-c:v", "libx264", "-preset", "ultrafast", "-pix_fmt", "yuv420p", "file:" + longClip);
        var source = await Open(longClip);
        var hash = Hash(longClip);
        var job = Job(temp, source, [new CutPart(0, 20), new CutPart(25, 40)],
            new CutExport { SameAsSource = false, Format = new SlideshowOutput { VideoFunction = "prores", CodecOptions = new() { ProResProfile = Core.Conversion.ProResProfile.Xq } } });
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);
        var started = new TaskCompletionSource();

        var running = Export(temp, job, cancel.Token, (f, _) => { if (f > 0) { started.TrySetResult(); } });
        await started.Task.WaitAsync(TimeSpan.FromSeconds(60), Token);
        await cancel.CancelAsync();
        var result = await running;

        Assert.Equal(JobStatus.Cancelled, result.Status);
        AssertNothingLeft(temp);
        Assert.Equal(hash, Hash(longClip));
    }
}
