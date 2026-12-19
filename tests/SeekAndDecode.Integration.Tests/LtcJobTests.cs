using System.Text.Json;
using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Infrastructure.Conversion;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Processes;

namespace SeekAndDecode.Integration.Tests;

/// <summary>
/// M5d acceptance: Timecoder files written to disk, checked with ffprobe (rate, depth, channels, exact sample count, bext time reference)
/// and decoded back; RF64 with an injected threshold; cancel and failures leave no partial file (spec/58, spec/80).
/// </summary>
public class LtcJobTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 8, 10, 0, 0, TimeSpan.FromHours(1));

    private sealed class FixedDisk(long? free) : IDiskSpace
    {
        public long? FreeBytes(string folder) => free;
    }

    private static (LtcJobRunner Runner, PartialOutputJournal Journal) Runner(TempFolder temp, IDiskSpace? disk = null, long rf64Above = uint.MaxValue)
    {
        var log = new MemoryLog();
        var files = new PhysicalFileSystem();
        var journal = new PartialOutputJournal(temp.Combine("journal", "partial-outputs.txt"), files, log);
        return (new LtcJobRunner(files, disk ?? new WindowsDiskSpace(), journal, log, new FixedClock(Now), () => false, rf64Above), journal);
    }

    private static TimecodeJob Job(LtcFrameRate rate, string start, string duration, WaveFormat format, string path, int level = -18, uint userBits = 0)
    {
        var span = LtcSpans.Resolve(rate, start, LtcLengthMode.Duration, duration, null).Span!;
        return new TimecodeJob(rate, span.StartFrame, span.FrameCount, format, level, userBits, path);
    }

    private static Task<JobRunResult> Run(LtcJobRunner runner, TimecodeJob job, CancellationToken? token = null, PauseGate? pause = null, Action<double?, double?>? progress = null) =>
        runner.RunAsync(job, progress ?? ((_, _) => { }), _ => false, pause ?? new PauseGate(), token ?? TestContext.Current.CancellationToken);

    private static async Task<JsonElement> Probe(string path)
    {
        var result = await new ProcessRunner().RunAsync(
            new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffprobe.exe"), ["-v", "error", "-print_format", "json", "-show_streams", "-show_format", "file:" + path], TimeSpan.FromSeconds(60)),
            TestContext.Current.CancellationToken);
        Assert.True(result.Succeeded, result.StandardError);
        return JsonDocument.Parse(result.StandardOutput).RootElement;
    }

    public static TheoryData<LtcFrameRate, int, int, int> Formats() => new()
    {
        { LtcFrameRate.Fps23_976, 48000, 24, 1 },
        { LtcFrameRate.Fps24, 44100, 16, 1 },
        { LtcFrameRate.Fps25, 48000, 24, 2 },
        { LtcFrameRate.Fps29_97Ndf, 96000, 24, 1 },
        { LtcFrameRate.Fps29_97Df, 48000, 16, 2 },
        { LtcFrameRate.Fps30, 96000, 16, 1 },
    };

    [Theory]
    [MemberData(nameof(Formats))]
    public async Task Every_rate_and_format_is_read_by_ffprobe_and_decodes_back(LtcFrameRate rate, int sampleRate, int bits, int channels)
    {
        using var temp = new TempFolder();
        var (runner, journal) = Runner(temp);
        var info = LtcRateInfo.Of(rate);
        var start = info.DropFrame ? "00:59:59;00" : "00:59:59:00";
        var job = Job(rate, start, info.DropFrame ? "00:00:02;00" : "00:00:02:00", new WaveFormat(sampleRate, bits, channels), temp.Combine("ltc.wav"), userBits: 0x20261208);

        var result = await Run(runner, job);

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal(job.OutputPath, result.OutputPath);
        Assert.Equal(job.Layout().TotalBytes, new FileInfo(job.OutputPath).Length);
        Assert.Equal("", File.ReadAllText(temp.Combine("journal", "partial-outputs.txt")));

        var probe = await Probe(job.OutputPath);
        var stream = probe.GetProperty("streams")[0];
        Assert.Equal(bits == 16 ? "pcm_s16le" : "pcm_s24le", stream.GetProperty("codec_name").GetString());
        Assert.Equal(sampleRate.ToString(System.Globalization.CultureInfo.InvariantCulture), stream.GetProperty("sample_rate").GetString());
        Assert.Equal(channels, stream.GetProperty("channels").GetInt32());
        Assert.Equal(job.SampleFrames, stream.GetProperty("duration_ts").GetInt64());
        var tags = probe.GetProperty("format").GetProperty("tags");
        Assert.Equal(job.Bext(Now.LocalDateTime).TimeReference.ToString(System.Globalization.CultureInfo.InvariantCulture), tags.GetProperty("time_reference").GetString());
        Assert.Equal($"LTC {info.Label} {start}", tags.GetProperty("comment").GetString());
        Assert.Equal("Seek and Decode", tags.GetProperty("encoded_by").GetString());
        Assert.Equal("2026-12-08", tags.GetProperty("date").GetString());

        var content = BroadcastWaveReader.Read(await File.ReadAllBytesAsync(job.OutputPath, TestContext.Current.CancellationToken))!;
        var frames = LtcDecoder.Decode(content.FirstChannel, sampleRate, info);
        Assert.Equal(job.FrameCount, frames.Count);
        Assert.Equal(Enumerable.Range(0, frames.Count).Select(i => job.Span.LabelAt(i)), frames.Select(f => f.Label));
        Assert.All(frames, f => Assert.Equal(0x20261208u, f.UserBits));
        var peak = Math.Pow(10, -18 / 20.0);
        Assert.InRange(content.FirstChannel.Max(), peak - 0.0002, peak + 0.0002);
    }

    [Fact]
    public async Task Above_the_threshold_an_rf64_file_is_written_and_read_by_ffprobe()
    {
        using var temp = new TempFolder();
        var (runner, _) = Runner(temp, rf64Above: 100_000);
        var job = Job(LtcFrameRate.Fps25, "10:00:00:00", "00:00:03:00", new WaveFormat(48000, 24, 1), temp.Combine("long.wav"));

        var result = await Run(runner, job);

        Assert.Equal(JobStatus.Done, result.Status);
        var bytes = await File.ReadAllBytesAsync(job.OutputPath, TestContext.Current.CancellationToken);
        Assert.Equal("RF64", System.Text.Encoding.ASCII.GetString(bytes, 0, 4));
        Assert.Equal(job.Layout(100_000).TotalBytes, bytes.Length);
        var stream = (await Probe(job.OutputPath)).GetProperty("streams")[0];
        Assert.Equal(144_000, stream.GetProperty("duration_ts").GetInt64());
        Assert.Equal(75, LtcDecoder.Decode(BroadcastWaveReader.Read(bytes)!.FirstChannel, 48000, LtcRateInfo.Of(LtcFrameRate.Fps25)).Count);
    }

    [Fact]
    public async Task Cancel_leaves_no_partial_file()
    {
        using var temp = new TempFolder();
        var (runner, journal) = Runner(temp);
        var job = Job(LtcFrameRate.Fps25, "00:00:00:00", "02:00:00:00", new WaveFormat(96000, 24, 2), temp.Combine("cancel.wav"));
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);

        var result = await Run(runner, job, cancel.Token, progress: (fraction, _) =>
        {
            if (fraction > 0)
            {
                cancel.Cancel();
            }
        });

        Assert.Equal(JobStatus.Cancelled, result.Status);
        Assert.Empty(Directory.GetFiles(temp.Path));
        Assert.Equal("", File.ReadAllText(temp.Combine("journal", "partial-outputs.txt")));
    }

    [Fact]
    public async Task A_paused_job_waits_between_chunks_and_goes_on_when_started_again()
    {
        using var temp = new TempFolder();
        var (runner, _) = Runner(temp);
        var job = Job(LtcFrameRate.Fps30, "00:00:00:00", "00:00:20:00", new WaveFormat(48000, 24, 1), temp.Combine("paused.wav"));
        var pause = new PauseGate();
        pause.Set(true);
        var last = 0.0;

        var running = Run(runner, job, pause: pause, progress: (fraction, _) => last = fraction ?? last);
        await Task.Delay(400, TestContext.Current.CancellationToken);

        Assert.False(running.IsCompleted);
        Assert.Equal(0, last);
        Assert.False(File.Exists(job.OutputPath));
        pause.Set(false);
        Assert.Equal(JobStatus.Done, (await running).Status);
        Assert.Equal(job.Layout().TotalBytes, new FileInfo(job.OutputPath).Length);
    }

    [Fact]
    public async Task An_existing_file_is_never_replaced_without_overwrite()
    {
        using var temp = new TempFolder();
        var (runner, _) = Runner(temp);
        var job = Job(LtcFrameRate.Fps25, "00:00:00:00", "00:00:00:10", new WaveFormat(48000, 24, 1), temp.Combine("taken.wav"));
        await File.WriteAllTextAsync(job.OutputPath, "user file", TestContext.Current.CancellationToken);

        var result = await Run(runner, job);

        Assert.Equal(JobStatus.Done, result.Status);
        Assert.Equal(temp.Combine("taken_2.wav"), result.OutputPath);
        Assert.Contains("taken.wav appeared while writing: saved as taken_2.wav.", result.Notes);
        Assert.Equal("user file", await File.ReadAllTextAsync(job.OutputPath, TestContext.Current.CancellationToken));
    }

    [Fact]
    public async Task A_missing_folder_or_no_room_fails_without_writing()
    {
        using var temp = new TempFolder();
        var missing = Job(LtcFrameRate.Fps25, "00:00:00:00", "00:00:01:00", new WaveFormat(48000, 24, 1), temp.Combine("gone", "ltc.wav"));
        var result = await Run(Runner(temp).Runner, missing);
        Assert.Equal(JobStatus.Failed, result.Status);
        Assert.Contains("does not exist", result.Message, StringComparison.Ordinal);

        var full = Job(LtcFrameRate.Fps25, "00:00:00:00", "00:00:01:00", new WaveFormat(48000, 24, 1), temp.Combine("full.wav"));
        var noRoom = await Run(Runner(temp, new FixedDisk(1000)).Runner, full);
        Assert.Equal(JobStatus.Failed, noRoom.Status);
        Assert.StartsWith("Not enough free space", noRoom.Message, StringComparison.Ordinal);
        Assert.Empty(Directory.GetFiles(temp.Path));
    }
}
