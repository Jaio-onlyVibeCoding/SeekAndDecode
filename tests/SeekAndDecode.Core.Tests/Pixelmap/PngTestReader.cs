using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace SeekAndDecode.Core.Tests.Pixelmap;

/// <summary>A minimal PNG reader for the tests: checks signature and CRCs, inflates IDAT, undoes the five filters. 8-bit RGB, RGBA or greyscale.</summary>
internal sealed record PngImage(int Width, int Height, byte[] Rgb, IReadOnlyList<string> Chunks, bool HasAlpha = false, bool IsGrey = false)
{
    private int Bpp => IsGrey ? 1 : HasAlpha ? 4 : 3;

    public (byte R, byte G, byte B) At(int x, int y)
    {
        if (IsGrey)
        {
            var v = Rgb[(y * Width) + x];
            return (v, v, v);
        }

        var i = ((y * Width) + x) * Bpp;
        return (Rgb[i], Rgb[i + 1], Rgb[i + 2]);
    }

    public byte Alpha(int x, int y) => HasAlpha ? Rgb[(((y * Width) + x) * 4) + 3] : (byte)255;

    public static PngImage Read(byte[] data)
    {
        byte[] signature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];
        Assert.True(data.AsSpan(0, 8).SequenceEqual(signature), "PNG signature");
        var pos = 8;
        var chunks = new List<string>();
        using var idat = new MemoryStream();
        int width = 0, height = 0, bpp = 3;
        while (pos < data.Length)
        {
            var length = BinaryPrimitives.ReadInt32BigEndian(data.AsSpan(pos));
            var type = Encoding.ASCII.GetString(data, pos + 4, 4);
            var body = data.AsSpan(pos + 8, length);
            var crc = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(pos + 8 + length));
            Assert.Equal(Crc(data.AsSpan(pos + 4, length + 4)), crc);
            chunks.Add(type);
            if (type == "IHDR")
            {
                width = BinaryPrimitives.ReadInt32BigEndian(body);
                height = BinaryPrimitives.ReadInt32BigEndian(body[4..]);
                Assert.Equal(8, body[8]);
                Assert.True(body[9] is 0 or 2 or 6, "colour type grey, RGB or RGBA");
                bpp = body[9] switch { 6 => 4, 0 => 1, _ => 3 };
            }
            else if (type == "IDAT")
            {
                idat.Write(body);
            }

            pos += 12 + length;
        }

        idat.Position = 0;
        using var z = new ZLibStream(idat, CompressionMode.Decompress);
        using var raw = new MemoryStream();
        z.CopyTo(raw);
        var bytes = raw.ToArray();
        var stride = width * bpp;
        Assert.Equal((stride + 1) * height, bytes.Length);
        var rgb = new byte[stride * height];
        for (var y = 0; y < height; y++)
        {
            var filter = bytes[y * (stride + 1)];
            for (var i = 0; i < stride; i++)
            {
                var x = bytes[(y * (stride + 1)) + 1 + i];
                var a = i >= bpp ? rgb[(y * stride) + i - bpp] : 0;
                var b = y > 0 ? rgb[((y - 1) * stride) + i] : 0;
                var c = i >= bpp && y > 0 ? rgb[((y - 1) * stride) + i - bpp] : 0;
                rgb[(y * stride) + i] = (byte)(filter switch
                {
                    0 => x,
                    1 => x + a,
                    2 => x + b,
                    3 => x + ((a + b) / 2),
                    4 => x + Paeth(a, b, c),
                    _ => throw new InvalidDataException("filter " + filter),
                });
            }
        }

        return new PngImage(width, height, rgb, chunks, bpp == 4, bpp == 1);
    }

    private static int Paeth(int a, int b, int c)
    {
        var p = a + b - c;
        var pa = Math.Abs(p - a);
        var pb = Math.Abs(p - b);
        var pc = Math.Abs(p - c);
        return pa <= pb && pa <= pc ? a : pb <= pc ? b : c;
    }

    private static uint Crc(ReadOnlySpan<byte> data)
    {
        var crc = 0xFFFFFFFFu;
        foreach (var d in data)
        {
            crc ^= d;
            for (var k = 0; k < 8; k++)
            {
                crc = (crc & 1) != 0 ? 0xEDB88320u ^ (crc >> 1) : crc >> 1;
            }
        }

        return crc ^ 0xFFFFFFFFu;
    }
}
