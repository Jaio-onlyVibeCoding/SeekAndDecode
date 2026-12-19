using System.Buffers.Binary;
using System.IO.Compression;
using System.Text;

namespace SeekAndDecode.Core.Pixelmap;

/// <summary>The pixel format of a PNG written by <see cref="PngStreamWriter"/>, always 8 bits per channel.</summary>
public enum PngPixelFormat
{
    Rgb,
    Rgba,
    Grey,
}

/// <summary>
/// A small streaming PNG writer (spec/55): 8-bit RGB, RGBA for a transparent background or greyscale for the blend masks (spec/56), rows written one after another, compressed as they arrive
/// (System.IO.Compression.ZLibStream, no new dependency), so memory stays bounded whatever the image size.
/// Each row uses filter "Up" (the first one "None"): test patterns repeat from row to row, so this compresses them well.
/// The target stream is not closed.
/// </summary>
public sealed class PngStreamWriter : IDisposable
{
    private static readonly byte[] Signature = [0x89, (byte)'P', (byte)'N', (byte)'G', 0x0D, 0x0A, 0x1A, 0x0A];

    private readonly Stream _output;
    private readonly int _width;
    private readonly int _height;
    private readonly int _bytesPerPixel;
    private readonly IdatStream _idat;
    private readonly ZLibStream _zlib;
    private byte[] _previous;
    private byte[] _current;
    private int _rowsWritten;
    private bool _finished;
    private bool _disposed;

    public PngStreamWriter(Stream output, int width, int height, CompressionLevel level = CompressionLevel.Fastest, bool alpha = false)
        : this(output, width, height, alpha ? PngPixelFormat.Rgba : PngPixelFormat.Rgb, level)
    {
    }

    public PngStreamWriter(Stream output, int width, int height, PngPixelFormat format, CompressionLevel level = CompressionLevel.Fastest)
    {
        _output = output ?? throw new ArgumentNullException(nameof(output));
        if (width <= 0 || height <= 0)
        {
            throw new ArgumentOutOfRangeException(nameof(width), "The image must be at least 1 x 1.");
        }

        _width = width;
        _height = height;
        _bytesPerPixel = format switch { PngPixelFormat.Rgba => 4, PngPixelFormat.Grey => 1, _ => 3 };
        _previous = new byte[(width * _bytesPerPixel) + 1];
        _current = new byte[(width * _bytesPerPixel) + 1];

        _output.Write(Signature);
        Span<byte> ihdr = stackalloc byte[13];
        BinaryPrimitives.WriteInt32BigEndian(ihdr, width);
        BinaryPrimitives.WriteInt32BigEndian(ihdr[4..], height);
        ihdr[8] = 8; // bit depth
        ihdr[9] = (byte)(format switch { PngPixelFormat.Rgba => 6, PngPixelFormat.Grey => 0, _ => 2 }); // colour type
        ihdr[10] = 0; // compression
        ihdr[11] = 0; // filter method
        ihdr[12] = 0; // no interlace
        WriteChunk(_output, "IHDR", ihdr);

        _idat = new IdatStream(_output);
        _zlib = new ZLibStream(_idat, level, leaveOpen: true);
    }

    public int RowsWritten => _rowsWritten;

