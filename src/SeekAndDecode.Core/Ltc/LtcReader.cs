namespace SeekAndDecode.Core.Ltc;

/// <summary>Which way the LTC ran: forward, or backward (tape or audio played in reverse, read from the reversed sync word).</summary>
public enum LtcDirection
{
    Forward,
    Backward,
}

/// <summary>
/// One LTC frame read from audio. <paramref name="StartSample"/> is where the frame starts in the file (the zero crossing of its first
/// bit; for a backward frame, of the first bit received), <paramref name="EndSample"/> where its last bit ends (estimated).
/// </summary>
public readonly record struct LtcReadFrame(Timecode Label, uint UserBits, bool DropFrame, LtcDirection Direction, double StartSample, double EndSample);

/// <summary>
/// Streaming LTC reader (spec/58 "Read tab"): fed with float samples in chunks of any size, it finds the zero crossings (with
/// hysteresis against noise, sub-sample interpolation), learns the bit length from the signal (any rate, speed 0.8x to 1.2x, and it
/// follows a slow drift), decodes biphase-mark bits and reports every frame that ends with the forward or the reversed sync word.
/// Memory stays bounded for any length. No I/O.
/// </summary>
public sealed class LtcReader
{
    /// <summary>Signals below this peak (about -70 dBFS) are taken as silence.</summary>
    private const double SilenceFloor = 3e-4;

    private const int AcquireIntervals = 48;

    private static readonly bool[] ForwardSync = Sync(reversed: false);
    private static readonly bool[] BackwardSync = Sync(reversed: true);

    private readonly int _sampleRate;
    private readonly Action<LtcReadFrame> _onFrame;
    private readonly double _envelopeDecay;
    private readonly double _minHalf;
    private readonly double _maxBit;
    private readonly bool[] _bits = new bool[LtcFrameBits.BitCount];
    private readonly double[] _starts = new double[LtcFrameBits.BitCount];
    private readonly List<double> _acquire = new(AcquireIntervals);

    private long _index;
    private float _previous;
    private bool _hasPrevious;
    private int _state;
    private double _lastZero = double.NaN;
    private double _envelope;
    private double _lastEdge = double.NaN;
    private double _bitLength;
    private double _pendingHalf = double.NaN;
    private int _head;
    private int _count;
    private int _bitsSinceFrame;
    private long _evenFrames;
    private long _oddFrames;

    public LtcReader(int sampleRate, Action<LtcReadFrame> onFrame)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(sampleRate, 8000);
        ArgumentNullException.ThrowIfNull(onFrame);
        _sampleRate = sampleRate;
        _onFrame = onFrame;
        _envelopeDecay = Math.Exp(-1.0 / (0.02 * sampleRate));

