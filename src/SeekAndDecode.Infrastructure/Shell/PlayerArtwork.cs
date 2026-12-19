using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Shell;

/// <summary>
/// The picture the bundled mpv shows for a file with no picture of its own (spec/50, user 2026-12-07): drawn by scripts/make-audio-icon.ps1, embedded in this
/// assembly and written once to the data folder of the app, as mpv can only read a file. Written in the background, never on the UI thread.
/// </summary>
public static class PlayerArtwork
{
    public const string ResourceName = "SeekAndDecode.PlayerAudio.png";

    public const string FileName = "audio.png";

    /// <summary>The embedded picture.</summary>
    public static byte[] Picture()
    {
        using var stream = typeof(PlayerArtwork).Assembly.GetManifestResourceStream(ResourceName)
            ?? throw new InvalidOperationException($"The resource {ResourceName} is missing from this build.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    /// <summary>
    /// The path of the picture in <paramref name="folder"/>, written there unless the same bytes are already there; null when it cannot be written
    /// (the player then shows black as before). Another instance writing it at the same time is fine: each writes a temporary file and moves it in.
    /// </summary>
    public static string? Ensure(string folder, IAppLog? log)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        var target = Path.Combine(folder, FileName);
        try
        {
            var picture = Picture();
            if (SameBytes(target, picture))
            {
                return target;
            }

            Directory.CreateDirectory(folder);
            var temporary = Path.Combine(folder, $"~{Guid.NewGuid():N}.tmp");
            try
            {
                File.WriteAllBytes(temporary, picture);
                File.Move(temporary, target, overwrite: true);
            }
            catch (IOException) when (SameBytes(target, picture))
            {
                // Another instance moved the same picture in first, or holds it open while mpv reads it
            }
            finally
            {
                File.Delete(temporary);
            }

            return target;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            log?.Warn($"The picture of the player for audio files could not be written to {folder}: {ex.Message}");
            return null;
        }
    }

    private static bool SameBytes(string path, byte[] picture)
    {
        try
        {
            return File.Exists(path) && new FileInfo(path).Length == picture.Length && File.ReadAllBytes(path).AsSpan().SequenceEqual(picture);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }
}
