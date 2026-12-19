using System.Collections.Concurrent;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Really runs ffprobe on the generated assets (spec/40, spec/70).</summary>
public class MediaProbeTests
{
    private static string Asset(string name) => Path.Combine(TestEnvironment.AssetsDir, name);

    private static FfprobeMediaProber Prober(IProcessRunner? runner = null, IAppLog? log = null) =>
        new(runner ?? new ProcessRunner(), _ => Task.FromResult<ToolPaths?>(new ToolPaths(TestEnvironment.FfmpegDir)), log ?? new NullLog());

    private static async Task<MediaParseResult> Probe(string path)
    {
        var size = new FileInfo(path.StartsWith(@"\\?\", StringComparison.Ordinal) ? path : Path.GetFullPath(path)).Length;
        return await Prober().ProbeAsync(path, size, TestContext.Current.CancellationToken);
    }

    /// <summary>Read as a sequence, f%03d.png would give the values of the file next to it, silently.</summary>
    [Theory]
    [InlineData("png")]
    [InlineData("jpg")]
    [InlineData("tif")]
    public async Task A_percent_in_an_image_name_reads_that_file_and_not_the_one_next_to_it(string extension)
    {
        using var temp = new TempFolder();
        var file = Path.Combine(temp.Path, $"f%03d.{extension}");
        var neighbour = Path.Combine(temp.Path, $"f001.{extension}");
        var ffmpeg = Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe");
        foreach (var (target, size) in new[] { (file, "64x64"), (neighbour, "200x200") })
        {
            var runner = new ProcessRunner();
            var result = await runner.RunAsync(
                new ProcessRequest(ffmpeg, ["-v", "error", "-f", "lavfi", "-i", $"color=red:s={size}:d=0.04", "-frames:v", "1", "-update", "1", "-y", "file:" + target], TimeSpan.FromSeconds(30)),
                TestContext.Current.CancellationToken);
            Assert.True(File.Exists(target), result.StandardError);
        }

        var parsed = await Prober().ProbeAsync(file, new FileInfo(file).Length, TestContext.Current.CancellationToken);

        Assert.Equal(64, parsed.Info!.Width);
    }

    [Theory]
    [InlineData("h264_aac.mp4", MediaKind.Video, "H.264", "AAC", "160x90")]
    [InlineData("hevc_aac.mp4", MediaKind.Video, "HEVC", "AAC", "160x90")]
    [InlineData("h264_no_audio.mp4", MediaKind.Video, "H.264", "", "160x90")]
    [InlineData("h264_vfr.mp4", MediaKind.Video, "H.264", "", "160x90")]
    [InlineData("h264_rotated90.mp4", MediaKind.Video, "H.264", "", "90x160")]
    [InlineData("h264_10bit.mp4", MediaKind.Video, "H.264", "", "160x90")]
    [InlineData("h264_interlaced.mp4", MediaKind.Video, "H.264", "", "160x92")]
    [InlineData("h264_two_audio.mp4", MediaKind.Video, "H.264", "AAC", "160x90")]
    [InlineData("h264_matroska.mkv", MediaKind.Video, "H.264", "", "160x90")]
    [InlineData("hap.mov", MediaKind.Video, "HAP", "", "160x92")]
    [InlineData("hap_alpha.mov", MediaKind.Video, "HAP Alpha", "", "160x92")]
    [InlineData("hap_q.mov", MediaKind.Video, "HAP Q", "", "160x92")]
    [InlineData("prores_422.mov", MediaKind.Video, "ProRes 422", "", "160x92")]
    [InlineData("prores_4444_alpha.mov", MediaKind.Video, "ProRes 4444", "", "160x92")]
    [InlineData("dnxhr_hq.mov", MediaKind.Video, "DNxHR HQ", "", "256x120")]
    [InlineData("vp9.webm", MediaKind.Video, "VP9", "", "160x90")]
    [InlineData("truncated.mp4", MediaKind.Video, "H.264", "AAC", "160x90")]
    [InlineData("audio_only.wav", MediaKind.Audio, "", "PCM 16-bit", "")]
    [InlineData("audio_only.mp3", MediaKind.Audio, "", "MP3", "")]
    [InlineData("audio_cover_art.mp3", MediaKind.Audio, "", "MP3", "")]
    [InlineData("image.png", MediaKind.Image, "PNG", "", "160x90")]
    [InlineData("image_alpha.png", MediaKind.Image, "PNG", "", "160x90")]
    [InlineData("image.jpg", MediaKind.Image, "JPEG", "", "160x90")]
    [InlineData("image.tiff", MediaKind.Image, "TIFF", "", "160x90")]
    public async Task Reads_every_asset(string name, MediaKind kind, string video, string audio, string resolution)
    {
        var result = await Probe(Asset(name));
        Assert.Null(result.Error);
        Assert.Equal(kind, result.Info!.Kind);
        Assert.Equal(video, MediaValues.Read(result.Info, MediaField.VideoCodec).Text);
        Assert.Equal(audio, MediaValues.Read(result.Info, MediaField.AudioCodec).Text);
        Assert.Equal(resolution, MediaValues.Read(result.Info, MediaField.Resolution).Text);
    }

    [Theory]
    [InlineData("zero_byte.mp4", "empty")]
    [InlineData("not_media.mp4", "Not a readable media file")]
    public async Task Unreadable_files_give_a_reason(string name, string reason)
    {
        var result = await Probe(Asset(name));
        Assert.Null(result.Info);
        Assert.Contains(reason, result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_file_that_is_gone_gives_a_reason()
    {
        var result = await Prober().ProbeAsync(Asset("no_such_file.mp4"), 10, TestContext.Current.CancellationToken);
        Assert.Null(result.Info);
        Assert.Contains("no longer there", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_real_notchlc_sample_when_it_is_there()
    {
        var path = Path.GetFullPath(Path.Combine(TestEnvironment.AssetsDir, "..", "notchLC-test.mov"));
        Assert.SkipUnless(File.Exists(path), "tests/notchLC-test.mov is not in git; it comes from the user");
        var result = await Probe(path);
        Assert.Equal("NotchLC", result.Info!.VideoCodec);
        Assert.Equal("3584x2304", MediaValues.Read(result.Info, MediaField.Resolution).Text);
        Assert.Null(result.Info.HasAlpha); // the decoder says yes on every NotchLC, opaque ones too
        Assert.Equal("?", MediaValues.Read(result.Info, MediaField.AlphaChannel).Text);
        Assert.Equal(12, result.Info.BitDepth);
        Assert.Equal(50, result.Info.DurationFrames);
    }

    [Fact]
    public async Task Awkward_names_and_a_path_over_260_characters_are_read()
    {
        var names = Path.Combine(TestEnvironment.AssetsDir, "names");
        var files = Directory.GetFiles(names);
        Assert.Contains(files, f => f.Length > 260);
        foreach (var file in files)
        {
            var result = await Prober().ProbeAsync(file, new FileInfo(file).Length, TestContext.Current.CancellationToken);
            Assert.True(result.Info is not null, $"{file}: {result.Error}");
        }
    }

    [Theory]
    [InlineData("-starts with dash.mp4")]
    [InlineData("100%d percent.mp4")]
    [InlineData("pipe,comma;semi.mp4")]
    [InlineData("concat.mp4")]
    public async Task Names_that_look_like_options_or_patterns_are_taken_literally(string name)
    {
        using var temp = new TempFolder();
        var path = Path.Combine(temp.Path, name);
        File.Copy(Asset("h264_aac.mp4"), path);
        var result = await Probe(path);
        Assert.Equal("H.264", result.Info?.VideoCodec);
    }

    [Fact]
    public async Task Admin_share_path_is_read_when_available()
    {
        var full = Path.GetFullPath(Asset("h264_aac.mp4"));
        var unc = @"\\127.0.0.1\" + full[0] + "$" + full[2..];
        Assert.SkipUnless(File.Exists(unc), "the admin share is not reachable here");
        Assert.Equal("H.264", (await Prober().ProbeAsync(unc, new FileInfo(unc).Length, TestContext.Current.CancellationToken)).Info?.VideoCodec);
    }

    [Fact]
    public async Task Timeout_becomes_a_reason_and_is_logged()
    {
        var log = new NullLog();
        var runner = new CannedRunner(new ProcessResult(-1, "", "", TimedOut: true, StartError: null));
        var result = await Prober(runner, log).ProbeAsync("x.mp4", 10, TestContext.Current.CancellationToken);
        Assert.Contains("No answer", result.Error, StringComparison.Ordinal);
        Assert.True(result.TimedOut);
        Assert.Contains(log.Warnings, w => w.Contains("x.mp4", StringComparison.Ordinal));
    }

    [Fact]
    public async Task A_timed_out_process_that_outlives_its_kill_is_still_a_timeout()
    {
        var runner = new CannedRunner(new ProcessResult(-1, "", "", TimedOut: true, StartError: "The process could not be stopped."));
        var result = await Prober(runner, new NullLog()).ProbeAsync("x.mp4", 10, TestContext.Current.CancellationToken);
        Assert.True(result.TimedOut);
        Assert.Contains("No answer", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_damaged_file_is_no_timeout()
    {
        var runner = new CannedRunner(new ProcessResult(1, "", "Invalid data found when processing input", TimedOut: false, StartError: null));
        var result = await Prober(runner, new NullLog()).ProbeAsync("x.mp4", 10, TestContext.Current.CancellationToken);
        Assert.False(result.TimedOut);
    }

    [Fact]
    public async Task Tools_not_available_is_a_reason_not_a_crash()
    {
        var prober = new FfprobeMediaProber(new CannedRunner(new ProcessResult(0, "", "", false, null)), _ => Task.FromResult<ToolPaths?>(null), new NullLog());
        var result = await prober.ProbeAsync("x.mp4", 10, TestContext.Current.CancellationToken);
        Assert.Contains("not available", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Queue_respects_both_limits_and_a_slow_share_does_not_hold_up_local_files()
    {
        var prober = new GateProber();
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), localConcurrency: 3, networkConcurrency: 2);
        queue.Enqueue(Enumerable.Range(0, 5).Select(i => ($@"\\nas\share\f{i}.mp4", 1L)));
        queue.Enqueue(Enumerable.Range(0, 6).Select(i => ($@"D:\m\f{i}.mp4", 1L)));

        await prober.WaitForRunning(5);
        Assert.Equal(2, prober.RunningWith(@"\\nas"));
        Assert.Equal(3, prober.RunningWith(@"D:\"));
        Assert.Equal(11, queue.ActiveCount);

        // Local files finish while the share still hangs
        prober.Release(p => p.StartsWith(@"D:\", StringComparison.Ordinal));
        await GateProber.WaitFor(() => queue.Drain().Count == 0 && prober.Finished(@"D:\") == 6);
        Assert.Equal(2, prober.RunningWith(@"\\nas"));

        prober.Release(_ => true);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Equal(0, queue.ActiveCount);
        Assert.Equal(5, prober.Finished(@"\\nas"));
    }

    [Fact]
    public async Task On_the_network_quick_answers_raise_the_limit_up_to_4_and_never_beyond()
    {
        var prober = new CountingProber(new MediaParseResult(new MediaInfo { Kind = MediaKind.Video }, null));
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), localConcurrency: 8);

        queue.Enqueue(Enumerable.Range(0, 60).Select(i => ($@"\\nas\share\f{i}.mp4", 1L)));
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(2, prober.MostAtOnceAmongFirst(8));
        Assert.Equal(4, prober.MostAtOnce);
    }

    [Fact]
    public async Task On_the_network_files_that_time_out_keep_the_limit_at_2()
    {
        var prober = new CountingProber(new MediaParseResult(null, "No answer", TimedOut: true));
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), localConcurrency: 8);

        queue.Enqueue(Enumerable.Range(0, 40).Select(i => ($@"\\nas\share\f{i}.mp4", 1L)));
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(2, prober.MostAtOnce);
    }

    [Fact]
    public async Task Local_files_do_not_raise_the_network_limit()
    {
        var prober = new CountingProber(new MediaParseResult(new MediaInfo { Kind = MediaKind.Video }, null));
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), localConcurrency: 1);

        queue.Enqueue(Enumerable.Range(0, 30).Select(i => ($@"D:\m\f{i}.mp4", 1L)));
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);
        prober.ResetCount();
        queue.Enqueue(Enumerable.Range(0, 7).Select(i => ($@"\\nas\share\f{i}.mp4", 1L)));
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30), TestContext.Current.CancellationToken);

        Assert.Equal(2, prober.MostAtOnce);
    }

    [Fact]
    public async Task Cancel_stops_a_running_file_skips_a_waiting_one_and_delivers_nothing_for_them()
    {
        var prober = new GateProber();
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), localConcurrency: 1);
        queue.Enqueue([(@"D:\a.mp4", 1L), (@"D:\b.mp4", 1L), (@"D:\c.mp4", 1L)]);
        await prober.WaitForRunning(1);

        queue.Cancel(@"d:\A.MP4"); // same file: Windows paths ignore case
        queue.Cancel(@"D:\b.mp4");
        await GateProber.WaitFor(() => prober.Started(@"D:\c.mp4"));
        prober.Release(_ => true);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(prober.Started(@"D:\b.mp4"));
        Assert.True(prober.WasCancelled(@"D:\a.mp4"));
        var only = Assert.Single(queue.Drain());
        Assert.Equal(@"D:\c.mp4", only.Path);
    }

    [Fact]
    public async Task An_analysis_that_stops_by_itself_still_delivers_a_result_so_no_file_waits_for_ever()
    {
        using var queue = new MediaProbeScheduler(new SelfCancellingProber(), new PrefixNetwork(), localConcurrency: 1);

        queue.Enqueue([(@"D:\a.mp4", 1L)]);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        var only = Assert.Single(queue.Drain());
        Assert.Equal(@"D:\a.mp4", only.Path);
        Assert.Contains("stopped by itself", only.Result.Error, StringComparison.Ordinal);
        Assert.False(queue.IsActive(@"D:\a.mp4"));
    }

    [Fact]
    public async Task IsActive_is_true_from_the_queue_to_the_end_and_ignores_case()
    {
        var prober = new GateProber();
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), localConcurrency: 1);

        queue.Enqueue([(@"D:\a.mp4", 1L), (@"D:\b.mp4", 1L)]);
        await prober.WaitForRunning(1);

        Assert.True(queue.IsActive(@"d:\A.mp4"));
        Assert.True(queue.IsActive(@"D:\b.mp4"));
        Assert.False(queue.IsActive(@"D:\c.mp4"));

        prober.Release(_ => true);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.False(queue.IsActive(@"D:\a.mp4"));
    }

    [Fact]
    public async Task CancelAll_empties_the_queue_and_it_can_be_used_again()
    {
        var prober = new GateProber();
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), localConcurrency: 2);
        queue.Enqueue(Enumerable.Range(0, 50).Select(i => ($@"D:\f{i}.mp4", 1L)));
        await prober.WaitForRunning(2);
        queue.CancelAll();
        Assert.Equal(0, queue.ActiveCount);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Empty(queue.Drain());

