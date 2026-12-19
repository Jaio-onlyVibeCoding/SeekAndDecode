using System.Buffers.Binary;
using System.Text;

namespace SeekAndDecode.Core.Ltc;

/// <summary>What <see cref="BroadcastWaveReader.Read"/> found: the format, the bext values and the first channel's samples (-1..1).</summary>
public sealed record BroadcastWaveContent(WaveFormat Format, bool IsRf64, long SampleFrames, string? Description, long? TimeReference, double[] FirstChannel);

/// <summary>
/// Reads back the PCM files the Timecoder writes (tests and <c>--selftest</c>): RIFF or RF64, "fmt " PCM 16/24 bit, "bext", "data".
/// Returns null for anything else. Pure: the caller passes the file's bytes.
/// </summary>
public static class BroadcastWaveReader
{
    public static BroadcastWaveContent? Read(ReadOnlySpan<byte> file)
    {
        if (file.Length < 12 || Tag(file, 8) != "WAVE" || Tag(file, 0) is not ("RIFF" or "RF64"))
        {
            return null;
        }

        var rf64 = Tag(file, 0) == "RF64";
        long? ds64Data = null;
        WaveFormat? format = null;
        string? description = null;
        long? timeReference = null;
        var at = 12;
        while (at + 8 <= file.Length)
        {
            var id = Tag(file, at);
            long size = BinaryPrimitives.ReadUInt32LittleEndian(file[(at + 4)..]);
            var body = at + 8;
            if (id == "ds64")
            {
                ds64Data = (long)BinaryPrimitives.ReadUInt64LittleEndian(file[(body + 8)..]);
            }
            else if (id == "fmt ")
            {
                if (BinaryPrimitives.ReadUInt16LittleEndian(file[body..]) != 1)
                {
                    return null;
                }

                format = new WaveFormat(
                    (int)BinaryPrimitives.ReadUInt32LittleEndian(file[(body + 4)..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(file[(body + 14)..]),
                    BinaryPrimitives.ReadUInt16LittleEndian(file[(body + 2)..]));
            }
            else if (id == "bext")
            {
                description = Encoding.ASCII.GetString(file.Slice(body, 256)).TrimEnd('\0');
                timeReference = (long)BinaryPrimitives.ReadUInt64LittleEndian(file[(body + 338)..]);
            }
            else if (id == "data")
            {
                if (format is null || format.BitDepth is not (16 or 24))
                {
                    return null;
                }

                if (rf64 && size == uint.MaxValue)
                {
                    size = ds64Data ?? 0;
                }

                size = Math.Min(size, file.Length - body);
                var frames = size / format.BlockAlign;
                var samples = new double[frames];
                for (long i = 0; i < frames; i++)
                {
                    var p = body + (int)(i * format.BlockAlign);
                    samples[i] = format.BitDepth == 16
                        ? BinaryPrimitives.ReadInt16LittleEndian(file[p..]) / 32767.0
                        : (((file[p + 2] << 24) | (file[p + 1] << 16) | (file[p] << 8)) >> 8) / 8388607.0;
                }

                return new BroadcastWaveContent(format, rf64, frames, description, timeReference, samples);
            }

            at = body + (int)size + (int)(size & 1);
        }

        return null;
    }

    private static string Tag(ReadOnlySpan<byte> file, int at) => Encoding.ASCII.GetString(file.Slice(at, 4));
}
