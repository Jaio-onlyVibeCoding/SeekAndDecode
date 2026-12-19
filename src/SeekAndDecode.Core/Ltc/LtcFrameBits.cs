namespace SeekAndDecode.Core.Ltc;

/// <summary>
/// The 80 bits of one SMPTE ST 12-1 LTC frame, bit 0 sent first (spec/58). Flags: drop-frame (bit 10) from the rate, colour frame and the
/// binary group flags 0, the polarity correction bit (bit 59 at 25 fps, bit 27 at the other rates) set so the frame has an even number of
/// zeros, so every frame starts with the same phase. User bits: the lowest hex digit is binary group 1 (bits 4-7), the highest group 8
/// (bits 60-63), so the 8 digits read like the timecode on a reader (decision M5d-4).
/// </summary>
public static class LtcFrameBits
{
    public const int BitCount = 80;

    /// <summary>Bits 64-79: 0011 1111 1111 1101, the sync word.</summary>
    private static readonly int[] SyncWord = [0, 0, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 1, 0, 1];

    private static readonly int[] UserGroupStart = [4, 12, 20, 28, 36, 44, 52, 60];

    /// <summary>The frame's bits, index = order sent.</summary>
    public static bool[] Encode(Timecode label, LtcRateInfo rate, uint userBits)
    {
        ArgumentNullException.ThrowIfNull(rate);
        var bits = new bool[BitCount];
        Put(bits, 0, 4, label.Frames % 10);
        Put(bits, 8, 2, label.Frames / 10);
        bits[10] = rate.DropFrame;
        Put(bits, 16, 4, label.Seconds % 10);
        Put(bits, 24, 3, label.Seconds / 10);
        Put(bits, 32, 4, label.Minutes % 10);
        Put(bits, 40, 3, label.Minutes / 10);
        Put(bits, 48, 4, label.Hours % 10);
        Put(bits, 56, 2, label.Hours / 10);
        for (var group = 0; group < UserGroupStart.Length; group++)
        {
            Put(bits, UserGroupStart[group], 4, (int)((userBits >> (4 * group)) & 0xF));
        }

        for (var i = 0; i < SyncWord.Length; i++)
        {
            bits[64 + i] = SyncWord[i] == 1;
        }

        // Even number of zeros = even number of ones (80 bits): the polarity bit makes the ones even.
        bits[PolarityBit(rate)] = bits.Count(b => b) % 2 == 1;
        return bits;
    }

    /// <summary>The polarity correction bit: 59 at 25 fps, 27 at 24 and 30 counting rates (ST 12-1).</summary>
    public static int PolarityBit(LtcRateInfo rate)
    {
        ArgumentNullException.ThrowIfNull(rate);
        return rate.FramesPerSecond == 25 ? 59 : 27;
    }

    /// <summary>The timecode and user bits of 80 decoded bits; the decoder's side of <see cref="Encode"/>.</summary>
    public static (Timecode Label, uint UserBits, bool DropFrame) Decode(IReadOnlyList<bool> bits)
    {
        ArgumentNullException.ThrowIfNull(bits);
        var label = new Timecode(
            Get(bits, 48, 4) + (10 * Get(bits, 56, 2)),
            Get(bits, 32, 4) + (10 * Get(bits, 40, 3)),
            Get(bits, 16, 4) + (10 * Get(bits, 24, 3)),
            Get(bits, 0, 4) + (10 * Get(bits, 8, 2)));
        uint user = 0;
        for (var group = 0; group < UserGroupStart.Length; group++)
        {
            user |= (uint)Get(bits, UserGroupStart[group], 4) << (4 * group);
        }

        return (label, user, bits[10]);
    }

    /// <summary>True when bits 64-79 hold the sync word.</summary>
    public static bool HasSyncWord(IReadOnlyList<bool> bits, int offset)
    {
        ArgumentNullException.ThrowIfNull(bits);
        for (var i = 0; i < SyncWord.Length; i++)
        {
            if (bits[offset + 64 + i] != (SyncWord[i] == 1))
            {
                return false;
            }
        }

        return true;
    }

    private static void Put(bool[] bits, int start, int count, int value)
    {
        for (var i = 0; i < count; i++)
        {
            bits[start + i] = ((value >> i) & 1) == 1;
        }
    }

    private static int Get(IReadOnlyList<bool> bits, int start, int count)
    {
        var value = 0;
        for (var i = 0; i < count; i++)
        {
            value |= (bits[start + i] ? 1 : 0) << i;
        }

        return value;
    }
}
