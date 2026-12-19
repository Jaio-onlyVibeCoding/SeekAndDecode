using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Queue;
using SeekAndDecode.Infrastructure.Conversion;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Ltc;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.Integration.Tests;

/// <summary>
/// M5d2 acceptance: the Read tab engine on real files: ffprobe streams and declared timecode, ffmpeg decoding of a WAV written by the
/// Generate tab and of a MOV with LTC on its second channel, Left / Right / mix, cancel, files without audio (spec/58 "Read tab").
/// </summary>
public class LtcReadTests
{
    private static Func<CancellationToken, Task<ToolPaths?>> Tools => _ => Task.FromResult<ToolPaths?>(new ToolPaths(TestEnvironment.FfmpegDir));

    private static LtcFileReader Reader() => new(new ProcessRunner(), Tools, new MemoryLog());

    private static CancellationToken Token => TestContext.Current.CancellationToken;

    /// <summary>A Broadcast WAV written by the real Timecode job runner.</summary>
    private static async Task<string> Generate(TempFolder temp, string name, LtcFrameRate rate, string start, string duration, WaveFormat format)
    {
        var log = new MemoryLog();
        var files = new PhysicalFileSystem();
        var journal = new PartialOutputJournal(temp.Combine("journal", "partial-outputs.txt"), files, log);
        var runner = new LtcJobRunner(files, new WindowsDiskSpace(), journal, log, new SystemClock(), () => false);
        var span = LtcSpans.Resolve(rate, start, LtcLengthMode.Duration, duration, null).Span!;
        var path = temp.Combine(name);
        var result = await runner.RunAsync(new TimecodeJob(rate, span.StartFrame, span.FrameCount, format, -6, 0x00000042, path), (_, _) => { }, _ => false, new PauseGate(), Token);
        Assert.Equal(JobStatus.Done, result.Status);
        return path;
    }

    private static async Task Ffmpeg(params string[] arguments)
    {
        var result = await new ProcessRunner().RunAsync(new ProcessRequest(Path.Combine(TestEnvironment.FfmpegDir, "ffmpeg.exe"), ["-v", "error", "-y", .. arguments], TimeSpan.FromSeconds(120)), Token);
        Assert.True(result.Succeeded, result.StandardError);
    }

    [Theory]
    [InlineData(LtcChannel.Left)]
    [InlineData(LtcChannel.Right)]
    [InlineData(LtcChannel.Mix)]
    public async Task A_generated_wav_reads_back_with_its_start_and_matches_its_bext_reference(LtcChannel channel)
    {
        using var temp = new TempFolder();
        var path = await Generate(temp, "ltc stereo.wav", LtcFrameRate.Fps29_97Df, "01:00:00;00", "00:00:05;00", new WaveFormat(48000, 24, 2));
        var reader = Reader();

        var file = await reader.ProbeAsync(path, Token);
        var outcome = await reader.ReadAsync(file, file.Streams[0], channel, null, Token);

        Assert.Null(file.Error);
        Assert.Equal("#1  PCM 48 kHz stereo", file.Streams[0].Label);
        Assert.Equal("bext time reference", file.Declared!.Source);
        var result = outcome.Result!;
        var segment = Assert.Single(result.Segments);
        Assert.Same(LtcRateInfo.Of(LtcFrameRate.Fps29_97Df), segment.Rate);
        Assert.Equal(0x42u, segment.UserBits);
        Assert.Equal(new Timecode(1, 0, 0, 0), result.Start!.Label);
        Assert.InRange(result.Start.OffsetSamples, 0, 0.1);
        Assert.InRange(file.Declared.DifferenceFrames(result.Start)!.Value, -0.001, 0.001);
        Assert.InRange(result.PeakDbfs!.Value, -6.1, -5.9);
    }

