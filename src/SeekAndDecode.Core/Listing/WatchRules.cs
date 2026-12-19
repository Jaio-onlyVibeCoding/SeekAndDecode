using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Listing;

/// <summary>Which files a watched folder covers, and which folders can be added (spec/30 "Watch folders", decision R1-7b).</summary>
public static class WatchRules
{
    /// <summary>The file is inside the folder: directly, or in a subfolder when the folder watches its subfolders.</summary>
    public static bool Covers(WatchedFolder folder, string filePath)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(filePath);
        var folderKey = PathKey.Normalize(folder.Path);
        var key = PathKey.Normalize(filePath);
        if (PathKey.Comparer.Equals(folderKey, key) || !MediaList.IsSameOrAncestor(folderKey, key))
        {
            return false;
        }

        if (folder.Subfolders)
        {
            return true;
        }

        var parent = key[..key.LastIndexOf('\\')];
        return PathKey.Comparer.Equals(folderKey.TrimEnd('\\'), parent.TrimEnd('\\'));
    }

    /// <summary>The first folder that covers the file, or null.</summary>
    public static WatchedFolder? Owner(IEnumerable<WatchedFolder> folders, string filePath)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return folders.FirstOrDefault(f => Covers(f, filePath));
    }

    /// <summary>Why the folder cannot be watched next to <paramref name="existing"/>, or null when it can.</summary>
    public static string? AddConflict(IEnumerable<WatchedFolder> existing, string path)
    {
        ArgumentNullException.ThrowIfNull(existing);
        ArgumentNullException.ThrowIfNull(path);
        var key = PathKey.Normalize(path);
        foreach (var folder in existing)
        {
            var other = PathKey.Normalize(folder.Path);
            if (PathKey.Comparer.Equals(other, key))
            {
                return $"{folder.Path} is already watched.";
            }

            if (MediaList.IsSameOrAncestor(other, key))
            {
                return $"{path} is inside the watched folder {folder.Path}.";
            }

            if (MediaList.IsSameOrAncestor(key, other))
            {
                return $"{path} contains the watched folder {folder.Path}: remove that one first.";
            }
        }

        return null;
    }

    /// <summary>The lowest ID from 1 not in <paramref name="taken"/> (decision R2-6).</summary>
    public static int NextId(IEnumerable<int> taken)
    {
        ArgumentNullException.ThrowIfNull(taken);
        var set = taken as ISet<int> ?? new HashSet<int>(taken);
        var id = 1;
        while (set.Contains(id))
        {
            id++;
        }

        return id;
    }

    /// <summary>"WF1": the short name of a watched folder in buttons and titles.</summary>
    public static string Tag(int id) => "WF" + id.ToString(System.Globalization.CultureInfo.InvariantCulture);

    /// <summary>The name shown in messages: the last part of the path (the share name for <c>\\server\share</c>), the whole path for a drive.</summary>
    public static string DisplayName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var key = PathKey.Normalize(path);
        if (MediaList.LastSegment(key) is { } name)
        {
            return name;
        }

        var parts = key.TrimEnd('\\').Split('\\', StringSplitOptions.RemoveEmptyEntries);
        return key.StartsWith(@"\\", StringComparison.Ordinal) && parts.Length == 2 ? parts[1] : path;
    }
}

/// <summary>
/// The watched folders as one immutable array, replaced whole: read from any thread (the analysis picks the watch cache with it),
/// written on the UI thread.
/// </summary>
public sealed class WatchCoverage
{
    private WatchedFolder[] _folders = [];

    public IReadOnlyList<WatchedFolder> Folders => Volatile.Read(ref _folders);

    public void Set(IEnumerable<WatchedFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        Volatile.Write(ref _folders, [.. folders]);
    }

    /// <summary>The file is in a watched folder.</summary>
    public bool Covers(string filePath) => WatchRules.Owner(Volatile.Read(ref _folders), filePath) is not null;

    public WatchedFolder? Owner(string filePath) => WatchRules.Owner(Volatile.Read(ref _folders), filePath);
}
