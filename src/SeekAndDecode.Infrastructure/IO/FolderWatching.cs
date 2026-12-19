using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>Windows change events of a folder, local or on the network (spec/30 "Watch folders", decision R2-1). The callbacks run on a background thread.</summary>
public interface IFolderChangeWatcher
{
    /// <summary>
    /// Starts watching; null with <paramref name="problem"/> when Windows refuses (folder gone, too many watchers, a share that does not report changes).
    /// <paramref name="failed"/> is called when the events stop being reliable (buffer overflow, network connection lost): the folder must be read again
    /// and watched again.
    /// </summary>
    IDisposable? Watch(string folder, bool subfolders, Action changed, Action failed, out string? problem);
}

/// <summary>Size, date and whether a file opens for reading: a file still being written usually does not (decision R1-7b).</summary>
public interface IFileStateReader
{
    /// <summary>Stamp null when the file is not there (or cannot be reached).</summary>
    (FileStamp? Stamp, bool OpensForReading) Read(string path);
}

/// <summary><see cref="FileSystemWatcher"/>: any created, deleted, renamed or changed file calls back; an overflowed buffer or a lost connection calls <c>failed</c>.</summary>
public sealed class FileSystemFolderWatcher : IFolderChangeWatcher
{
    /// <summary>64 KB, the most Windows allows for network paths too; a burst beyond it raises Error and the folder is read anyway.</summary>
    private const int BufferSize = 64 * 1024;

    public IDisposable? Watch(string folder, bool subfolders, Action changed, Action failed, out string? problem)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(changed);
        ArgumentNullException.ThrowIfNull(failed);
        FileSystemWatcher? watcher = null;
        try
        {
            watcher = new FileSystemWatcher(folder)
            {
                IncludeSubdirectories = subfolders,
                InternalBufferSize = BufferSize,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.Size | NotifyFilters.LastWrite,
            };
            void OnEvent(object? sender, EventArgs e) => changed();
            watcher.Created += OnEvent;
            watcher.Deleted += OnEvent;
            watcher.Changed += OnEvent;
            watcher.Renamed += OnEvent;
            watcher.Error += (_, _) => failed();
            watcher.EnableRaisingEvents = true;
            problem = null;
            return watcher;
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException or PlatformNotSupportedException or FileNotFoundException)
        {
            watcher?.Dispose();
            problem = ex.Message;
            return null;
        }
    }
}

/// <summary>Reads the file's size and date and tries to open it for reading while letting nobody write (a writer still holding it makes that fail).</summary>
public sealed class PhysicalFileStateReader : IFileStateReader
{
    public (FileStamp? Stamp, bool OpensForReading) Read(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists)
            {
                return (null, false);
            }

            var stamp = new FileStamp(info.Length, info.LastWriteTimeUtc);
            try
            {
                using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.Read | FileShare.Delete, 1, FileOptions.None);
                return (stamp, true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return (stamp, false);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException or System.Security.SecurityException)
        {
            return (null, false);
        }
    }
}
