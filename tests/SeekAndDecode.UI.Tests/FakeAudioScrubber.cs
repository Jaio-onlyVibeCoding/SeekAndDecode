using System.Collections.Concurrent;
using SeekAndDecode.Infrastructure.Sound;

namespace SeekAndDecode.UI.Tests;

/// <summary>No sound in tests: records what would play; <see cref="Play"/> reports seconds heard as the real one does.</summary>
internal sealed class FakeAudioScrubber : IAudioScrubber
{
    private Action<double>? _played;

    public ConcurrentQueue<(string Path, double From, int Direction)> Starts { get; } = new();

    public int Stops { get; private set; }

    public bool IsPlaying => _played is not null;

    public void Start(string path, int track, double fromSeconds, int direction, Action<double> played)
    {
        Starts.Enqueue((path, fromSeconds, direction));
        _played = played;
    }

    public void StopSound()
    {
        Stops++;
        _played = null;
    }

    public void Play(double seconds) => _played?.Invoke(seconds);
}
