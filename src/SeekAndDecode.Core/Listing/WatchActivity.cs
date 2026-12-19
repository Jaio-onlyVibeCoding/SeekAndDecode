using System.Globalization;
using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Listing;

/// <summary>
/// New and gone files of the watched folders since the message was last closed (decision R1-7): one line for the message bar,
/// the files for its Details, in columns (decision R3-1). Pure.
/// </summary>
public sealed class WatchActivity
{
    public const int MaxDetails = 500;

    private readonly List<(string Folder, int New, int Gone)> _folders = [];
    private readonly LinkedList<FileDetailRow> _details = new();

    public bool IsEmpty => _folders.Count == 0;

    public int NewCount => _folders.Sum(f => f.New);

    public int GoneCount => _folders.Sum(f => f.Gone);

    /// <summary>Newest first, at most <see cref="MaxDetails"/>.</summary>
    public IReadOnlyList<FileDetailRow> Details => [.. _details];

    /// <summary>A reading of <paramref name="folderPath"/> added and removed these files. Nothing to record leaves the message as it is.</summary>
    public void Record(string folderPath, IReadOnlyCollection<string> added, IReadOnlyCollection<string> gone, DateTime localTime)
    {
        ArgumentNullException.ThrowIfNull(folderPath);
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(gone);
        if (added.Count == 0 && gone.Count == 0)
        {
            return;
        }

        var index = _folders.FindIndex(f => PathKey.AreEqual(f.Folder, folderPath));
        if (index < 0)
        {
            _folders.Add((folderPath, added.Count, gone.Count));
        }
        else
        {
            var (folder, n, g) = _folders[index];
            _folders[index] = (folder, n + added.Count, g + gone.Count);
        }

        var time = localTime.ToString("HH:mm:ss", CultureInfo.InvariantCulture);
        foreach (var path in gone)
        {
            AddDetail(FileDetailRow.ForPath(time, "gone", path));
        }

        foreach (var path in added)
        {
            AddDetail(FileDetailRow.ForPath(time, "new", path));
        }
    }

    /// <summary>"Watched folders: Delivery 12 new, 3 gone; Out 2 new". Empty when there is nothing.</summary>
    public string Text => IsEmpty
        ? ""
        : "Watched folders: " + string.Join("; ", _folders.Select(f =>
            WatchRules.DisplayName(f.Folder) + " " + string.Join(", ", new[]
            {
                f.New > 0 ? $"{f.New.ToString("N0", CultureInfo.InvariantCulture)} new" : null,
                f.Gone > 0 ? $"{f.Gone.ToString("N0", CultureInfo.InvariantCulture)} gone" : null,
            }.OfType<string>())));

    /// <summary>Gone files make the message a warning; only new files keep it informative.</summary>
    public bool HasGone => GoneCount > 0;

    public void Clear()
    {
        _folders.Clear();
        _details.Clear();
    }

    private void AddDetail(FileDetailRow line)
    {
        _details.AddFirst(line);
        while (_details.Count > MaxDetails)
        {
            _details.RemoveLast();
        }
    }

    /// <summary>The text of the Windows notification for new files of one folder: "12 new files in Delivery".</summary>
    public static string NotificationText(string folderPath, int newFiles) =>
        $"{(newFiles == 1 ? "1 new file" : $"{newFiles.ToString("N0", CultureInfo.InvariantCulture)} new files")} in {WatchRules.DisplayName(folderPath)}";
}

/// <summary>At most one Windows notification per folder every <see cref="Interval"/>, none while the app is the active window (decision R1-7b). Pure.</summary>
public sealed class WatchNotificationGate
{
    public static readonly TimeSpan Interval = TimeSpan.FromSeconds(10);

    private readonly Dictionary<string, DateTime> _last = new(PathKey.Comparer);

    public bool ShouldNotify(string folderPath, DateTime nowUtc, bool appIsActive)
    {
        ArgumentNullException.ThrowIfNull(folderPath);
        if (appIsActive)
        {
            return false;
        }

        var key = PathKey.Normalize(folderPath);
        if (_last.TryGetValue(key, out var last) && nowUtc - last < Interval)
        {
            return false;
        }

        _last[key] = nowUtc;
        return true;
    }
}

/// <summary>How a watched folder is kept up to date.</summary>
public enum WatchMode
{
    /// <summary>Windows change events (local disks).</summary>
    Live,

    /// <summary>Windows change events plus a safety reading every <see cref="WatchSchedule.SafetyInterval"/> (network folders, decision R2-1).</summary>
    Network,
}

/// <summary>
/// When a watched folder is read again (decisions R1-7b, R2-1): a burst of change events is read after <see cref="Quiet"/> without events, at most
/// <see cref="MaxDelay"/> after the first; an error of the change events at once; a network folder also every <see cref="SafetyInterval"/>;
/// a folder not reachable every <see cref="RetryInterval"/>. Pure: the caller passes the time.
/// </summary>
public sealed class WatchSchedule
{
    public static readonly TimeSpan Quiet = TimeSpan.FromSeconds(2);
    public static readonly TimeSpan MaxDelay = TimeSpan.FromSeconds(10);
    public static readonly TimeSpan SafetyInterval = TimeSpan.FromSeconds(60);
    public static readonly TimeSpan RetryInterval = TimeSpan.FromSeconds(60);

    private DateTime? _firstChange;
    private DateTime _lastChange;
    private DateTime _lastRead;
    private bool _unreachable;
    private bool _errored;

    /// <summary>A change event arrived.</summary>
    public void Changed(DateTime now)
    {
        _firstChange ??= now;
        _lastChange = now;
    }

    /// <summary>The change events reported an error (buffer overflow, network connection lost): read at once.</summary>
    public void Errored() => _errored = true;

    /// <summary>A reading ended; <paramref name="reachable"/> false when the folder could not be read.</summary>
    public void Read(DateTime now, bool reachable)
    {
        _lastRead = now;
        _unreachable = !reachable;
    }

    /// <summary>A reading starts now: changes until here are covered by it.</summary>
    public void Started()
    {
        _firstChange = null;
        _errored = false;
    }

    public bool IsDue(DateTime now, WatchMode mode, bool watching)
    {
        if (!watching)
        {
            return false;
        }

        if (_unreachable)
        {
            return now - _lastRead >= RetryInterval;
        }

        if (_errored)
        {
            return true;
        }

        if (_firstChange is { } first && (now - _lastChange >= Quiet || now - first >= MaxDelay))
        {
            return true;
        }

        return mode == WatchMode.Network && now - _lastRead >= SafetyInterval;
    }
}
