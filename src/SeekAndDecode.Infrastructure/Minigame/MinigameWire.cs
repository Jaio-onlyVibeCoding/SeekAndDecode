using SeekAndDecode.Core.Minigame;

namespace SeekAndDecode.Infrastructure.Minigame;

/// <summary>Messages over the named pipe between the app and the minigame process: a 4-byte length, then the JSON (spec/90).</summary>
public static class MinigameWire
{
    /// <summary>The next message; null when the other side closed the pipe. A broken message throws <see cref="InvalidDataException"/>.</summary>
    public static async Task<MinigameMessage?> ReadAsync(Stream stream, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(stream);
        var header = new byte[4];
        if (!await FillAsync(stream, header, cancellation).ConfigureAwait(false))
        {
            return null;
        }

        var length = MinigameProtocol.BodyLength(header);
        if (length < 0)
        {
            throw new InvalidDataException("Minigame message with a bad length.");
        }

        var body = new byte[length];
        if (!await FillAsync(stream, body, cancellation).ConfigureAwait(false))
        {
            return null;
        }

        return MinigameProtocol.Decode(body) ?? throw new InvalidDataException("Minigame message that is not valid JSON.");
    }

    public static async Task WriteAsync(Stream stream, MinigameMessage message, CancellationToken cancellation)
    {
        ArgumentNullException.ThrowIfNull(stream);
        await stream.WriteAsync(MinigameProtocol.Encode(message), cancellation).ConfigureAwait(false);
        await stream.FlushAsync(cancellation).ConfigureAwait(false);
    }

    private static async Task<bool> FillAsync(Stream stream, byte[] buffer, CancellationToken cancellation)
    {
        var read = 0;
        while (read < buffer.Length)
        {
            var count = await stream.ReadAsync(buffer.AsMemory(read), cancellation).ConfigureAwait(false);
            if (count == 0)
            {
                return false;
            }

            read += count;
        }

        return true;
    }
}
