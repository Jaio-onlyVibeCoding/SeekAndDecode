using System.Buffers.Binary;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SeekAndDecode.Core.Minigame;

/// <summary>
/// The only way the app and the minigame talk (spec/90): small serializable messages, so the game can live in a child process
/// (decision M6-8) without the app knowing how it is drawn. App to game: Start, Pause, Resume, Click, Key, Shutdown (and Hang, used by
/// the tests), Resize. Game to app: Heartbeat every second, Frame when the picture changed, Save when the game state changed.
/// The game draws at the real size of the panel in device pixels (decision M6-10): Start and Resize give it, Frame says which size it drew.
/// </summary>
public sealed record MinigameMessage
{
    public const string Start = "start";
    public const string Pause = "pause";
    public const string Resume = "resume";
    public const string Click = "click";
    public const string Key = "key";
    public const string Shutdown = "shutdown";
    public const string Hang = "hang";
    public const string Resize = "resize";
    public const string Heartbeat = "heartbeat";
    public const string Frame = "frame";
    public const string Save = "save";

    public string Type { get; init; } = "";

    /// <summary>Click: position on the game picture in device pixels; Frame: which of the two frames (0 or 1).</summary>
    public int X { get; init; }

    /// <summary>Click: position; Frame: number of the frame.</summary>
    public int Y { get; init; }

    /// <summary>Key: the key name; Save and Start: the saved game state as JSON (empty = none).</summary>
    public string? Text { get; init; }

    /// <summary>Start, Resize and Frame: the size of the picture in device pixels.</summary>
    public int Width { get; init; }

    public int Height { get; init; }
}

public static class MinigameProtocol
{
    /// <summary>The largest picture the game draws, in device pixels; a larger panel shows it at the top, centred.</summary>
    public const int MaxWidth = 2048;

    public const int MaxHeight = 2400;

    /// <summary>The room of each of the two frames in the shared memory (BGRA).</summary>
    public const int FrameBytes = MaxWidth * MaxHeight * 4;

    /// <summary>A picture size the game accepts: at least 16 pixels, at most the maximum.</summary>
    public static (int Width, int Height) Clamp(int width, int height) =>
        (Math.Clamp(width, 16, MaxWidth), Math.Clamp(height, 16, MaxHeight));

    /// <summary>Larger messages are refused: a broken game cannot make the app allocate without limit.</summary>
    public const int MaxMessageBytes = 64 * 1024;

    public static byte[] Encode(MinigameMessage message)
    {
        var body = JsonSerializer.SerializeToUtf8Bytes(message, MinigameJsonContext.Default.MinigameMessage);
        var bytes = new byte[4 + body.Length];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, body.Length);
        body.CopyTo(bytes, 4);
        return bytes;
    }

    /// <summary>Length of the body announced by a 4-byte header; -1 when it is not acceptable.</summary>
    public static int BodyLength(ReadOnlySpan<byte> header)
    {
        var length = BinaryPrimitives.ReadInt32LittleEndian(header);
        return length is > 0 and <= MaxMessageBytes ? length : -1;
    }

    public static MinigameMessage? Decode(ReadOnlySpan<byte> body)
    {
        try
        {
            return JsonSerializer.Deserialize(body, MinigameJsonContext.Default.MinigameMessage);
        }
        catch (JsonException)
        {
            return null;
        }
    }

}

[JsonSourceGenerationOptions(DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull)]
[JsonSerializable(typeof(MinigameMessage))]
internal sealed partial class MinigameJsonContext : JsonSerializerContext;
