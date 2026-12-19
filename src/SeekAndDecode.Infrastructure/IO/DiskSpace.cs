using System.Runtime.InteropServices;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>Free space where a job writes (spec/70), behind an interface so tests can fake a full disk.</summary>
public interface IDiskSpace
{
    /// <summary>Bytes free for this user in <paramref name="folder"/> (local or UNC); null when Windows does not say.</summary>
    long? FreeBytes(string folder);
}

public sealed partial class WindowsDiskSpace : IDiskSpace
{
    public long? FreeBytes(string folder)
    {
        ArgumentNullException.ThrowIfNull(folder);
        var path = folder.EndsWith('\\') ? folder : folder + "\\";
        return GetDiskFreeSpaceExW(path, out var available, out _, out _) ? (long)Math.Min(available, long.MaxValue) : null;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "GetDiskFreeSpaceExW", StringMarshalling = StringMarshalling.Utf16, SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GetDiskFreeSpaceExW(string directoryName, out ulong freeBytesAvailable, out ulong totalBytes, out ulong totalFreeBytes);
}
