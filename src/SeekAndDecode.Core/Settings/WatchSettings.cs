using System.Text.Json.Serialization;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Core.Settings;

/// <summary>A watched folder (spec/30 "Watch folders"): its files are in the list and follow the folder by themselves.</summary>
public sealed record WatchedFolder
{
    /// <summary>The folder's number (WF1, WF2...; decision R2-6): the lowest free one from 1. 0 = not given yet (an older settings file).</summary>
    public int Id { get; init; }

    public string Path { get; init; } = "";

    /// <summary>The files of the subfolders are watched too.</summary>
    public bool Subfolders { get; init; }

    /// <summary>New files give a Windows notification (decision R1-7).</summary>
    public bool Notify { get; init; }

    /// <summary>The "Watching" box is off: read again only with Refresh. Saved as "stopped" so that a missing key means watching.</summary>
    public bool Stopped { get; init; }

    [JsonIgnore]
    public bool Watching => !Stopped;
}

/// <summary>Watch folders (spec/30, decisions R1-4, R1-7).</summary>
public sealed record WatchSettings
{
    /// <summary>Most watched folders kept.</summary>
    public const int MaxFolders = 50;

    public EquatableArray<WatchedFolder> Folders { get; init; }

    /// <summary>
    /// Settings > Storage "Keep the analysis of watched folders between sessions" is off. Saved as "forget" so that a missing key means
    /// keep, the default (the generated reader gives a missing key its type default).
    /// </summary>
    public bool ForgetAnalysis { get; init; }

    [JsonIgnore]
    public bool KeepAnalysis => !ForgetAnalysis;

    /// <summary>
    /// Paths trimmed; empty, repeated and nested folders dropped (the first one stays); at most <see cref="MaxFolders"/>. A folder without an ID,
    /// or with one already taken, gets the lowest free one (folders saved before IDs existed get 1, 2, 3... in their order).
    /// </summary>
    public WatchSettings Normalized()
    {
        var kept = new List<WatchedFolder>();
        foreach (var folder in Folders)
        {
            var path = (folder?.Path ?? "").Trim();
            if (path.Length == 0 || kept.Count >= MaxFolders || WatchRules.AddConflict(kept, path) is not null)
            {
                continue;
            }

            kept.Add(folder! with { Path = path });
        }

        var taken = new HashSet<int>();
        var needId = new List<int>();
        for (var i = 0; i < kept.Count; i++)
        {
            if (kept[i].Id <= 0 || !taken.Add(kept[i].Id))
            {
                needId.Add(i);
            }
        }

        foreach (var i in needId)
        {
            var id = WatchRules.NextId(taken);
            taken.Add(id);
            kept[i] = kept[i] with { Id = id };
        }

        return this with { Folders = new EquatableArray<WatchedFolder>(kept) };
    }

    /// <summary>The folder with this path (case-insensitive, normalised), or null.</summary>
    public WatchedFolder? Find(string path) => Folders.FirstOrDefault(f => PathKey.AreEqual(f.Path, path));
}
