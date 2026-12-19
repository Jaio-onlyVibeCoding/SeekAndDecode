using System.Globalization;

namespace SeekAndDecode.Core.Queue;

/// <summary>One block of <c>-progress</c> output: what ffmpeg has written so far.</summary>
public readonly record struct ProgressSnapshot(long? Frame, double? OutTimeSeconds, double? Speed, bool IsEnd)
{
    /// <summary>0..1 against the expected duration, else the expected frame count; null when neither can say.</summary>
    public double? Fraction(double? durationSeconds, long? frameCount)
    {
        if (IsEnd)
        {
            return 1;
        }

        if (durationSeconds is > 0 && OutTimeSeconds is { } time)
        {
            return Math.Clamp(time / durationSeconds.Value, 0, 1);
        }

        if (frameCount is > 0 && Frame is { } frame)
        {
            return Math.Clamp((double)frame / frameCount.Value, 0, 1);
        }

        return null;
    }
}

/// <summary>
/// Reads ffmpeg's <c>-progress</c> lines (key=value, a block ends with <c>progress=continue</c> or <c>progress=end</c>), whatever the
/// command (spec/65 rule 8). Not thread-safe: one parser per process.
/// </summary>
public sealed class FfmpegProgressParser
{
    private long? _frame;
    private double? _outTime;
    private double? _speed;

    /// <summary>Feeds one line; returns a snapshot when a block ends.</summary>
    public ProgressSnapshot? Feed(string? line)
    {
        if (string.IsNullOrEmpty(line))
        {
            return null;
        }

        var equals = line.IndexOf('=', StringComparison.Ordinal);
        if (equals <= 0)
        {
            return null;
        }

        var key = line[..equals].Trim();
        var value = line[(equals + 1)..].Trim();
        switch (key)
        {
            case "frame":
                _frame = long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var frame) ? frame : _frame;
                break;
            case "out_time_us":
            case "out_time_ms": // ffmpeg writes microseconds under this name too
                if (long.TryParse(value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out var micro) && micro >= 0)
                {
                    _outTime = micro / 1_000_000.0;
                }

                break;
            case "speed":
                var number = value.EndsWith('x') ? value[..^1] : value;
                _speed = double.TryParse(number, NumberStyles.Float, CultureInfo.InvariantCulture, out var speed) && double.IsFinite(speed) && speed > 0 ? speed : null;
                break;
            case "progress":
                return new ProgressSnapshot(_frame, _outTime, _speed, value == "end");
        }

        return null;
    }
}
