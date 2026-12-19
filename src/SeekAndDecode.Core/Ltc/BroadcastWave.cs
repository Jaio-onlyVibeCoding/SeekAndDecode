using System.Buffers.Binary;
using System.Text;

namespace SeekAndDecode.Core.Ltc;

/// <summary>PCM format of a Timecoder file (spec/58 "Advanced").</summary>
public sealed record WaveFormat(int SampleRate, int BitDepth, int Channels)
{
    public int BytesPerSample => BitDepth / 8;

    public int BlockAlign => BytesPerSample * Channels;
}

/// <summary>
/// The byte layout of a Broadcast WAV file (spec/58): RIFF/WAVE, "fmt " (PCM), "bext" (EBU Tech 3285 version 1, 602 bytes, no coding
/// history) and "data". When the file would not fit the 32-bit RIFF size it is written as RF64 (EBU Tech 3306): "RF64", a "ds64" chunk
/// with the 64-bit sizes and 0xFFFFFFFF in the 32-bit fields. The whole layout is known before writing, so the size estimate is exact.
/// </summary>
public sealed record BroadcastWaveLayout(WaveFormat Format, long SampleFrames, bool IsRf64)
{
    /// <summary>The bext chunk body: Description 256, Originator 32, OriginatorReference 32, Date 10, Time 8, TimeReference 8, Version 2, UMID 64, reserved 190.</summary>
    public const int BextSize = 602;

    private const int FmtSize = 16;
    private const int Ds64Size = 28;
    private const int ChunkHeader = 8;

    /// <summary>Everything before the samples.</summary>
    public int HeaderBytes => 12 + (IsRf64 ? ChunkHeader + Ds64Size : 0) + ChunkHeader + FmtSize + ChunkHeader + BextSize + ChunkHeader;

    public long DataBytes => SampleFrames * Format.BlockAlign;

    /// <summary>A chunk of odd size is followed by one zero byte.</summary>
    public int PadBytes => (int)(DataBytes & 1);

    public long TotalBytes => HeaderBytes + DataBytes + PadBytes;

    /// <summary>
    /// The layout of a file of <paramref name="sampleFrames"/> samples per channel; RF64 when the RIFF size passes
    /// <paramref name="rf64Above"/> (the 32-bit limit; tests pass a smaller one).
    /// </summary>
    public static BroadcastWaveLayout For(WaveFormat format, long sampleFrames, long rf64Above = uint.MaxValue)
    {
        ArgumentNullException.ThrowIfNull(format);
        var plain = new BroadcastWaveLayout(format, sampleFrames, false);
        return plain.TotalBytes - 8 > rf64Above ? plain with { IsRf64 = true } : plain;
    }

    /// <summary>The header bytes; the samples follow, then <see cref="PadBytes"/> zero bytes.</summary>
    public byte[] Header(BextInfo bext)
    {
        ArgumentNullException.ThrowIfNull(bext);
        var bytes = new byte[HeaderBytes];
        var at = 0;
        var riffSize = TotalBytes - 8;
        Ascii(bytes, ref at, IsRf64 ? "RF64" : "RIFF");
        U32(bytes, ref at, IsRf64 ? uint.MaxValue : (uint)riffSize);
        Ascii(bytes, ref at, "WAVE");
        if (IsRf64)
        {
            Ascii(bytes, ref at, "ds64");
            U32(bytes, ref at, Ds64Size);
            U64(bytes, ref at, (ulong)riffSize);
            U64(bytes, ref at, (ulong)DataBytes);
            U64(bytes, ref at, (ulong)SampleFrames);
            U32(bytes, ref at, 0); // no table
        }

        Ascii(bytes, ref at, "fmt ");
        U32(bytes, ref at, FmtSize);
        U16(bytes, ref at, 1); // PCM
        U16(bytes, ref at, (ushort)Format.Channels);
        U32(bytes, ref at, (uint)Format.SampleRate);
        U32(bytes, ref at, (uint)(Format.SampleRate * Format.BlockAlign));
        U16(bytes, ref at, (ushort)Format.BlockAlign);
        U16(bytes, ref at, (ushort)Format.BitDepth);

        Ascii(bytes, ref at, "bext");
        U32(bytes, ref at, BextSize);
        var bextStart = at;
        Text(bytes, bextStart, 256, bext.Description);
        Text(bytes, bextStart + 256, 32, bext.Originator);
        Text(bytes, bextStart + 288, 32, bext.OriginatorReference);
        Text(bytes, bextStart + 320, 10, bext.Created.ToString("yyyy-MM-dd", System.Globalization.CultureInfo.InvariantCulture));
        Text(bytes, bextStart + 330, 8, bext.Created.ToString("HH:mm:ss", System.Globalization.CultureInfo.InvariantCulture));
        var reference = bextStart + 338;
        U64(bytes, ref reference, (ulong)bext.TimeReference);
        var version = bextStart + 346;
        U16(bytes, ref version, 1);
        at = bextStart + BextSize;

        Ascii(bytes, ref at, "data");
        U32(bytes, ref at, IsRf64 ? uint.MaxValue : (uint)DataBytes);
        return bytes;
    }

    /// <summary>
    /// Writes <paramref name="samples"/> (-1..1, one per sample time) as PCM into <paramref name="destination"/>, the same value on every
    /// channel; returns the bytes written. 16 and 24 bit little endian, rounded to the nearest step.
    /// </summary>
    public int WriteSamples(ReadOnlySpan<double> samples, Span<byte> destination)
    {
        var at = 0;
        var bytes = Format.BytesPerSample;
        var scale = Format.BitDepth == 16 ? 32767.0 : 8388607.0;
        foreach (var sample in samples)
        {
            var value = (int)Math.Round(Math.Clamp(sample, -1, 1) * scale, MidpointRounding.AwayFromZero);
            for (var c = 0; c < Format.Channels; c++)
            {
                destination[at] = (byte)value;
                destination[at + 1] = (byte)(value >> 8);
                if (bytes == 3)
                {
                    destination[at + 2] = (byte)(value >> 16);
                }

                at += bytes;
            }
        }

        return at;
    }

    private static void Ascii(byte[] bytes, ref int at, string text)
    {
        Encoding.ASCII.GetBytes(text, bytes.AsSpan(at));
        at += text.Length;
    }

    private static void Text(byte[] bytes, int at, int length, string text)
    {
        var ascii = new string([.. text.Select(c => c is >= ' ' and <= '~' ? c : '_')]);
        Encoding.ASCII.GetBytes(ascii.Length > length ? ascii[..length] : ascii, bytes.AsSpan(at, length));
    }

    private static void U16(byte[] bytes, ref int at, ushort value)
    {
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(at), value);
        at += 2;
    }

    private static void U32(byte[] bytes, ref int at, uint value)
    {
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(at), value);
        at += 4;
    }

    private static void U64(byte[] bytes, ref int at, ulong value)
    {
        BinaryPrimitives.WriteUInt64LittleEndian(bytes.AsSpan(at), value);
        at += 8;
    }
}

/// <summary>The bext values: TimeReference = the first sample's position since midnight, in samples.</summary>
public sealed record BextInfo(string Description, string Originator, string OriginatorReference, DateTime Created, long TimeReference);
