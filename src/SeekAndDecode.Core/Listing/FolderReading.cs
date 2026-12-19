using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Listing;

/// <summary>Size and date of a file as a folder reading saw them.</summary>
public readonly record struct FileStamp(long Size, DateTime LastWriteUtc);

/// <summary>What changed between two readings of a watched folder.</summary>
public sealed record ReadingDiff(IReadOnlyList<FoundFile> Added, IReadOnlyList<string> Gone, IReadOnlyList<FoundFile> Changed)
{
    public bool IsEmpty => Added.Count == 0 && Gone.Count == 0 && Changed.Count == 0;
}

/// <summary>The files of the last reading of a watched folder (spec/30 "Watch folders"): every new reading is compared with it.</summary>
public sealed class FolderReading
{
    private readonly Dictionary<string, FileStamp> _files = new(PathKey.Comparer);

    public int Count => _files.Count;

    public IEnumerable<string> Paths => _files.Keys;

    public bool Contains(string path) => _files.ContainsKey(path);

    /// <summary>
    /// Takes the new reading and returns the difference with the previous one. A file missing from the reading for which
    /// <paramref name="keepMissing"/> says true (its folder could not be read this time) is kept, not reported as gone.
    /// </summary>
    public ReadingDiff Update(IReadOnlyList<FoundFile> current, Func<string, bool>? keepMissing = null)
    {
        ArgumentNullException.ThrowIfNull(current);
        var added = new List<FoundFile>();
        var changed = new List<FoundFile>();
        var seen = new HashSet<string>(PathKey.Comparer);
        foreach (var file in current)
        {
            if (!seen.Add(file.Path))
            {
                continue;
            }

            var stamp = new FileStamp(file.Size, file.LastWriteUtc);
            if (!_files.TryGetValue(file.Path, out var old))
            {
                added.Add(file);
            }
            else if (old != stamp)
            {
                changed.Add(file);
            }

            _files[file.Path] = stamp;
        }

        var gone = _files.Keys.Where(p => !seen.Contains(p) && keepMissing?.Invoke(p) != true).ToList();
        foreach (var path in gone)
        {
            _files.Remove(path);
        }

        return new ReadingDiff(added, gone, changed);
    }

    /// <summary>A file found stable after a reading: its last size and date, so the next reading does not see it as changed.</summary>
    public void Touch(string path, FileStamp stamp)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (_files.ContainsKey(path))
        {
            _files[path] = stamp;
        }
    }

    /// <summary>Forgets the files that the predicate selects (Subfolders switched off): they are not reported as gone.</summary>
    public IReadOnlyList<string> Drop(Func<string, bool> predicate)
    {
        ArgumentNullException.ThrowIfNull(predicate);
        var dropped = _files.Keys.Where(predicate).ToList();
        foreach (var path in dropped)
        {
            _files.Remove(path);
        }

        return dropped;
    }
}

/// <summary>What a check of a file still being written found.</summary>
public enum SettleResult
{
    /// <summary>Still changing or still open for writing.</summary>
    Waiting,

    /// <summary>Same size and date for the quiet time and it opens for reading: it can be analysed.</summary>
    Stable,

    /// <summary>Not there any more.</summary>
    Gone,
}

/// <summary>
/// New files of watched folders that may still be being copied (decision R1-7b): a file is stable once its size and date stayed the same for
/// <see cref="QuietTime"/> and it opens for reading. Pure: the caller reads the disk and passes the time.
/// </summary>
public sealed class SettleTracker
{
    public static readonly TimeSpan QuietTime = TimeSpan.FromSeconds(2);

    /// <summary>A file that does not change but never opens for reading (held by another program) is taken after this.</summary>
    public static readonly TimeSpan LockedWait = TimeSpan.FromSeconds(60);

    private readonly Dictionary<string, (FileStamp Stamp, DateTime Since)> _files = new(PathKey.Comparer);

    public int Count => _files.Count;

    public IReadOnlyList<string> Paths => [.. _files.Keys];

    public bool IsTracked(string path) => _files.ContainsKey(path);

    public void Track(string path, FileStamp stamp, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(path);
        _files[path] = (stamp, now);
    }

    public void Forget(string path) => _files.Remove(path);

    /// <summary>A new look at the file: <paramref name="stamp"/> null when it is gone.</summary>
    public SettleResult Observe(string path, FileStamp? stamp, bool opensForReading, DateTime now)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!_files.TryGetValue(path, out var known))
        {
            return SettleResult.Gone;
        }

        if (stamp is not { } current)
        {
            _files.Remove(path);
            return SettleResult.Gone;
        }

        if (current != known.Stamp)
        {
            _files[path] = (current, now);
            return SettleResult.Waiting;
        }

        // A file kept open by another program but not changing any more is analysed after a minute anyway
        if (now - known.Since < QuietTime || (!opensForReading && now - known.Since < LockedWait))
        {
            return SettleResult.Waiting;
        }

        _files.Remove(path);
        return SettleResult.Stable;
    }
}
