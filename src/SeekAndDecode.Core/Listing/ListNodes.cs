using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Listing;

public enum MediaKind
{
    Video,
    Image,
    Audio,
}

/// <summary>Where the analysis of a file stands (spec/40).</summary>
public enum MediaProbeState
{
    Pending,
    Done,
    Failed,

    /// <summary>No answer in time: the file may be fine and only slow.</summary>
    TimedOut,

    /// <summary>The analysis of network disks is switched off (Settings > Network shares).</summary>
    NotAnalysed,

    /// <summary>The user stopped the analysis before this file (spec/40): Analyse again reads it.</summary>
    Stopped,
}

/// <summary>The eye of a folder row (spec/30 "Watch folders").</summary>
public enum FolderWatchState
{
    None,
    Watching,
    Stopped,
}

/// <summary>The eye of a folder row, the ID of its watched folder and whether its subfolders are watched too (their grey eye, requests 6).</summary>
public readonly record struct FolderWatchMark(FolderWatchState State, int Id, bool Subfolders = true);

/// <summary>The views of the list (spec/30).</summary>
public enum ListViewMode
{
    /// <summary>The whole folder tree.</summary>
    Tree,

    /// <summary>Only the folders that directly contain files, at the top level.</summary>
    FileFolders,

    /// <summary>Only the files, without any folder.</summary>
    FilesOnly,

    /// <summary>The files without any folder, divided by the groups of Accepted files.</summary>
    ByGroup,

    /// <summary>The files without any folder, the checked ones on top, each part in the column order (decision R5-2).</summary>
    Selected,

    /// <summary>The files of watched folders marked new and not seen yet, without any folder (decision R2-5).</summary>
    WatchUpdates,
}

/// <summary>Three-state check box of a folder: all, none or some of its files checked.</summary>
public enum CheckState
{
    Unchecked,
    Checked,
    Mixed,
}

/// <summary>A node of the list tree (spec/30): a folder node or a file row. Mutated only through <see cref="MediaList"/>.</summary>
public abstract class ListNode
{
    private protected ListNode(string path, string name)
    {
        Path = path;
        Name = name;
    }

    /// <summary>Full path as found on disk (or as typed for a root).</summary>
    public string Path { get; }

    /// <summary>Text shown in the Name column: the full path for root folders, the file or folder name otherwise.</summary>
    public string Name { get; }

    public FolderNode? Parent { get; internal set; }

    public int Depth => Parent is null ? 0 : Parent.Depth + 1;

    /// <summary>Filename alerts for this node's name; folders are only checked when the rules ask for it.</summary>
    public FilenameCheckResult Alerts { get; internal set; } = FilenameCheckResult.None;
}

/// <summary>A folder node: a root (imported folder or parent of loose files) or a subfolder.</summary>
public sealed class FolderNode : ListNode
{
    internal FolderNode(string path, string name)
        : base(path, name)
    {
    }

    internal List<FolderNode> FolderList { get; } = [];

    internal List<FileNode> FileList { get; } = [];

    public IReadOnlyList<FolderNode> Folders => FolderList;

    public IReadOnlyList<FileNode> Files => FileList;

    public bool IsExpanded { get; internal set; } = true;

    /// <summary>The folder is a watched folder (spec/30 "Watch folders"): an open or crossed-out eye on its row.</summary>
    public FolderWatchState WatchState { get; internal set; }

    /// <summary>The ID of the watched folder (WF1...), shown in a small square on its eye (decision R2-5); 0 when not watched.</summary>
    public int WatchId { get; internal set; }

    /// <summary>
    /// Inside a watched folder that watches its subfolders (requests 6): the state of that folder, shown as a grey eye; None for the watched
    /// folder itself and for folders outside one.
    /// </summary>
    public FolderWatchState InsideWatchState { get; internal set; }

    /// <summary>The ID of the watched folder this folder is inside; 0 when <see cref="InsideWatchState"/> is None.</summary>
    public int InsideWatchId { get; internal set; }

    public bool IsRoot => Parent is null;

    /// <summary>Number of files in this folder and all subfolders.</summary>
    public int FileCount { get; internal set; }

    /// <summary>Total size of the files in this folder and all subfolders.</summary>
    public long TotalBytes { get; internal set; }

    public int CheckedCount { get; internal set; }

    /// <summary>Files (and, with the folder option, folders) with name alerts in this subtree, this folder included.</summary>
    public int AlertCount { get; internal set; }

    public CheckState CheckState =>
        CheckedCount == 0 ? CheckState.Unchecked : CheckedCount == FileCount ? CheckState.Checked : CheckState.Mixed;

    /// <summary>The folder's own name, also for a root (whose <see cref="ListNode.Name"/> is the full path); a drive root or bare share keeps its path.</summary>
    public string ShortName => IsRoot ? MediaList.LastSegment(Path) ?? Name : Name;

