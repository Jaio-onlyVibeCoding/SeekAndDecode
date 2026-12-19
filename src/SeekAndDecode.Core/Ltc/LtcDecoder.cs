namespace SeekAndDecode.Core.Ltc;

/// <summary>One LTC frame read back: its label, user bits, drop-frame flag and the sample (fractional) where its first edge crosses zero.</summary>
public sealed record DecodedLtcFrame(Timecode Label, uint UserBits, bool DropFrame, double StartSample);

/// <summary>
/// A small LTC reader to check what <see cref="LtcEncoder"/> writes (tests and <c>--selftest</c>; reading LTC files is not a feature, spec/58).
/// It finds the zero crossings (linear interpolation), reads a long interval as 0 and two short ones as 1 at the known rate, and cuts
/// frames at the sync word.
/// </summary>
public static class LtcDecoder
{
    public static IReadOnlyList<DecodedLtcFrame> Decode(ReadOnlySpan<double> samples, int sampleRate, LtcRateInfo rate)
    {
        ArgumentNullException.ThrowIfNull(rate);
        var crossings = new List<double>();
        for (var i = 0; i + 1 < samples.Length; i++)
        {
            double a = samples[i], b = samples[i + 1];
            if ((a <= 0 && b > 0) || (a >= 0 && b < 0))
            {
                crossings.Add(i + (a / (a - b)));
            }
        }

        var bitLength = (double)sampleRate * rate.Denominator / rate.Numerator / LtcFrameBits.BitCount;
        var bits = new List<bool>();
        var starts = new List<double>();
        for (var k = 0; k + 1 < crossings.Count;)
        {
            var interval = crossings[k + 1] - crossings[k];
            if (interval > 0.75 * bitLength)
            {
                bits.Add(false);
                starts.Add(crossings[k]);
                k++;
            }
            else if (k + 2 < crossings.Count || samples.Length - crossings[k + 1] > 0.4 * bitLength)
            {
                // The last 1 of the file ends on the next frame's edge, at the very end: its second half is enough.
                bits.Add(true);
                starts.Add(crossings[k]);
                k += 2;
            }
            else
            {
                break;
            }
        }

        var frames = new List<DecodedLtcFrame>();
        for (var i = 0; i + LtcFrameBits.BitCount <= bits.Count;)
        {
            if (!LtcFrameBits.HasSyncWord(bits, i))
            {
                i++;
                continue;
            }

            var (label, user, dropFrame) = LtcFrameBits.Decode(bits.GetRange(i, LtcFrameBits.BitCount));
            frames.Add(new DecodedLtcFrame(label, user, dropFrame, starts[i]));
            i += LtcFrameBits.BitCount;
        }

        return frames;
    }
}
