namespace SeekAndDecode.Core.Ltc;

/// <summary>
/// Turns a <see cref="LtcSpan"/> into audio samples (spec/58), pure and streaming: the caller passes buffers and the encoder fills them
/// in order, so memory stays bounded for any length.
/// <para>
/// Every edge is at its exact time from the exact rational rate (decision M5d-5, sub-sample), so there is no drift after hours; the file
/// holds round(frames * sampleRate * den / num) samples.
/// Every frame is 80 bits of biphase mark: a transition at the start of every bit and one in the middle of a 1. Each transition is a
/// raised-cosine edge with a rise time of 25 us from 10 % to 90 % (ST 12-1, decision M5d-1), centred on its exact time, never a hard step.
/// The level before every frame is low (the polarity bit keeps the transitions per frame even); the file starts on the first edge.
/// </para>
/// </summary>
public sealed class LtcEncoder
{
    /// <summary>The 10-90 % rise and fall time (decision M5d-1).</summary>
    public const double RiseTimeSeconds = 25e-6;

    private const int HalfBitsPerFrame = 2 * LtcFrameBits.BitCount;

    /// <summary>A raised cosine edge goes from 10 % to 90 % in 1 - 2 acos(0.8) / pi of its full width.</summary>
    private static readonly double EdgeWidthSeconds = RiseTimeSeconds / (1 - (2 * Math.Acos(0.8) / Math.PI));

    private readonly LtcSpan _span;
    private readonly int _sampleRate;
    private readonly uint _userBits;
    private readonly double _amplitude;
    private readonly double _halfWidthSamples;

    /// <summary>The frame of the file the cached levels belong to, -1 when none.</summary>
    private long _cachedFrame = -1;

    /// <summary>The half bit (since the start of the file) of the last sample produced, and its boundaries in samples.</summary>
    private long _half;

    private double _startBoundary;

    private double _nextBoundary;

    /// <summary>Level of each half bit of the cached frame (after its starting boundary): +1 or -1.</summary>
    private readonly double[] _levels = new double[HalfBitsPerFrame];

    /// <summary>Whether a transition happens at the start of each half bit of the cached frame.</summary>
    private readonly bool[] _edges = new bool[HalfBitsPerFrame];

    public LtcEncoder(LtcSpan span, int sampleRate, double peakDbfs, uint userBits)
    {
        ArgumentNullException.ThrowIfNull(span);
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        _span = span;
        _sampleRate = sampleRate;
        _userBits = userBits;
        _amplitude = Math.Pow(10, peakDbfs / 20);
        _halfWidthSamples = EdgeWidthSeconds * sampleRate / 2;
        TotalSamples = span.Rate.SampleAt(span.FrameCount, sampleRate);
        Seek(0);
    }

    /// <summary>Continues at <paramref name="sample"/> (0 to <see cref="TotalSamples"/>); the following samples are the same as without it.</summary>
    public void Seek(long sample)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(sample);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(sample, TotalSamples);
        var rate = _span.Rate;
        Position = sample;
        _half = (long)((Int128)sample * HalfBitsPerFrame * rate.Numerator / ((Int128)_sampleRate * rate.Denominator));
        _startBoundary = BoundarySample(_half);
        _nextBoundary = BoundarySample(_half + 1);
    }

    /// <summary>The length of the file in samples (per channel).</summary>
    public long TotalSamples { get; }

    /// <summary>Samples already produced.</summary>
    public long Position { get; private set; }

    /// <summary>The peak value of the signal, 10^(dBFS/20).</summary>
    public double Amplitude => _amplitude;

    /// <summary>The first sample of frame <paramref name="index"/> of the file (its first edge is at <see cref="FrameEdgeSample"/>).</summary>
    public long FrameStartSample(long index) => _span.Rate.SampleAt(index, _sampleRate);

    /// <summary>The exact time of the first edge of frame <paramref name="index"/>, in samples (fractional; decision M5d-5).</summary>
    public double FrameEdgeSample(long index) => BoundarySample(index * HalfBitsPerFrame);

    /// <summary>Fills <paramref name="buffer"/> with the next samples (one per sample time, mono); returns how many, 0 at the end.</summary>
    public int Render(Span<double> buffer)
    {
        var count = (int)Math.Min(buffer.Length, TotalSamples - Position);
        for (var i = 0; i < count; i++)
        {
            buffer[i] = SampleValue(Position + i);
        }

        Position += count;
        return count;
    }

    private double SampleValue(long sample)
    {
        // The half bit that holds the sample: boundaries only move forward, so one comparison per sample (exact rational boundaries).
        while (sample >= _nextBoundary)
        {
            _half++;
            _startBoundary = _nextBoundary;
            _nextBoundary = BoundarySample(_half + 1);
        }

        var half = _half;
        var level = LevelOf(half);

        // The nearest boundary: the start of this half bit or of the next one; edges never overlap (a half bit is at least 208 us).
        var startOffset = sample - _startBoundary;
        var nextOffset = _nextBoundary - sample;
        if (nextOffset < _halfWidthSamples && HasEdge(half + 1))
        {
            return _amplitude * Blend(level, -level, 0.5 - (nextOffset / (2 * _halfWidthSamples)));
        }

        if (startOffset < _halfWidthSamples && HasEdge(half))
        {
            return _amplitude * Blend(-level, level, 0.5 + (startOffset / (2 * _halfWidthSamples)));
        }

        return _amplitude * level;
    }

    /// <summary>The exact sample time (fractional) of half-bit boundary <paramref name="half"/>.</summary>
    private double BoundarySample(long half)
    {
        var rate = _span.Rate;
        var numerator = (Int128)half * _sampleRate * rate.Denominator;
        var denominator = (Int128)HalfBitsPerFrame * rate.Numerator;
        var whole = numerator / denominator;
        return (double)whole + ((double)(numerator - (whole * denominator)) / (double)denominator);
    }

    /// <summary>x from 0 to 1 across the edge: 0.5 - 0.5 cos(pi x), from <paramref name="from"/> to <paramref name="to"/>.</summary>
    private static double Blend(double from, double to, double x) =>
        from + ((to - from) * (0.5 - (0.5 * Math.Cos(Math.PI * Math.Clamp(x, 0, 1)))));

    private double LevelOf(long half)
    {
        Load(half / HalfBitsPerFrame);
        return _levels[(int)(half % HalfBitsPerFrame)];
    }

    private bool HasEdge(long half)
    {
        Load(half / HalfBitsPerFrame);
        return _edges[(int)(half % HalfBitsPerFrame)];
    }

    private void Load(long frame)
    {
        if (frame == _cachedFrame)
        {
            return;
        }

        var bits = LtcFrameBits.Encode(_span.LabelAt(frame), _span.Rate, _userBits);
        var level = -1.0;
        for (var h = 0; h < HalfBitsPerFrame; h++)
        {
            var edge = h % 2 == 0 || bits[h / 2];
            if (edge)
            {
                level = -level;
            }

            _edges[h] = edge;
            _levels[h] = level;
        }

        _cachedFrame = frame;
    }
}