    /// <summary>The files directly in this folder with the files converted from them (subfolders not counted).</summary>
    public IEnumerable<FileNode> OwnFiles => FileList.SelectMany(f => f.SelfAndConverted());

    /// <summary>Total size of the files directly in this folder (subfolders not counted).</summary>
    public long DirectBytes => OwnFiles.Sum(f => f.Size);

    /// <summary>Checked files directly in this folder (subfolders not counted).</summary>
    public int DirectCheckedCount => OwnFiles.Count(f => f.IsChecked);

    /// <summary>Files directly in this folder, converted ones included.</summary>
    public int DirectFileCount => OwnFiles.Count();
}

/// <summary>
/// A section of the "By group" view: a group of Accepted files, "Rejected" or "Not decided". The files are those of the last
/// <see cref="MediaList.Flatten"/> that pass the filter.
/// </summary>
public sealed class GroupNode : ListNode
{
    internal GroupNode(string name, string? color, string tip)
        : base("", name)
    {
        Color = color;
        Tip = tip;
    }

    /// <summary>The colour of the section as a solid hex colour; null for "Not decided", which has none.</summary>
    public string? Color { get; }

    /// <summary>What the section holds, for its tooltip.</summary>
    public string Tip { get; }

    internal List<FileNode> FileList { get; } = [];

    public IReadOnlyList<FileNode> Files => FileList;

    public bool IsExpanded { get; internal set; } = true;

    public long TotalBytes => FileList.Sum(f => f.Size);

    public int CheckedCount => FileList.Count(f => f.IsChecked);
}

/// <summary>A file row.</summary>
public sealed class FileNode : ListNode
{
    internal FileNode(string path, string name, long size, MediaKind kind)
        : base(path, name)
    {
        Size = size;
        Kind = kind;
    }

    /// <summary>Size in bytes from the directory listing.</summary>
    public long Size { get; internal set; }

    /// <summary>Last write time (UTC) from the listing; default when not known (columns Date modified, spec/40).</summary>
    public DateTime ModifiedUtc { get; internal set; }

    /// <summary>Creation time (UTC) from the listing; default when not known (column Date created, spec/40).</summary>
    public DateTime CreatedUtc { get; internal set; }

    public MediaKind Kind { get; }

    public bool IsChecked { get; internal set; }

    /// <summary>
    /// Set by the Versioning button when this file shares its version number with another of its set (requests 6): the alert next to the
    /// name; empty otherwise. Cleared at the next Versioning.
    /// </summary>
    public string VersionTwinTip { get; internal set; } = "";

    /// <summary>Added by a reading of a watched folder and not seen yet (spec/30 "Watch folders").</summary>
    public bool IsNew { get; internal set; }

    /// <summary>Seen while the "WF updates" view is shown: it stays in that view until the view changes or Mark all seen (decision R2-6).</summary>
    public bool KeptInUpdates { get; internal set; }

    /// <summary>A new or changed file of a watched folder that may still be being copied: it is analysed once stable.</summary>
    public bool IsSettling { get; internal set; }

    public MediaProbeState ProbeState { get; internal set; }

    /// <summary>What the analysis found; null until it is done or when it failed.</summary>
    public MediaInfo? Media { get; internal set; }

    /// <summary>Why the analysis failed.</summary>
    public string? ProbeError { get; internal set; }

    /// <summary>The kind the streams say once analysed (an .mp4 with audio only is audio), the kind from the extension before that.</summary>
    public MediaKind EffectiveKind => Media?.Kind ?? Kind;

    /// <summary>
    /// For a converted file (spec/30 "Converted files shown under their source"): the file it was made from. Its row sits under that file,
    /// wherever it was saved; <see cref="ListNode.Parent"/> is the source's folder, so the folder totals count it.
    /// </summary>
    public FileNode? Source { get; internal set; }

    public bool IsConverted => Source is not null;

    /// <summary>What it was converted to, e.g. "HAP Q" or "MP4 Standard"; null for a file that was not converted here.</summary>
    public string? ConversionTag { get; internal set; }

    internal List<FileNode> ConvertedList { get; } = [];

    /// <summary>The files converted from this one, shown under it.</summary>
    public IReadOnlyList<FileNode> Converted => ConvertedList;

    /// <summary>The converted files are shown (the default).</summary>
    public bool IsConvertedExpanded { get; internal set; } = true;

    /// <summary>This file, then the files converted from it and from those, depth first.</summary>
    public IEnumerable<FileNode> SelfAndConverted()
    {
        yield return this;
        foreach (var child in ConvertedList)
        {
            foreach (var file in child.SelfAndConverted())
            {
                yield return file;
            }
        }
    }
}

/// <summary>
/// One visible line of the flattened list: the node and its indentation level. <paramref name="DirectFilesOnly"/> marks a folder row of the
/// "File folders only" view: it stands for the files directly in that folder, not for its subfolders.
/// </summary>
public readonly record struct ListRow(ListNode Node, int Depth, bool DirectFilesOnly = false);
