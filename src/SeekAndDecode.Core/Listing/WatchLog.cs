using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Listing;

/// <summary>What happened to a file of a watched folder (spec/30 "Watch folders", decision R2-5).</summary>
public enum WatchLogKind
{
    Added,
    Gone,
    Changed,
}

/// <summary>One event of the history of a watched folder; <see cref="Time"/> is local time.</summary>
public sealed record WatchLogEntry(DateTime Time, string Path, WatchLogKind Kind)
{
    /// <summary>The row of the history table: "2026-11-15 14:03:22", the name, its folder, "Added".</summary>
    public FileDetailRow ToRow() =>
        FileDetailRow.ForPath(Time.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture), Kind.ToString(), Path);
}

/// <summary>The saved history of one folder: its ID and path (a history whose folder is gone or has another path is dropped), newest first.</summary>
public sealed record WatchLogFolder(int Id, string Path, IReadOnlyList<WatchLogEntry> Entries);

/// <summary>
/// The history of every watched folder (decision R2-5): Added, Gone and Changed files, the last <see cref="MaxEntries"/> per folder, newest first,
/// kept between sessions. Pure and used on one thread; <see cref="Snapshot"/> hands an immutable copy to the code that saves it.
/// </summary>
public sealed class WatchLog
{
    public const int MaxEntries = 1000;

    private readonly Dictionary<int, (string Path, LinkedList<WatchLogEntry> Entries)> _folders = [];

    /// <summary>Raised after every change, so the history can be saved.</summary>
    public event EventHandler? Changed;

    /// <summary>A reading found these files added, gone and changed. The newest event ends up first; nothing to record changes nothing.</summary>
    public void Record(int id, string folderPath, IReadOnlyCollection<string> added, IReadOnlyCollection<string> gone, IReadOnlyCollection<string> changed, DateTime localTime)
    {
        ArgumentNullException.ThrowIfNull(folderPath);
        ArgumentNullException.ThrowIfNull(added);
        ArgumentNullException.ThrowIfNull(gone);
        ArgumentNullException.ThrowIfNull(changed);
        if (added.Count + gone.Count + changed.Count == 0)
        {
            return;
        }

        var list = ListOf(id, folderPath);
        foreach (var (paths, kind) in new[] { (gone, WatchLogKind.Gone), (changed, WatchLogKind.Changed), (added, WatchLogKind.Added) })
        {
            foreach (var path in paths)
            {
                list.AddFirst(new WatchLogEntry(localTime, path, kind));
            }
        }

        while (list.Count > MaxEntries)
        {
            list.RemoveLast();
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The history of the folder, newest first (empty when it has none).</summary>
    public IReadOnlyList<WatchLogEntry> Entries(int id) => _folders.TryGetValue(id, out var folder) ? [.. folder.Entries] : [];

    public int Count(int id) => _folders.TryGetValue(id, out var folder) ? folder.Entries.Count : 0;

    /// <summary>Clear in the history window.</summary>
    public void Clear(int id)
    {
        if (_folders.TryGetValue(id, out var folder) && folder.Entries.Count > 0)
        {
            folder.Entries.Clear();
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>The folder is no longer watched: its history goes with it (a new folder that gets its ID starts empty).</summary>
    public void Remove(int id)
    {
        if (_folders.Remove(id))
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
    }

    /// <summary>
    /// Takes the saved histories that belong to <paramref name="folders"/> (same ID and path); the others are dropped. Events recorded before
    /// the saved file was read stay in front of the saved ones.
    /// </summary>
    public void Load(IEnumerable<WatchLogFolder> saved, IEnumerable<(int Id, string Path)> folders)
    {
        ArgumentNullException.ThrowIfNull(saved);
        ArgumentNullException.ThrowIfNull(folders);
        var current = folders.ToDictionary(f => f.Id, f => f.Path);
        var loaded = new HashSet<int>();
        foreach (var folder in saved)
        {
            if (folder?.Entries is null || !current.TryGetValue(folder.Id, out var path) || !PathKey.AreEqual(path, folder.Path) || !loaded.Add(folder.Id))
            {
                continue;
            }

            var recent = _folders.TryGetValue(folder.Id, out var mine) && PathKey.AreEqual(mine.Path, path) ? mine.Entries : [];
            var entries = new LinkedList<WatchLogEntry>(recent.Concat(folder.Entries
                .Where(e => e is not null && !string.IsNullOrEmpty(e.Path) && Enum.IsDefined(e.Kind))
                .OrderByDescending(e => e.Time))
                .Take(MaxEntries));
            _folders[folder.Id] = (path, entries);
        }
    }

    /// <summary>An immutable copy of every history, for saving.</summary>
    public IReadOnlyList<WatchLogFolder> Snapshot() =>
        [.. _folders.OrderBy(f => f.Key).Select(f => new WatchLogFolder(f.Key, f.Value.Path, [.. f.Value.Entries]))];

    private LinkedList<WatchLogEntry> ListOf(int id, string path)
    {
        if (_folders.TryGetValue(id, out var folder) && PathKey.AreEqual(folder.Path, path))
        {
            return folder.Entries;
        }

        var list = new LinkedList<WatchLogEntry>();
        _folders[id] = (path, list);
        return list;
    }
}

/// <summary>The JSON of <c>watch-log.json</c> (decision R2-5). Pure: a file that cannot be read gives no history, never an exception.</summary>
public static class WatchLogCodec
{
    public const int CurrentVersion = 1;

    public static string Encode(IReadOnlyList<WatchLogFolder> folders)
    {
        ArgumentNullException.ThrowIfNull(folders);
        return JsonSerializer.Serialize(new WatchLogFile(CurrentVersion, folders), WatchLogJsonContext.Default.WatchLogFile);
    }

    /// <summary>The saved histories; empty for a missing, damaged or newer file.</summary>
    public static IReadOnlyList<WatchLogFolder> Decode(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return [];
        }

        try
        {
            var file = JsonSerializer.Deserialize(json, WatchLogJsonContext.Default.WatchLogFile);
            return file is { Version: > 0 and <= CurrentVersion, Folders: { } folders } ? [.. folders.Where(f => f is not null)] : [];
        }
        catch (JsonException)
        {
            return [];
        }
        catch (NotSupportedException)
        {
            return [];
        }
    }
}

internal sealed record WatchLogFile(int Version, IReadOnlyList<WatchLogFolder>? Folders);

[JsonSourceGenerationOptions(PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase, UseStringEnumConverter = true)]
[JsonSerializable(typeof(WatchLogFile))]
internal sealed partial class WatchLogJsonContext : JsonSerializerContext;