        // 30 fps at 1.2x has the shortest half bit, 23.976 fps at 0.8x the longest bit
        _minHalf = sampleRate / (LtcFrameBits.BitCount * 30.0 * 1.2 * 2);
        _maxBit = sampleRate / (LtcFrameBits.BitCount * (24000.0 / 1001) * 0.8);
    }

    public int SampleRate => _sampleRate;

    /// <summary>Samples read so far.</summary>
    public long SamplesRead => _index;

    /// <summary>The highest absolute sample value seen (1.0 = full scale).</summary>
    public double Peak { get; private set; }

    /// <summary>The bit length the reader follows now, in samples (0 while it is still learning it).</summary>
    public double BitLength => _bitLength;

    public void Feed(ReadOnlySpan<float> samples)
    {
        foreach (var x in samples)
        {
            var magnitude = Math.Abs(x);
            if (magnitude > Peak)
            {
                Peak = magnitude;
            }

            _envelope = Math.Max(magnitude, _envelope * _envelopeDecay);
            if (_hasPrevious && ((_previous <= 0 && x > 0) || (_previous >= 0 && x < 0)))
            {
                _lastZero = _index - 1 + (_previous / (double)(_previous - x));
            }

            var threshold = Math.Max(0.1 * _envelope, SilenceFloor);
            if (x > threshold && _state != 1)
            {
                if (_state == -1)
                {
                    Edge(_lastZero);
                }

                _state = 1;
            }
            else if (x < -threshold && _state != -1)
            {
                if (_state == 1)
                {
                    Edge(_lastZero);
                }

                _state = -1;
            }

            _previous = x;
            _hasPrevious = true;
            _index++;
        }
    }

    /// <summary>
    /// End of the audio: the last bit of a frame ends on the next frame's edge, which is not in the file. A waiting half is enough for a 1;
    /// a frame one bit short with a whole bit of signal after its last edge ends with a 0 (the last bit of a backward frame is bit 0).
    /// </summary>
    public void Finish()
    {
        if (_bitLength > 0 && !double.IsNaN(_pendingHalf) && _index - _pendingHalf >= 0.7 * _bitLength)
        {
            PushBit(true, _pendingHalf);
        }
        else if (_bitLength > 0 && double.IsNaN(_pendingHalf) && _count == LtcFrameBits.BitCount - 1 && !double.IsNaN(_lastEdge)
            && _index - _lastEdge >= 0.9 * _bitLength)
        {
            PushBit(false, _lastEdge);
        }

        _pendingHalf = double.NaN;
    }

    private void Edge(double time)
    {
        if (double.IsNaN(time))
        {
            return;
        }

        if (double.IsNaN(_lastEdge))
        {
            _lastEdge = time;
            return;
        }

        var interval = time - _lastEdge;
        var start = _lastEdge;
        _lastEdge = time;
        Interval(interval, start);
    }

    private void Interval(double interval, double start)
    {
        if (interval < 0.7 * _minHalf || interval > 1.5 * _maxBit)
        {
            // A glitch, or silence between two signals
            ResetBits();
            return;
        }

        if (_bitLength == 0)
        {
            Acquire(interval);
            return;
        }

        if (interval > 1.5 * _bitLength || interval < 0.25 * _bitLength)
        {
            ResetBits();
            return;
        }

        if (interval >= 0.75 * _bitLength)
        {
            // A long interval is a 0; a half bit left waiting means a lost or extra edge: the bits so far cannot be trusted
            if (!double.IsNaN(_pendingHalf))
            {
                ResetBits();
            }

            PushBit(false, start);
            _bitLength = (0.95 * _bitLength) + (0.05 * interval);
        }
        else if (double.IsNaN(_pendingHalf))
        {
            _pendingHalf = start;
        }
        else
        {
            var full = start + interval - _pendingHalf;
            PushBit(true, _pendingHalf);
            _pendingHalf = double.NaN;
            _bitLength = (0.95 * _bitLength) + (0.05 * full);
        }

        if (_bitsSinceFrame > 3 * LtcFrameBits.BitCount)
        {
            // Locked on a wrong length (or on noise): learn it again
            _bitLength = 0;
            _bitsSinceFrame = 0;
            ResetBits();
        }
    }

    /// <summary>
    /// Every LTC frame holds 0 bits (the sync word has three), so the longest intervals are whole bits: the length is taken near the top
    /// of the first intervals, leaving out the very longest (noise).
    /// </summary>
    private void Acquire(double interval)
    {
        _acquire.Add(interval);
        if (_acquire.Count < AcquireIntervals)
        {
            return;
        }

        _acquire.Sort();
        var length = _acquire[(int)(AcquireIntervals * 0.9)];
        _acquire.Clear();
        if (length >= 2 * _minHalf * 0.9 && length <= _maxBit)
        {
            _bitLength = length;
            _bitsSinceFrame = 0;
        }
    }

    private void ResetBits()
    {
        _count = 0;
        _pendingHalf = double.NaN;
    }

    private void PushBit(bool bit, double start)
    {
        var n = LtcFrameBits.BitCount;
        if (_count < n)
        {
            _bits[(_head + _count) % n] = bit;
            _starts[(_head + _count) % n] = start;
            _count++;
        }
        else
        {
            _bits[_head] = bit;
            _starts[_head] = start;
            _head = (_head + 1) % n;
        }

        _bitsSinceFrame++;
        if (_count < n)
        {
            return;
        }

        if (Matches(LtcFrameBits.BitCount - 16, ForwardSync))
        {
            Emit(LtcDirection.Forward, i => _bits[(_head + i) % n]);
        }
        else if (Matches(0, BackwardSync))
        {
            Emit(LtcDirection.Backward, i => _bits[(_head + n - 1 - i) % n]);
        }
    }

    private bool Matches(int offset, bool[] word)
    {
        for (var i = 0; i < word.Length; i++)
        {
            if (_bits[(_head + offset + i) % LtcFrameBits.BitCount] != word[i])
            {
                return false;
            }
        }

        return true;
    }

    private void Emit(LtcDirection direction, Func<int, bool> frameBit)
    {
        var n = LtcFrameBits.BitCount;
        var bits = new bool[n];
        for (var i = 0; i < n; i++)
        {
            bits[i] = frameBit(i);
        }

        var (label, user, dropFrame) = LtcFrameBits.Decode(bits);
        var start = _starts[_head];
        var end = _starts[(_head + n - 1) % n] + _bitLength;
        _count = 0;

        // The polarity bit makes every frame hold an even number of ones (ST 12-1). Some old devices never set it, so an odd count
        // rejects the frame only once the source has shown that it sets it (most frames even)
        var even = bits.Count(b => b) % 2 == 0;
        var parityTrusted = _evenFrames >= 8 && _evenFrames > 4 * _oddFrames;
        if ((!even && parityTrusted) || label.Hours > 23 || label.Minutes > 59 || label.Seconds > 59 || label.Frames > 29)
        {
            return;
        }

        _bitsSinceFrame = 0;
        if (even)
        {
            _evenFrames++;
        }
        else
        {
            _oddFrames++;
        }

        _onFrame(new LtcReadFrame(label, user, dropFrame, direction, start, end));
    }

    private static bool[] Sync(bool reversed)
    {
        // Bits 64-79: 0011 1111 1111 1101 (ST 12-1); received backwards it comes first, last bit first
        const string word = "0011111111111101";
        var bits = word.Select(c => c == '1').ToArray();
        if (reversed)
        {
            Array.Reverse(bits);
        }

        return bits;
    }
}