    /// <summary>Writes rows of RGBA words (R in the lowest byte, as <see cref="PatternRasterizer"/> makes them); alpha is written only for an RGBA image,
    /// and a greyscale image takes the red byte.</summary>
    public void WriteRows(ReadOnlySpan<uint> rgba, int rows)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished || _rowsWritten + rows > _height)
        {
            throw new InvalidOperationException("More rows than the image height.");
        }

        if (rgba.Length < rows * _width)
        {
            throw new ArgumentException("Not enough pixels for the rows.", nameof(rgba));
        }

        for (var r = 0; r < rows; r++)
        {
            var row = rgba.Slice(r * _width, _width);
            var cur = _current;
            for (var x = 0; x < _width; x++)
            {
                var p = row[x];
                var i = 1 + (x * _bytesPerPixel);
                cur[i] = (byte)p;
                if (_bytesPerPixel == 1)
                {
                    continue;
                }

                cur[i + 1] = (byte)(p >> 8);
                cur[i + 2] = (byte)(p >> 16);
                if (_bytesPerPixel == 4)
                {
                    cur[i + 3] = (byte)(p >> 24);
                }
            }

            if (_rowsWritten == 0)
            {
                cur[0] = 0;
                _zlib.Write(cur);
            }
            else
            {
                // Filter Up: each byte minus the byte above it. Written from a copy so the raw row stays for the next one.
                var filtered = _previous; // reused: the previous raw row is no longer needed once subtracted
                filtered[0] = 2;
                for (var i = 1; i < cur.Length; i++)
                {
                    filtered[i] = (byte)(cur[i] - filtered[i]);
                }

                _zlib.Write(filtered);
            }

            (_previous, _current) = (_current, _previous);
            _rowsWritten++;
        }
    }

    /// <summary>Ends the image: every row must have been written.</summary>
    public void Finish()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_finished)
        {
            return;
        }

        if (_rowsWritten != _height)
        {
            throw new InvalidOperationException($"Only {_rowsWritten} of {_height} rows were written.");
        }

        _zlib.Dispose();
        _idat.FlushChunk();
        WriteChunk(_output, "IEND", []);
        _output.Flush();
        _finished = true;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        if (!_finished)
        {
            _zlib.Dispose();
        }
    }

    internal static void WriteChunk(Stream output, string type, ReadOnlySpan<byte> data)
    {
        Span<byte> header = stackalloc byte[8];
        BinaryPrimitives.WriteInt32BigEndian(header, data.Length);
        Encoding.ASCII.GetBytes(type, header[4..]);
        output.Write(header);
        output.Write(data);
        var crc = Crc32.Update(Crc32.Start, header[4..]);
        crc = Crc32.Update(crc, data);
        Span<byte> tail = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(tail, Crc32.Finish(crc));
        output.Write(tail);
    }

    /// <summary>Collects the compressed bytes and writes them as IDAT chunks of up to 256 KB.</summary>
    private sealed class IdatStream(Stream output) : Stream
    {
        private const int ChunkSize = 256 * 1024;
        private readonly byte[] _buffer = new byte[ChunkSize];
        private int _count;

        public override bool CanRead => false;

        public override bool CanSeek => false;

        public override bool CanWrite => true;

        public override long Length => throw new NotSupportedException();

        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

        public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

        public override void Write(ReadOnlySpan<byte> buffer)
        {
            while (!buffer.IsEmpty)
            {
                var n = Math.Min(buffer.Length, ChunkSize - _count);
                buffer[..n].CopyTo(_buffer.AsSpan(_count));
                _count += n;
                buffer = buffer[n..];
                if (_count == ChunkSize)
                {
                    FlushChunk();
                }
            }
        }

        public void FlushChunk()
        {
            if (_count > 0)
            {
                WriteChunk(output, "IDAT", _buffer.AsSpan(0, _count));
                _count = 0;
            }
        }

        public override void Flush()
        {
            // Chunks are written when full or at the end; a flush of the zlib stream must not cut a small chunk each time.
        }

        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();

        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

        public override void SetLength(long value) => throw new NotSupportedException();
    }
}

/// <summary>CRC-32 as PNG uses it (polynomial 0xEDB88320).</summary>
internal static class Crc32
{
    public const uint Start = 0xFFFFFFFFu;

    private static readonly uint[] Table = BuildTable();

    public static uint Update(uint crc, ReadOnlySpan<byte> data)
    {
        foreach (var b in data)
        {
            crc = Table[(crc ^ b) & 0xFF] ^ (crc >> 8);
        }

        return crc;
    }

    public static uint Finish(uint crc) => crc ^ 0xFFFFFFFFu;

    private static uint[] BuildTable()
    {
        var table = new uint[256];
        for (uint n = 0; n < 256; n++)
        {
            var c = n;
            for (var k = 0; k < 8; k++)
            {
                c = (c & 1) != 0 ? 0xEDB88320u ^ (c >> 1) : c >> 1;
            }

            table[n] = c;
        }

        return table;
    }
}
