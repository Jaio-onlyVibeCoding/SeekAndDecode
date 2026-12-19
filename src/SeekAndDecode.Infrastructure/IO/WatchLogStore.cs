using System.Text;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>Where the history of the watched folders is kept between sessions (decision R2-5).</summary>
public interface IWatchLogStore
{
    /// <summary>The saved histories; empty when there is no file or it cannot be read.</summary>
    IReadOnlyList<WatchLogFolder> Load();

    /// <summary>Replaces the saved histories. Any thread; a failure is logged, never thrown.</summary>
    void Save(IReadOnlyList<WatchLogFolder> folders);
}

/// <summary><c>watch-log.json</c>: written to a temporary file first and then moved over the old one, so a crash never leaves half a file.</summary>
public sealed class WatchLogStore(string path, IAppLog log) : IWatchLogStore
{
    private readonly Lock _gate = new();

    public IReadOnlyList<WatchLogFolder> Load()
    {
        try
        {
            return File.Exists(path) ? WatchLogCodec.Decode(File.ReadAllText(path, Encoding.UTF8)) : [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            log.Warn($"The history of the watched folders could not be read: {ex.Message}");
            return [];
        }
    }

    public void Save(IReadOnlyList<WatchLogFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        var json = WatchLogCodec.Encode(folders);
        var temp = path + ".tmp";
        lock (_gate)
        {
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                File.WriteAllText(temp, json, new UTF8Encoding(false));
                File.Move(temp, path, overwrite: true);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                log.Warn($"The history of the watched folders could not be saved: {ex.Message}");
            }
        }
    }
}
