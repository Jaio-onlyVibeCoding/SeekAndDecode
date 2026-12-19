using System.Globalization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Cutter;

/// <summary>
/// The Cutter's sound while an arrow key is held (decision M5f-9): ffmpeg decodes 16-bit stereo PCM from the cursor; forwards it streams,
/// backwards it decodes short chunks before the cursor and plays each one reversed. Pure: arguments and sample math only.
/// </summary>
public static class ScrubCommand
{
    public const int SampleRate = 48_000;
    public const int Channels = 2;

    /// <summary>Bytes of one sample frame (16-bit, two channels).</summary>
    public const int BytesPerFrame = 4;

    /// <summary>Seconds of one chunk played backwards: short enough to start at once, long enough to be heard as sound.</summary>
    public const double ReverseChunkSeconds = 0.5;

    /// <summary>
    /// Decodes <paramref name="track"/> from <paramref name="fromSeconds"/> (seconds ffmpeg counts from: the container start), to the end or
    /// for <paramref name="lengthSeconds"/>.
    /// </summary>
    public static IReadOnlyList<string> Arguments(string path, int track, double fromSeconds, double? lengthSeconds = null)
    {
        ArgumentNullException.ThrowIfNull(path);
        var args = new List<string> { "-hide_banner", "-nostdin", "-v", "error" };
        if (fromSeconds > 0)
        {
            args.AddRange(["-ss", Seconds(fromSeconds)]);
        }

        args.AddRange(FfmpegInput.LiteralOptions(path));
        args.AddRange(["-i", CommandParts.FilePrefix + path]);
        if (lengthSeconds is { } length)
        {
            args.AddRange(["-t", Seconds(Math.Max(0.001, length))]);
        }

        args.AddRange(["-map", string.Create(CultureInfo.InvariantCulture, $"0:a:{Math.Max(0, track)}"), "-vn",
            "-ac", Channels.ToString(CultureInfo.InvariantCulture), "-ar", SampleRate.ToString(CultureInfo.InvariantCulture),
            "-f", "s16le", "-c:a", "pcm_s16le", "pipe:1"]);
        return args;
    }

    /// <summary>The chunk played backwards before <paramref name="endSeconds"/>; null at the start of the file.</summary>
    public static (double From, double Length)? ChunkBefore(double endSeconds)
    {
        if (endSeconds <= 1e-6)
        {
            return null;
        }

        var from = Math.Max(0, endSeconds - ReverseChunkSeconds);
        return (from, endSeconds - from);
    }

    /// <summary>Reverses the order of the sample frames (the channels of a frame stay as they are). A torn frame at the end is dropped.</summary>
    public static int Reverse(Span<byte> pcm)
    {
        var frames = pcm.Length / BytesPerFrame;
        Span<byte> swap = stackalloc byte[BytesPerFrame];
        for (int a = 0, b = frames - 1; a < b; a++, b--)
        {
            var left = pcm.Slice(a * BytesPerFrame, BytesPerFrame);
            var right = pcm.Slice(b * BytesPerFrame, BytesPerFrame);
            left.CopyTo(swap);
            right.CopyTo(left);
            swap.CopyTo(right);
        }

        return frames * BytesPerFrame;
    }

    /// <summary>Seconds of sound in this many bytes.</summary>
    public static double SecondsOf(long bytes) => (double)(bytes / BytesPerFrame) / SampleRate;

    private static string Seconds(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);
}
