using System.Runtime.InteropServices;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Sound;

/// <summary>Plays the completion sounds (spec/60, spec/10 ISoundPlayer), so tests never make noise.</summary>
public interface ISoundPlayer
{
    /// <summary>Starts the sound and returns at once; never throws.</summary>
    void Play(SoundRequest request);
}

/// <summary>
/// PlaySound from winmm with SND_ASYNC: Windows plays the file on its own thread at the system volume. A custom file that is missing or
/// cannot be played falls back silently to the Windows sound in %WINDIR%\Media; if that is missing too, the system default beep.
/// </summary>
public sealed partial class WindowsSoundPlayer(IAppLog log) : ISoundPlayer
{
    private const uint SndAsync = 0x0001;
    private const uint SndNoDefault = 0x0002;
    private const uint SndFileName = 0x00020000;
    private const uint SndAlias = 0x00010000;

    public void Play(SoundRequest request)
    {
        try
        {
            if (request.CustomPath is { } custom && TryPlay(custom))
            {
                return;
            }

            var media = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Media", CompletionSounds.DefaultFile(request.Kind));
            if (TryPlay(media))
            {
                return;
            }

            _ = PlaySound(request.Kind == SoundKind.Error ? "SystemHand" : "SystemAsterisk", IntPtr.Zero, SndAlias | SndAsync);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or DllNotFoundException or EntryPointNotFoundException)
        {
            log.Warn("The completion sound could not be played", ex);
        }
    }

    private static bool TryPlay(string path) =>
        File.Exists(path) && PlaySound(path, IntPtr.Zero, SndFileName | SndAsync | SndNoDefault);

    [LibraryImport("winmm.dll", EntryPoint = "PlaySoundW", StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool PlaySound(string sound, IntPtr module, uint flags);
}