        prober.Release(_ => true);
        queue.Enqueue([(@"D:\again.mp4", 1L)]);
        await GateProber.WaitFor(() => queue.ActiveCount == 0);
        Assert.Single(queue.Drain());
    }

    [Fact]
    public async Task A_prober_exception_becomes_a_reason()
    {
        using var queue = new MediaProbeScheduler(new ThrowingProber(), new PrefixNetwork());
        queue.Enqueue([(@"D:\x.mp4", 1L)]);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Contains("boom", Assert.Single(queue.Drain()).Result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_file_enqueued_twice_runs_once()
    {
        var prober = new GateProber();
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), localConcurrency: 4);
        prober.Release(_ => true);
        queue.Enqueue([(@"D:\x.mp4", 1L), (@"d:\X.mp4", 1L)]);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        Assert.Single(queue.Drain());
    }

    [Theory]
    [InlineData(@"\\server\share\a.mp4", true)]
    [InlineData(@"\\10.0.10.100\share\a.mp4", true)]
    [InlineData(@"\\?\UNC\server\share\a.mp4", true)]
    [InlineData(@"\\?\C:\a.mp4", false)]
    [InlineData(@"C:\a.mp4", false)]
    public void Network_paths(string path, bool expected) =>
        Assert.Equal(expected, new WindowsNetworkPathDetector().IsNetworkPath(path));

    [Fact]
    public async Task An_already_cancelled_request_stops_at_once()
    {
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Prober().ProbeAsync(Asset("h264_aac.mp4"), 10, cancel.Token));
    }

    [Fact]
    public async Task A_forced_timeout_reaches_ffprobe_and_its_message()
    {
        var runner = new CannedRunner(new ProcessResult(-1, "", "", TimedOut: true, StartError: null));
        var result = await Prober(runner).ProbeAsync("x.mp4", 10, TimeSpan.FromSeconds(2.5), TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.FromSeconds(2.5), runner.LastTimeout);
        Assert.Contains("No answer after 2.5 seconds", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task The_normal_timeout_stays_30_seconds()
    {
        var runner = new CannedRunner(new ProcessResult(-1, "", "", TimedOut: true, StartError: null));
        var result = await Prober(runner).ProbeAsync("x.mp4", 10, TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.FromSeconds(30), runner.LastTimeout);
        Assert.Contains("No answer after 30 seconds", result.Error, StringComparison.Ordinal);
    }

    [Fact]
    public async Task A_forced_timeout_applies_to_network_files_only()
    {
        var prober = new TimeoutProber();
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), networkTimeout: () => TimeSpan.FromSeconds(7));
        queue.Enqueue([(@"\\nas\s\a.mp4", 1L), (@"D:\m\b.mp4", 1L)]);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Equal(TimeSpan.FromSeconds(7), prober.Seen[@"\\nas\s\a.mp4"]);
        Assert.Null(prober.Seen[@"D:\m\b.mp4"]);
    }

    [Fact]
    public async Task Without_a_forced_timeout_network_files_get_the_normal_call()
    {
        var prober = new TimeoutProber();
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), networkTimeout: () => null);
        queue.Enqueue([(@"\\nas\s\a.mp4", 1L)]);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.Null(prober.Seen[@"\\nas\s\a.mp4"]);
    }

    [Fact]
    public async Task A_timeout_of_zero_starts_nothing_on_the_network_and_leaves_local_files_alone()
    {
        var prober = new TimeoutProber();
        using var queue = new MediaProbeScheduler(prober, new PrefixNetwork(), networkTimeout: () => TimeSpan.Zero);
        queue.Enqueue([(@"\\nas\s\a.mp4", 1L), (@"D:\m\b.mp4", 1L)]);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);

        Assert.False(prober.Seen.ContainsKey(@"\\nas\s\a.mp4"));
        Assert.True(prober.Seen.ContainsKey(@"D:\m\b.mp4"));
        var results = queue.Drain();
        Assert.True(results.Single(r => r.Path.StartsWith(@"\\", StringComparison.Ordinal)).Result.NotAnalysed);
        Assert.False(results.Single(r => r.Path.StartsWith("D:", StringComparison.Ordinal)).Result.NotAnalysed);
    }

    private sealed class TimeoutProber : IMediaProber
    {
        public ConcurrentDictionary<string, TimeSpan?> Seen { get; } = new();

        public Task<MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken)
        {
            Seen[path] = null;
            return Task.FromResult(new MediaParseResult(new MediaInfo { Kind = MediaKind.Video }, null));
        }

        public Task<MediaParseResult> ProbeAsync(string path, long size, TimeSpan timeout, CancellationToken cancellationToken)
        {
            Seen[path] = timeout;
            return Task.FromResult(new MediaParseResult(new MediaInfo { Kind = MediaKind.Video }, null));
        }
    }

    /// <summary>Holds each file a moment, so files that may overlap really do.</summary>
    private sealed class CountingProber(MediaParseResult answer) : IMediaProber
    {
        private readonly object _gate = new();
        private readonly List<int> _atStart = [];
        private int _running;

        public int MostAtOnce
        {
            get
            {
                lock (_gate)
                {
                    return _atStart.Max();
                }
            }
        }

        public int MostAtOnceAmongFirst(int count)
        {
            lock (_gate)
            {
                return _atStart.Take(count).Max();
            }
        }

        public void ResetCount()
        {
            lock (_gate)
            {
                _atStart.Clear();
            }
        }

        public async Task<MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken)
        {
            lock (_gate)
            {
                _atStart.Add(++_running);
            }

            await Task.Delay(30, cancellationToken);
            lock (_gate)
            {
                _running--;
            }

            return answer;
        }
    }

    private sealed class PrefixNetwork : INetworkPathDetector
    {
        public bool IsNetworkPath(string path) => path.StartsWith(@"\\", StringComparison.Ordinal);
    }

    private sealed class ThrowingProber : IMediaProber
    {
        public Task<MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken) =>
            throw new InvalidOperationException("boom");
    }

    private sealed class SelfCancellingProber : IMediaProber
    {
        public Task<MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken) =>
            throw new OperationCanceledException("a token nobody here cancelled");
    }

    private sealed class CannedRunner(ProcessResult result) : IProcessRunner
    {
        public TimeSpan? LastTimeout { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            LastTimeout = request.Timeout;
            return Task.FromResult(result);
        }
    }

    private sealed class NullLog : IAppLog
    {
        public ConcurrentBag<string> Warnings { get; } = [];

        public void Write(LogLevel level, string message, Exception? exception = null)
        {
            if (level == LogLevel.Warning)
            {
                Warnings.Add(message);
            }
        }
    }

    /// <summary>Each file waits until the test releases it.</summary>
    private sealed class GateProber : IMediaProber
    {
        private readonly ConcurrentDictionary<string, byte> _running = new();
        private readonly ConcurrentDictionary<string, byte> _started = new();
        private readonly ConcurrentDictionary<string, byte> _finished = new();
        private readonly ConcurrentDictionary<string, byte> _cancelled = new();
        private readonly List<Func<string, bool>> _released = [];

        public int RunningWith(string prefix) => _running.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal));

        public int Finished(string prefix) => _finished.Keys.Count(k => k.StartsWith(prefix, StringComparison.Ordinal));

        public bool Started(string path) => _started.ContainsKey(path);

        public bool WasCancelled(string path) => _cancelled.ContainsKey(path);

        public void Release(Func<string, bool> which)
        {
            lock (_released)
            {
                _released.Add(which);
            }
        }

        public Task WaitForRunning(int count) => WaitFor(() => _running.Count >= count);

        public static async Task WaitFor(Func<bool> condition)
        {
            var end = DateTime.UtcNow.AddSeconds(10);
            while (!condition())
            {
                Assert.True(DateTime.UtcNow < end, "timed out");
                await Task.Delay(5, TestContext.Current.CancellationToken);
            }
        }

        public async Task<MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken)
        {
            _started[path] = 0;
            _running[path] = 0;
            try
            {
                while (!IsReleased(path))
                {
                    await Task.Delay(2, cancellationToken);
                }

                _finished[path] = 0;
                return new MediaParseResult(new MediaInfo(), null);
            }
            catch (OperationCanceledException)
            {
                _cancelled[path] = 0;
                throw;
            }
            finally
            {
                _running.TryRemove(path, out _);
            }
        }

        private bool IsReleased(string path)
        {
            lock (_released)
            {
                return _released.Exists(r => r(path));
            }
        }
    }
}
