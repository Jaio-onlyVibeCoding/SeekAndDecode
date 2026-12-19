using System.Collections.Concurrent;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Infrastructure.Media;

namespace SeekAndDecode.UI.Tests;

/// <summary>A waveform without ffmpeg: a sine of 400 columns; <see cref="Hold"/> keeps it on its way (the busy indicator).</summary>
internal sealed class FakeWaveformReader : IWaveformReader
{
    private TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);

    public ConcurrentQueue<string> Read { get; } = new();

    public bool Hold { get; set; }

    public void Release() => _release.TrySetResult();

    public async Task<Waveform?> ReadAsync(string path, int track, double durationSeconds, CancellationToken cancellationToken)
    {
        Read.Enqueue(path);
        if (Hold)
        {
            await _release.Task.WaitAsync(cancellationToken);
            _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        }

        var peaks = Enumerable.Range(0, 400).Select(i => (float)Math.Abs(Math.Sin(i / 12.0)) * 0.8f).ToArray();
        return new Waveform(new(peaks), durationSeconds);
    }
}
