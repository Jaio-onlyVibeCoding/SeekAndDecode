using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Infrastructure.Ltc;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Read tab reader without ffmpeg: a file description and a result set by the test; a gate holds a read to test Cancel.</summary>
internal sealed class FakeLtcReader : ILtcFileReader
{
    public LtcFileInfo? Info { get; set; }

    public LtcReadResult? Result { get; set; }

    /// <summary>Set: a read reports 40 % and waits for it (or for Cancel).</summary>
    public TaskCompletionSource? Gate { get; set; }

    public List<(LtcAudioTrack Track, LtcChannel Channel)> Reads { get; } = [];

    public Task<LtcFileInfo> ProbeAsync(string path, CancellationToken cancellationToken) =>
        Task.FromResult((Info ?? Stereo(path)) with { Path = path });

    public async Task<LtcReadOutcome> ReadAsync(LtcFileInfo file, LtcAudioTrack stream, LtcChannel channel, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        lock (Reads)
        {
            Reads.Add((stream, channel));
        }

        if (Gate is { } gate)
        {
            progress?.Report(0.4);
            try
            {
                await gate.Task.WaitAsync(cancellationToken);
            }
            catch (OperationCanceledException)
            {
                return new LtcReadOutcome(null, null, true);
            }
        }

        return new LtcReadOutcome(Result ?? new LtcReadResult(48000, 48000, [], 0, null, 0), null, false);
    }

    public static LtcFileInfo Stereo(string path, params LtcAudioTrack[] more) =>
        new(path, "mov,mp4,m4a,3gp,3g2,mj2", 600, [new LtcAudioTrack(0, 1, "PCM", 48000, 2), .. more], new LtcDeclaredTimecode("timecode track (stream 2)", "01:00:00:00"), null);

    /// <summary>Ten minutes of 25 fps LTC from 01:00:00:00 starting 20 ms after sample 0, then a jump, then a backward part.</summary>
    public static LtcReadResult TenMinutes()
    {
        var rate = LtcRateInfo.Of(LtcFrameRate.Fps25);
        LtcSegment[] segments =
        [
            new(LtcDirection.Forward, 960, 960 + (1920.0 * 15000), new Timecode(1, 0, 0, 1), new Timecode(1, 10, 0, 0), 15000, false, 0x20261208, 1920, rate, LtcSegmentEnd.Jump),
            new(LtcDirection.Forward, 960 + (1920.0 * 15000), 960 + (1920.0 * 15250), new Timecode(5, 0, 0, 0), new Timecode(5, 0, 9, 24), 250, false, 0x20261208, 1920, rate, LtcSegmentEnd.DirectionChange),
            new(LtcDirection.Backward, 960 + (1920.0 * 15250), 960 + (1920.0 * 15500), new Timecode(5, 0, 9, 24), new Timecode(5, 0, 0, 0), 250, false, 0x20261208, 1920, rate, LtcSegmentEnd.EndOfFile),
        ];
        return new LtcReadResult(48000, 48000L * 621, segments, 0, new LtcStartOfFile(new Timecode(1, 0, 0, 0), rate, 960, 48000), 0.5);
    }
}
