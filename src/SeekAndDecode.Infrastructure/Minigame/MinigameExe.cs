using System.ComponentModel;
using System.Runtime.InteropServices;

namespace SeekAndDecode.Infrastructure.Minigame;

/// <summary>
/// The exe the minigame runs from (spec/90): a process takes the name of its file, so the game runs from a hard link (or, on another drive,
/// a copy) of the app exe named <see cref="FileName"/> in the app data folder, and Task Manager shows it as the minigame. The link is made
/// again only when the app exe changed. On any problem the app exe itself is used: the game must start anyway.
/// </summary>
public static partial class MinigameExe
{
    public const string FileName = "SeekAndDecode-Minigame.exe";

    /// <summary>The path to start; <paramref name="exePath"/> when the named one cannot be made.</summary>
    public static string Prepare(string exePath, string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(exePath);
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        try
        {
            var source = new FileInfo(exePath);
            var target = new FileInfo(Path.Combine(folder, FileName));
            if (!source.Exists || File.Exists(Path.ChangeExtension(source.FullName, ".dll")))
            {
                return exePath; // a build with its dll beside it (debug, tests) cannot run from another folder
            }

            if (target.Exists && target.Length == source.Length && target.LastWriteTimeUtc == source.LastWriteTimeUtc)
            {
                return target.FullName; // the same exe: a hard link shares the file, a copy got its time
            }

            Directory.CreateDirectory(folder);
            if (target.Exists)
            {
                target.Delete(); // fails while an older game still runs from it: then the app exe is used
            }

            if (!CreateHardLink(target.FullName, source.FullName, IntPtr.Zero))
            {
                var temp = target.FullName + ".partial";
                File.Copy(source.FullName, temp, overwrite: true);
                File.SetLastWriteTimeUtc(temp, source.LastWriteTimeUtc);
                File.Move(temp, target.FullName, overwrite: true);
            }

            return target.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or Win32Exception or NotSupportedException)
        {
            return exePath;
        }
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateHardLinkW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CreateHardLink(string newFile, string existingFile, IntPtr securityAttributes);
}
