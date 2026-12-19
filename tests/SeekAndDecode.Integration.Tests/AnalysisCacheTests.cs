using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

public sealed class AnalysisCacheTests : IDisposable
{
    private const string Answer = """{"streams":[{"codec_type":"video","codec_name":"h264","width":640,"height":360}],"format":{"duration":"1.0"}}""";
    private static readonly DateTime Date = new(2026, 11, 6, 10, 0, 0, DateTimeKind.Utc);
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "sad-cache-" + Guid.NewGuid().ToString("N"));
    private readonly CountingLog _log = new();

    public AnalysisCacheTests()
    {
        Directory.CreateDirectory(_folder);
    }

    private string CacheFile => Path.Combine(_folder, "analysis-cache.bin");

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    public void Dispose() => Directory.Delete(_folder, recursive: true);

    private AnalysisCache Cache(bool enabled = true, long maxBytes = AnalysisCache.DefaultMaxBytes) =>
        new(CacheFile, _log, () => enabled, maxBytes, TimeSpan.FromHours(1));

    private string MediaFile(string name = "a.mp4", string content = "12345")
    {
        var path = Path.Combine(_folder, name);
        File.WriteAllText(path, content);
        return path;
    }

    private FfprobeMediaProber Prober(CountingRunner runner, AnalysisCache? cache, string tool = "ffmpeg-1") =>
        new(runner, _ => Task.FromResult<ToolPaths?>(new ToolPaths(Path.Combine(_folder, tool))), _log, cache);

    [Fact]
    public async Task Analyse_again_through_the_queue_reads_the_file_even_when_its_result_is_saved_on_disk()
    {
        var path = MediaFile();
        var runner = new CountingRunner(Answer);
        var firstSession = Cache();
        await Prober(runner, firstSession).ProbeAsync(path, 5, Token);
        await firstSession.FlushAsync();
        Assert.Equal(1, runner.Runs);

        // A new session: the result comes from the file on disk
        using var queue = new MediaProbeScheduler(Prober(runner, Cache()), new AllNetwork());
        queue.Enqueue([(path, 5L)]);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), Token);
        Assert.True(Assert.Single(queue.Drain()).Result.FromCache);
        Assert.Equal(1, runner.Runs);

        queue.Enqueue([(path, 5L)], fresh: true);
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.False(Assert.Single(queue.Drain()).Result.FromCache);
        Assert.Equal(2, runner.Runs);
    }

    [Fact]
    public async Task Analyse_again_skips_the_saved_result_and_what_it_finds_replaces_it()
    {
        var path = MediaFile();
        var runner = new CountingRunner(Answer);
        var prober = Prober(runner, Cache());
        await prober.ProbeAsync(path, 5, Token);
        Assert.Equal(1, runner.Runs);

        var fresh = await prober.ProbeFreshAsync(path, 5, null, Token);

        Assert.Equal(2, runner.Runs);
        Assert.False(fresh.FromCache);
        Assert.Equal(640, fresh.Info?.Width);
        var next = await prober.ProbeAsync(path, 5, Token);
        Assert.Equal(2, runner.Runs); // the new answer is the saved one now
        Assert.True(next.FromCache);
    }

    [Fact]
    public async Task A_file_seen_before_is_not_analysed_again_and_gives_the_same_values()
    {
        var path = MediaFile();
        var runner = new CountingRunner(Answer);
        var prober = Prober(runner, Cache());

        var first = await prober.ProbeAsync(path, 5, Token);
        var second = await prober.ProbeAsync(path, 5, Token);

        Assert.Equal(1, runner.Runs);
        Assert.False(first.FromCache);
        Assert.True(second.FromCache);
        Assert.Equal(first.Info, second.Info);
        Assert.Equal(640, second.Info?.Width);
    }

    [Fact]
    public async Task Files_of_watched_folders_use_only_their_own_cache_and_the_others_only_the_analysis_cache()
    {
        var watchedPath = MediaFile("watched.mp4");
        var otherPath = MediaFile("other.mp4");
        var watchFile = Path.Combine(_folder, "watch-cache.bin");
        var runner = new CountingRunner(Answer);
        var mainOn = false;
        var watchOn = true;
        var main = new AnalysisCache(CacheFile, _log, () => mainOn, AnalysisCache.DefaultMaxBytes, TimeSpan.FromHours(1));
        var watch = new AnalysisCache(watchFile, _log, () => watchOn, AnalysisCache.DefaultMaxBytes, TimeSpan.FromHours(1));
        var prober = new FfprobeMediaProber(runner, _ => Task.FromResult<ToolPaths?>(new ToolPaths(Path.Combine(_folder, "ffmpeg-1"))), _log, main,
            watch, p => p.EndsWith("watched.mp4", StringComparison.OrdinalIgnoreCase));

        // The analysis cache is off: a watched file is still kept, the other file is not
        await prober.ProbeAsync(watchedPath, 5, Token);
        Assert.True((await prober.ProbeAsync(watchedPath, 5, Token)).FromCache);
        await prober.ProbeAsync(otherPath, 5, Token);
        Assert.False((await prober.ProbeAsync(otherPath, 5, Token)).FromCache);

        // The watch cache is off, the analysis cache on: the watched file is not kept in either
        (mainOn, watchOn) = (true, false);
        Assert.False((await prober.ProbeAsync(watchedPath, 5, Token)).FromCache);
        Assert.False((await prober.ProbeAsync(watchedPath, 5, Token)).FromCache);
        await prober.ProbeAsync(otherPath, 5, Token);
        Assert.True((await prober.ProbeAsync(otherPath, 5, Token)).FromCache);
        Assert.Equal(6, runner.Runs);
    }

    [Fact]
    public async Task A_file_with_another_date_or_size_is_analysed_again()
    {
        var path = MediaFile();
        var runner = new CountingRunner(Answer);
        var prober = Prober(runner, Cache());
        await prober.ProbeAsync(path, 5, Token);

        File.SetLastWriteTimeUtc(path, Date);
        await prober.ProbeAsync(path, 5, Token);
        Assert.Equal(2, runner.Runs);

        await prober.ProbeAsync(path, 6, Token);
        Assert.Equal(3, runner.Runs);
    }

    [Fact]
    public async Task While_off_nothing_is_read_or_saved()
    {
        var path = MediaFile();
        var runner = new CountingRunner(Answer);
        var cache = Cache(enabled: false);
        var prober = Prober(runner, cache);

        await prober.ProbeAsync(path, 5, Token);
        await prober.ProbeAsync(path, 5, Token);
        await cache.FlushAsync();

        Assert.Equal(2, runner.Runs);
        Assert.False(File.Exists(CacheFile));
    }

    [Fact]
    public async Task Results_survive_a_new_session()
    {
        var path = MediaFile();
        var firstSession = Cache();
        await Prober(new CountingRunner(Answer), firstSession).ProbeAsync(path, 5, Token);
        await firstSession.FlushAsync();

        var runner = new CountingRunner(Answer);
        var result = await Prober(runner, Cache()).ProbeAsync(path, 5, Token);

        Assert.Equal(0, runner.Runs);
        Assert.True(result.FromCache);
        Assert.Equal(640, result.Info?.Width);
    }

    [Fact]
    public async Task New_results_reach_the_disk_by_themselves_after_a_moment()
    {
        var path = MediaFile();
        var cache = new AnalysisCache(CacheFile, _log, () => true, saveDelay: TimeSpan.FromMilliseconds(20));
        var saved = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        cache.Changed += (_, _) =>
        {
            if (File.Exists(CacheFile))
            {
                saved.TrySetResult();
            }
        };

        await Prober(new CountingRunner(Answer), cache).ProbeAsync(path, 5, Token);
        await saved.Task.WaitAsync(TimeSpan.FromSeconds(10), Token);

        Assert.True(cache.SizeBytes > 0);
    }

    [Fact]
    public async Task Another_ffprobe_starts_again()
    {
        var path = MediaFile();
        var firstSession = Cache();
        await Prober(new CountingRunner(Answer), firstSession, "ffmpeg-1").ProbeAsync(path, 5, Token);
        await firstSession.FlushAsync();

        var runner = new CountingRunner(Answer);
        var result = await Prober(runner, Cache(), "ffmpeg-2").ProbeAsync(path, 5, Token);

        Assert.Equal(1, runner.Runs);
        Assert.False(result.FromCache);
    }

    [Fact]
    public async Task A_failed_analysis_is_not_kept()
    {
        var path = MediaFile();
        var runner = new CountingRunner("", exitCode: 1);
        var prober = Prober(runner, Cache());

        await prober.ProbeAsync(path, 5, Token);
        await prober.ProbeAsync(path, 5, Token);

        Assert.Equal(2, runner.Runs);
    }

    [Fact]
    public async Task A_timed_out_analysis_is_not_kept()
    {
        var path = MediaFile();
        var runner = new CountingRunner(Answer, timedOut: true);
        var prober = Prober(runner, Cache());

        var result = await prober.ProbeAsync(path, 5, Token);
        await prober.ProbeAsync(path, 5, Token);

        Assert.True(result.TimedOut);
        Assert.Equal(2, runner.Runs);
    }

    [Fact]
    public async Task A_missing_file_is_analysed_as_usual_and_gives_the_usual_answer()
    {
        var runner = new CountingRunner(Answer);

        var result = await Prober(runner, Cache()).ProbeAsync(Path.Combine(_folder, "gone.mp4"), 5, Token);

        Assert.Equal(1, runner.Runs);
        Assert.False(result.FromCache);
    }

    [Fact]
    public async Task Delete_empties_memory_and_disk_and_later_results_are_kept_again()
    {
        var path = MediaFile();
        var cache = Cache();
        var runner = new CountingRunner(Answer);
        var prober = Prober(runner, cache);
        await prober.ProbeAsync(path, 5, Token);
        await cache.FlushAsync();
        Assert.True(File.Exists(CacheFile));

        await cache.ClearAsync();

        Assert.False(File.Exists(CacheFile));
        Assert.Equal(0, cache.SizeBytes);
        await prober.ProbeAsync(path, 5, Token);
        Assert.Equal(2, runner.Runs);
        await prober.ProbeAsync(path, 5, Token);
        Assert.Equal(2, runner.Runs);
    }

    [Fact]
    public async Task Delete_works_without_a_file_and_before_anything_was_loaded()
    {
        await Cache().ClearAsync();

        File.WriteAllText(CacheFile, "anything");
        var cache = Cache(enabled: false);
        Assert.True(cache.SizeBytes > 0);
        await cache.ClearAsync();

        Assert.False(File.Exists(CacheFile));
        Assert.Equal(0, cache.SizeBytes);
    }

    [Fact]
    public async Task Delete_does_not_touch_the_media_file()
    {
        var path = MediaFile(content: "untouched");
        var cache = Cache();
        await Prober(new CountingRunner(Answer), cache).ProbeAsync(path, 9, Token);
        await cache.FlushAsync();

        await cache.ClearAsync();

        Assert.Equal("untouched", File.ReadAllText(path));
    }

    [Theory]
    [InlineData("not a cache at all, long enough to read a header from")]
    [InlineData("x")]
    public async Task A_damaged_file_starts_empty_with_a_warning_and_no_failure(string content)
    {
        File.WriteAllText(CacheFile, content);
        var path = MediaFile();
        var runner = new CountingRunner(Answer);

        var result = await Prober(runner, Cache()).ProbeAsync(path, 5, Token);

        Assert.Equal(1, runner.Runs);
        Assert.Equal(640, result.Info?.Width);
        Assert.Equal(1, _log.Warnings);
    }

    [Fact]
    public async Task A_cut_short_file_keeps_nothing_from_it()
    {
        var path = MediaFile();
        var first = Cache();
        await Prober(new CountingRunner(Answer), first).ProbeAsync(path, 5, Token);
        await first.FlushAsync();
        var bytes = File.ReadAllBytes(CacheFile);
        File.WriteAllBytes(CacheFile, bytes[..(bytes.Length - 10)]);

        var runner = new CountingRunner(Answer);
        await Prober(runner, Cache()).ProbeAsync(path, 5, Token);

        Assert.Equal(1, runner.Runs);
        Assert.Equal(1, _log.Warnings);
    }

    [Fact]
    public async Task Above_the_limit_the_results_not_used_for_longest_go_first()
    {
        var keep = MediaFile("keep.mp4");
        var drop = MediaFile("drop.mp4");
        var runner = new CountingRunner(Answer);
        var cache = Cache(maxBytes: 700);
        var prober = Prober(runner, cache);
        await prober.ProbeAsync(drop, 5, Token);
        await prober.ProbeAsync(keep, 5, Token);
        await prober.ProbeAsync(keep, 5, Token);
        Assert.Equal(2, runner.Runs);

        for (var i = 0; i < 2; i++)
        {
            await prober.ProbeAsync(keep, 5, Token);
            await prober.ProbeAsync(MediaFile($"more{i}.mp4"), 5, Token);
        }

        var before = runner.Runs;
        Assert.True((await prober.ProbeAsync(keep, 5, Token)).FromCache);
        Assert.Equal(before, runner.Runs);
        Assert.False((await prober.ProbeAsync(drop, 5, Token)).FromCache);
    }

    [Fact]
    public async Task Saved_results_do_not_raise_the_network_limit()
    {
        var prober = new CachedAnswerProber();
        using var queue = new MediaProbeScheduler(prober, new AllNetwork());
        queue.Enqueue(Enumerable.Range(0, 40).Select(i => ($@"\\nas\share\f{i}.mp4", 1L)));
        await queue.WhenIdle.WaitAsync(TimeSpan.FromSeconds(30), Token);

        Assert.Equal(2, prober.MostAtOnce);
    }

    private sealed class CachedAnswerProber : IMediaProber
    {
        private int _running;
        private int _most;

        public int MostAtOnce => _most;

        public async Task<MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken)
        {
            var now = Interlocked.Increment(ref _running);
            InterlockedMax(now);
            await Task.Delay(20, cancellationToken);
            Interlocked.Decrement(ref _running);
            return new MediaParseResult(new MediaInfo { Kind = MediaKind.Video }, null, FromCache: true);
        }

        private void InterlockedMax(int value)
        {
            int seen;
            while (value > (seen = Volatile.Read(ref _most)) && Interlocked.CompareExchange(ref _most, value, seen) != seen)
            {
            }
        }
    }

    private sealed class AllNetwork : INetworkPathDetector
    {
        public bool IsNetworkPath(string path) => true;
    }

    private sealed class CountingRunner(string output, int exitCode = 0, bool timedOut = false) : IProcessRunner
    {
        public int Runs { get; private set; }

        public Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
        {
            Runs++;
            return Task.FromResult(new ProcessResult(exitCode, output, "", timedOut, null));
        }
    }

    private sealed class CountingLog : IAppLog
    {
        private int _warnings;

        public int Warnings => _warnings;

        public void Write(LogLevel level, string message, Exception? exception = null)
        {
            if (level == LogLevel.Warning)
            {
                Interlocked.Increment(ref _warnings);
            }
        }
    }
}
