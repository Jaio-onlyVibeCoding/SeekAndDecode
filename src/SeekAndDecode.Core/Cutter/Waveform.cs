using System.Buffers.Binary;
using System.Globalization;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Cutter;

/// <summary>
/// The waveform of the Cutter's timeline (spec/59): the loudest sample of every column, 0..1, across the whole file. Made once in the background;
/// the page draws it with the theme's colours.
/// </summary>
public sealed record Waveform(EquatableArray<float> Peaks, double DurationSeconds)
{
    public static Waveform Empty { get; } = new(default, 0);
}

/// <summary>The ffmpeg command of a waveform: the chosen track as mono 16-bit samples at a low rate on stdout. Pure.</summary>
public static class WaveformCommand
{
    /// <summary>Samples a second read: enough for peaks of a few thousand columns, little to decode and to pipe.</summary>
    public const int SampleRate = 8000;

    /// <summary>The fewest columns of a waveform (a short file), the page scales them.</summary>
    public const int Columns = 4000;

    /// <summary>Peaks a second: the bar zooms in to one second (decision M5f-10) and still draws the sound sharply.</summary>
    public const int PeaksPerSecond = 100;

    /// <summary>The most columns (2 h 46 min at 100 a second, 4 MB): a longer file gets fewer peaks a second.</summary>
    public const int MaxColumns = 1_000_000;

    /// <summary>Columns of the waveform of a file this long.</summary>
    public static int ColumnsFor(double durationSeconds) =>
        double.IsFinite(durationSeconds) ? (int)Math.Clamp(Math.Ceiling(durationSeconds * PeaksPerSecond), Columns, MaxColumns) : Columns;

    public static IReadOnlyList<string> Arguments(string path, int track)
    {
        ArgumentNullException.ThrowIfNull(path);
        return ["-hide_banner", "-nostdin", "-v", "error", .. FfmpegInput.LiteralOptions(path), "-i", CommandParts.FilePrefix + path,
            "-map", string.Create(CultureInfo.InvariantCulture, $"0:a:{Math.Max(0, track)}"), "-vn", "-ac", "1",
            "-ar", SampleRate.ToString(CultureInfo.InvariantCulture), "-f", "s16le", "-c:a", "pcm_s16le", "pipe:1"];
    }
}

/// <summary>Collects the peaks of the samples as they arrive (16-bit little-endian mono). Not thread safe: one reader feeds it.</summary>
public sealed class WaveformBuilder
{
    private readonly float[] _peaks;
    private readonly double _samplesPerColumn;
    private readonly double _duration;
    private long _sample;
    private int _odd = -1;

    /// <param name="durationSeconds">The file's length, so the columns span it; a stream that ends early leaves the rest flat.</param>
    /// <param name="columns">Peaks across the file.</param>
    /// <param name="sampleRate">Samples a second of the stream.</param>
    public WaveformBuilder(double durationSeconds, int columns = WaveformCommand.Columns, int sampleRate = WaveformCommand.SampleRate)
    {
        _duration = Math.Max(0, durationSeconds);
        _peaks = new float[Math.Max(1, columns)];
        _samplesPerColumn = Math.Max(1, _duration * sampleRate / _peaks.Length);
    }

    /// <summary>Adds raw bytes; a sample split between two calls is joined.</summary>
    public void Add(ReadOnlySpan<byte> bytes)
    {
        var i = 0;
        if (_odd >= 0 && bytes.Length > 0)
        {
            Take((short)(_odd | (bytes[0] << 8)));
            _odd = -1;
            i = 1;
        }

        for (; i + 1 < bytes.Length; i += 2)
        {
            Take(BinaryPrimitives.ReadInt16LittleEndian(bytes.Slice(i, 2)));
        }

        if (i < bytes.Length)
        {
            _odd = bytes[i];
        }
    }

    public Waveform Build() => new(new EquatableArray<float>(_peaks), _duration);

    private void Take(short sample)
    {
        var column = (int)Math.Min(_peaks.Length - 1, _sample++ / _samplesPerColumn);
        var level = Math.Abs(sample / 32768f);
        if (level > _peaks[column])
        {
            _peaks[column] = level;
        }
    }
}