    [Fact]
    public async Task A_mov_with_ltc_on_its_right_channel_after_half_a_second()
    {
        using var temp = new TempFolder();
        var ltc = await Generate(temp, "ltc.wav", LtcFrameRate.Fps25, "01:00:00:00", "00:00:05:00", new WaveFormat(48000, 24, 1));
        var mov = temp.Combine("camera 100% take.mov");
        await Ffmpeg("-f", "lavfi", "-i", "testsrc=size=64x32:rate=25:d=6", "-i", "file:" + ltc, "-f", "lavfi", "-i", "anullsrc=r=48000:cl=mono",
            "-filter_complex", "[1:a]adelay=500,apad[l];[2:a][l]amerge=inputs=2[a]", "-map", "0:v", "-map", "[a]", "-t", "6",
            "-timecode", "01:02:03:04", "-c:v", "mpeg4", "-c:a", "pcm_s24le", "file:" + mov);
        var reader = Reader();

        var file = await reader.ProbeAsync(mov, Token);
        var right = (await reader.ReadAsync(file, file.Streams[0], LtcChannel.Right, null, Token)).Result!;
        var left = (await reader.ReadAsync(file, file.Streams[0], LtcChannel.Left, null, Token)).Result!;

        Assert.StartsWith("timecode", file.Declared!.Source, StringComparison.Ordinal);
        Assert.Equal("01:02:03:04", file.Declared.Text);
        Assert.False(left.Found);

        // 0.5 s = 12.5 frames before 01:00:00:00: the frame at sample 0 is 00:59:59:12, half a frame (20 ms) in
        Assert.Equal(new Timecode(0, 59, 59, 12), right.Start!.Label);
        Assert.InRange(right.Start.OffsetMilliseconds, 19.9, 20.1);
        Assert.Equal(new Timecode(1, 0, 4, 24), right.Segments[^1].Last);
        var difference = file.Declared.DifferenceFrames(right.Start)!.Value;
        Assert.InRange(difference, (2 * 60 * 25) + (3 * 25) + 4 + 12.5 - 0.01, (2 * 60 * 25) + (3 * 25) + 4 + 12.5 + 0.01);
    }

    [Fact]
    public async Task Cancel_stops_ffmpeg_and_reports_cancelled()
    {
        using var temp = new TempFolder();
        var path = await Generate(temp, "long.wav", LtcFrameRate.Fps25, "00:00:00:00", "00:03:00:00", new WaveFormat(96000, 24, 1));
        var reader = Reader();
        var file = await reader.ProbeAsync(path, Token);
        using var cancel = CancellationTokenSource.CreateLinkedTokenSource(Token);

        var outcome = await reader.ReadAsync(file, file.Streams[0], LtcChannel.Left, new SynchronousProgress(cancel), cancel.Token);

        Assert.True(outcome.Cancelled);
        Assert.Null(outcome.Result);
    }

    [Fact]
    public async Task A_file_without_audio_and_a_file_that_is_not_media_say_so()
    {
        using var temp = new TempFolder();
        var video = temp.Combine("silent.mp4");
        await Ffmpeg("-f", "lavfi", "-i", "testsrc=size=64x32:rate=25:d=1", "-c:v", "mpeg4", "file:" + video);
        var text = temp.Combine("notes.wav");
        await File.WriteAllTextAsync(text, "not audio", Token);
        var reader = Reader();

        Assert.Equal(LtcFileInfo.NoAudio, (await reader.ProbeAsync(video, Token)).Error);
        Assert.Equal(LtcFileInfo.NotReadable, (await reader.ProbeAsync(text, Token)).Error);
    }

    [Fact]
    public void The_arguments_pick_the_stream_and_the_channel()
    {
        var stereo = new LtcAudioTrack(1, 3, "PCM", 48000, 2);

        Assert.Equal(
            ["-v", "error", "-nostdin", "-i", @"file:D:\a.mov", "-map", "0:a:1", "-vn", "-sn", "-dn", "-af", "pan=mono|c0=c1", "-c:a", "pcm_f32le", "-f", "f32le", "pipe:1"],
            LtcFileReader.Arguments(@"D:\a.mov", stereo, LtcChannel.Right));
        Assert.Contains("pan=mono|c0=0.5*c0+0.5*c1", LtcFileReader.Arguments(@"D:\a.mov", stereo, LtcChannel.Mix));
        Assert.DoesNotContain("-af", LtcFileReader.Arguments(@"D:\a.wav", stereo with { Channels = 1 }, LtcChannel.Right));
    }

    /// <summary>Progress that cancels at the first report, on the reading thread (no UI thread here).</summary>
    private sealed class SynchronousProgress(CancellationTokenSource cancel) : IProgress<double>
    {
        public void Report(double value) => cancel.Cancel();
    }
}
