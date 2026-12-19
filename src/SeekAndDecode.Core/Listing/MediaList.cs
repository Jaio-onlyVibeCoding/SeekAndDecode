using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Listing;

/// <summary>A file found by a scan or a folder reading, ready to be listed. Dates are UTC from the listing; default means not known.</summary>
public sealed record FoundFile(string Path, long Size, MediaKind Kind, DateTime LastWriteUtc = default, DateTime CreatedUtc = default);

/// <summary>What one <see cref="MediaList.Add"/> call did.</summary>
public readonly record struct AddResult(int Added, int Duplicates);

/// <summary>
/// The file list of the Files page (spec/30) as pure data: root folders &gt; subfolders &gt; files, duplicate detection,
/// check boxes, sizes and totals, filename alerts, and the flattened visible rows. Not thread-safe: the app uses it on one thread.
/// Converted child rows are added in M5.
/// </summary>
public sealed class MediaList
{
    private readonly List<FolderNode> _roots = [];
    private readonly Dictionary<string, FolderNode> _folders = new(PathKey.Comparer);
    private readonly Dictionary<string, FileNode> _files = new(PathKey.Comparer);
    private readonly List<FileNode> _newFiles = [];
    private FilenameAlertRules _rules;
    private FilenameChecker _checker;

    public MediaList(FilenameAlertRules? rules = null)
    {
        _rules = rules ?? FilenameAlertRules.Defaults;
        _checker = FilenameChecker.Create(_rules);
    }

    public IReadOnlyList<FolderNode> Roots => _roots;

    public FilenameAlertRules Rules => _rules;

    public int FileCount => _files.Count;

    public long TotalBytes { get; private set; }

    public int CheckedCount { get; private set; }

    public long CheckedBytes { get; private set; }

    /// <summary>Files whose name has alerts (the status-bar counter; folders are not counted).</summary>
    public int AlertFileCount { get; private set; }

    /// <summary>Files whose analysis is still waiting or running.</summary>
    public int PendingProbeCount { get; private set; }

    /// <summary>Files the user stopped the analysis of.</summary>
    public int StoppedProbeCount { get; private set; }

    /// <summary>Files that could not be analysed.</summary>
    public int FailedProbeCount { get; private set; }

    public int TimedOutProbeCount { get; private set; }

    public int NotAnalysedProbeCount { get; private set; }

    public IEnumerable<FileNode> Files => _roots.SelectMany(EnumerateFiles);

    public IEnumerable<FileNode> CheckedFiles => Files.Where(f => f.IsChecked);

    public bool Contains(string path) => _files.ContainsKey(PathKey.Normalize(path));

    public FileNode? FindFile(string path) => _files.GetValueOrDefault(PathKey.Normalize(path));

    /// <summary>The folder row of this path, or null when no listed file is in it.</summary>
    public FolderNode? FindFolder(string path) => _folders.GetValueOrDefault(PathKey.Normalize(path));

    /// <summary>
    /// Adds files found under <paramref name="rootPath"/> (an imported folder, or the parent folder of loose files).
    /// Paths already listed are counted as duplicates and ignored. Files outside <paramref name="rootPath"/> are placed under their own parent folder.
    /// </summary>
    public AddResult Add(string rootPath, IEnumerable<FoundFile> files) => AddCore(rootPath, files, markNew: false, settling: false, addedNodes: null);

    /// <summary>
    /// Adds the files of a watched folder reading (spec/30 "Watch folders") and returns the nodes really added (a path already listed is skipped).
    /// <paramref name="markNew"/>: they are marked new until seen. <paramref name="settling"/>: they may still be being copied and are not sent to
    /// the analysis until <see cref="ReleaseSettled"/>.
    /// </summary>
    public IReadOnlyList<FileNode> AddWatched(string rootPath, IEnumerable<FoundFile> files, bool markNew, bool settling)
    {
        var added = new List<FileNode>();
        AddCore(rootPath, files, markNew, settling, added);
        return added;
    }

    private AddResult AddCore(string rootPath, IEnumerable<FoundFile> files, bool markNew, bool settling, List<FileNode>? addedNodes)
    {
        ArgumentNullException.ThrowIfNull(rootPath);
        ArgumentNullException.ThrowIfNull(files);
        var root = PathKey.Normalize(rootPath);
        int added = 0, duplicates = 0;
        foreach (var file in files)
        {
            var key = PathKey.Normalize(file.Path);
            if (_files.ContainsKey(key))
            {
                duplicates++;
                continue;
            }

            var folderPath = ParentOf(key);
            if (folderPath is null)
            {
                continue;
            }

            var folder = GetOrCreateFolder(folderPath, IsSameOrAncestor(root, folderPath) ? root : folderPath);
            var node = new FileNode(file.Path, FileNameOf(key), Math.Max(0, file.Size), file.Kind)
            {
                Parent = folder, IsNew = markNew, IsSettling = settling, ModifiedUtc = file.LastWriteUtc, CreatedUtc = file.CreatedUtc,
            };
            node.Alerts = CheckName(node);
            InsertSorted(folder.FileList, node);
            _files.Add(key, node);
            if (!settling)
            {
                _newFiles.Add(node);
            }

            NewFileCount += markNew ? 1 : 0;
            addedNodes?.Add(node);
            PendingProbeCount++;
            TotalBytes += node.Size;
            if (node.Alerts.HasIssues)
            {
                AlertFileCount++;
            }

            for (var f = folder; f is not null; f = f.Parent)
            {
                f.FileCount++;
                f.TotalBytes += node.Size;
                f.AlertCount += node.Alerts.HasIssues ? 1 : 0;
            }

            added++;
        }

        return new AddResult(added, duplicates);
    }

    /// <summary>Removes files and folder subtrees from the list (never from disk). Folders left empty are removed too.</summary>
    public int Remove(IEnumerable<ListNode> nodes)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        var files = nodes
            .SelectMany(n => n switch
            {
                FileNode file => file.SelfAndConverted(),
                FolderNode folder => EnumerateFiles(folder),
                GroupNode group => group.FileList.SelectMany(f => f.SelfAndConverted()).ToList(),
                _ => [],
            })
            .Distinct()
            .ToList();
        foreach (var file in files)
        {
            RemoveFile(file);
        }

        return files.Count;
    }

    /// <summary>
    /// A listed file was renamed on disk (same folder): its row takes the new name and keeps its check box, size and type; name alerts
    /// are checked again. Returns the new node, or null when the old path is not listed or the new one already is.
    /// </summary>
    public FileNode? RenameFile(string oldPath, string newPath)
    {
        ArgumentNullException.ThrowIfNull(oldPath);
        ArgumentNullException.ThrowIfNull(newPath);
        var oldKey = PathKey.Normalize(oldPath);
        var newKey = PathKey.Normalize(newPath);
        if (!_files.TryGetValue(oldKey, out var file) || (_files.ContainsKey(newKey) && !PathKey.Comparer.Equals(oldKey, newKey)))
        {
            return null;
        }

        var folder = file.Parent!;
        _files.Remove(oldKey);
        var siblings = file.Source?.ConvertedList ?? folder.FileList;
        siblings.Remove(file);
        var renamed = new FileNode(newPath, FileNameOf(newKey), file.Size, file.Kind)
        {
            Parent = folder,
            IsChecked = file.IsChecked,
            ProbeState = file.ProbeState,
            Media = file.Media,
            ProbeError = file.ProbeError,
            Source = file.Source,
            ConversionTag = file.ConversionTag,
            IsConvertedExpanded = file.IsConvertedExpanded,
            IsNew = file.IsNew,
            IsSettling = file.IsSettling,
            ModifiedUtc = file.ModifiedUtc,
            CreatedUtc = file.CreatedUtc,
        };

        // The files converted from it follow the new row
        foreach (var child in file.ConvertedList)
        {
            child.Source = renamed;
            renamed.ConvertedList.Add(child);
        }

        file.ConvertedList.Clear();
        var newIndex = _newFiles.IndexOf(file);
        if (newIndex >= 0)
        {
            _newFiles[newIndex] = renamed;
        }

        renamed.Alerts = CheckName(renamed);
        var alertDelta = (renamed.Alerts.HasIssues ? 1 : 0) - (file.Alerts.HasIssues ? 1 : 0);
        AlertFileCount += alertDelta;
        for (var f = folder; f is not null; f = f.Parent)
        {
            f.AlertCount += alertDelta;
        }

        InsertSorted(siblings, renamed);
        _files.Add(newKey, renamed);
        return renamed;
    }

    /// <summary>
    /// A listed file was moved on disk (Move, spec/35 "Copy and Move"): in the same folder it is a rename; otherwise its row goes under the
    /// target folder (in the tree that holds it, or a new top folder) with its check box and dates, and is analysed again. A listed file it
    /// replaced leaves the list; files converted from it stay listed in their own folder. Returns the new row, or null when the old path is not listed.
    /// </summary>
    public FileNode? MoveFile(string oldPath, string newPath)
    {
        ArgumentNullException.ThrowIfNull(oldPath);
        ArgumentNullException.ThrowIfNull(newPath);
        var oldKey = PathKey.Normalize(oldPath);
        var newKey = PathKey.Normalize(newPath);
        if (!_files.TryGetValue(oldKey, out var file))
        {
            return null;
        }

        if (!PathKey.Comparer.Equals(oldKey, newKey) && _files.TryGetValue(newKey, out var replaced) && replaced != file)
        {
            RemoveFile(replaced);
        }

        if (PathKey.Comparer.Equals(ParentOf(oldKey), ParentOf(newKey)))
        {
            return RenameFile(oldPath, newPath);
        }

        var converted = file.ConvertedList.ToList();
        var wasChecked = file.IsChecked;
        var found = new FoundFile(newPath, file.Size, file.Kind, file.ModifiedUtc, file.CreatedUtc);
        foreach (var child in converted)
        {
            // Not moved on disk: they come back below as ordinary files of their own folder
            RemoveFile(child);
        }

        RemoveFile(file);

        var added = new List<FileNode>();
        AddCore(ParentOf(newKey)!, [found], markNew: false, settling: false, added);
        foreach (var child in converted)
        {
            AddCore(ParentOf(PathKey.Normalize(child.Path))!, [new FoundFile(child.Path, child.Size, child.Kind, child.ModifiedUtc, child.CreatedUtc)], markNew: false, settling: false, null);
        }

        if (added.Count == 0)
        {
            return null;
        }

        SetFileChecked(added[0], wasChecked);
        return added[0];
    }

    /// <summary>
    /// A conversion of <paramref name="source"/> ended well (spec/30): the output becomes a row under it, waiting for its analysis like an
    /// imported file (<see cref="TakeNewFiles"/>). An output already listed is not listed twice: its row stays where it is, takes the new size
    /// and is analysed again. Returns the row, or null when the source is no longer listed.
    /// </summary>
    public FileNode? AddConverted(FileNode source, string outputPath, long size, MediaKind kind, string tag)
    {
        ArgumentNullException.ThrowIfNull(source);
        ArgumentNullException.ThrowIfNull(outputPath);
        ArgumentNullException.ThrowIfNull(tag);
        if (FindFile(source.Path) != source)
        {
            return null;
        }

        var key = PathKey.Normalize(outputPath);
        if (_files.TryGetValue(key, out var existing))
        {
            // Overwritten: the same row is updated
            if (existing.Source == source)
            {
                existing.ConversionTag = tag;
            }

            UpdateSize(existing, Math.Max(0, size));
            BeginAnalysisAgain(existing);
            if (!_newFiles.Contains(existing))
            {
                _newFiles.Add(existing);
            }

            return existing;
        }

        var folder = source.Parent!;
        var node = new FileNode(outputPath, FileNameOf(key), Math.Max(0, size), kind) { Parent = folder, Source = source, ConversionTag = tag };
        node.Alerts = CheckName(node);
        InsertSorted(source.ConvertedList, node);
        _files.Add(key, node);
        _newFiles.Add(node);
        PendingProbeCount++;
        TotalBytes += node.Size;
        if (node.Alerts.HasIssues)
        {
            AlertFileCount++;
        }

        for (var f = folder; f is not null; f = f.Parent)
        {
            f.FileCount++;
            f.TotalBytes += node.Size;
            f.AlertCount += node.Alerts.HasIssues ? 1 : 0;
        }

        return node;
    }

    /// <summary>Shows or hides the files converted from <paramref name="file"/>.</summary>
    public static void SetConvertedExpanded(FileNode file, bool isExpanded)
    {
        ArgumentNullException.ThrowIfNull(file);
        file.IsConvertedExpanded = isExpanded;
    }

    public void Clear()
    {
        _roots.Clear();
        _folders.Clear();
        _files.Clear();
        _versionTwins.Clear();
        _newFiles.Clear();
        PendingProbeCount = 0;
        StoppedProbeCount = 0;
        FailedProbeCount = 0;
        TimedOutProbeCount = 0;
        NotAnalysedProbeCount = 0;
        TotalBytes = 0;
        CheckedCount = 0;
        CheckedBytes = 0;
        AlertFileCount = 0;
        NewFileCount = 0;
    }

    /// <summary>Files of watched folders marked new and not seen yet (spec/30 "Watch folders"): the badge of the Watch folders button.</summary>
    public int NewFileCount { get; private set; }

    /// <summary>The row of a new file was selected: it is no longer new. True when it was.</summary>
    public bool MarkSeen(FileNode file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!file.IsNew)
        {
            return false;
        }

        file.IsNew = false;
        file.KeptInUpdates = View == ListViewMode.WatchUpdates;
        NewFileCount--;
        return true;
    }

    /// <summary>"Mark all seen": no file is new any more.</summary>
    public void MarkAllSeen()
    {
        foreach (var file in _files.Values.Where(f => f.IsNew))
        {
            file.IsNew = false;
        }

        ReleaseKeptUpdates();

        NewFileCount = 0;
    }

    /// <summary>A file still being copied is stable now: it goes to the analysis with the next <see cref="TakeNewFiles"/>, at this size.</summary>
    public void ReleaseSettled(FileNode file, long size)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (!file.IsSettling || !_files.ContainsKey(PathKey.Normalize(file.Path)))
        {
            return;
        }

        UpdateSize(file, size);
        file.IsSettling = false;
        if (file.ProbeState == MediaProbeState.Pending)
        {
            _newFiles.Add(file); // not when the user stopped the analysis meanwhile
        }
    }

    /// <summary>A listed file of a watched folder changed on disk: it waits, without values, until it is stable again; then it is analysed again.</summary>
    public void BeginSettling(FileNode file, long size)
    {
        ArgumentNullException.ThrowIfNull(file);
        UpdateSize(file, size);
        BeginAnalysisAgain(file);
        _newFiles.Remove(file);
        file.IsSettling = true;
    }

    /// <summary>Sets the eye of the folder rows (spec/30): <paramref name="stateOf"/> gives it from the folder path.</summary>
    public void SetWatchStates(Func<string, FolderWatchMark> stateOf)
    {
        ArgumentNullException.ThrowIfNull(stateOf);
        var marks = new Dictionary<FolderNode, FolderWatchMark>();
        foreach (var folder in _folders.Values)
        {
            var mark = stateOf(folder.Path);
            marks[folder] = mark;
            folder.WatchState = mark.State;
            folder.WatchId = mark.State == FolderWatchState.None ? 0 : mark.Id;
        }

        // The grey eye of the subfolders (requests 6): the nearest watched folder above, when it watches its subfolders
        foreach (var folder in _folders.Values)
        {
            var inside = default(FolderWatchMark);
            if (folder.WatchState == FolderWatchState.None)
            {
                for (var up = folder.Parent; up is not null; up = up.Parent)
                {
                    if (up.WatchState != FolderWatchState.None)
                    {
                        inside = marks.TryGetValue(up, out var mark) && mark.Subfolders ? mark : default;
                        break;
                    }
                }
            }

            folder.InsideWatchState = inside.State;
            folder.InsideWatchId = inside.State == FolderWatchState.None ? 0 : inside.Id;
        }
    }

    /// <summary>The files added since the last call: they wait for their analysis.</summary>
    public IReadOnlyList<FileNode> TakeNewFiles()
    {
        var files = _newFiles.ToList();
        _newFiles.Clear();
        return files;
    }

    /// <summary>Stores the result of the analysis of a listed file. Returns the file, or null when it is no longer listed.</summary>
    public FileNode? SetProbeResult(string path, MediaParseResult result)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(result);
        var file = FindFile(path);
        if (file is null)
        {
            return null;
        }

        CountProbeState(file, -1);
        file.Media = result.Info;
        file.ProbeError = result.Info is null && !result.NotAnalysed ? result.Error ?? "The file could not be analysed." : null;
        file.ProbeState = result switch
        {
            { Info: not null } => MediaProbeState.Done,
            { NotAnalysed: true } => MediaProbeState.NotAnalysed,
            { TimedOut: true } => MediaProbeState.TimedOut,
            _ => MediaProbeState.Failed,
        };
        CountProbeState(file, 1);
        return file;
    }

    /// <summary>Analyse again (spec/40): the file waits for its analysis as after an import, with empty cells.</summary>
    public void BeginAnalysisAgain(FileNode file)
    {
        ArgumentNullException.ThrowIfNull(file);
        CountProbeState(file, -1);
        file.Media = null;
        file.ProbeError = null;
        file.ProbeState = MediaProbeState.Pending;
        CountProbeState(file, 1);
    }

    /// <summary>The file on disk has another size now: the totals of the list and of its folders follow.</summary>
    public void UpdateSize(FileNode file, long size)
    {
        ArgumentNullException.ThrowIfNull(file);
        var delta = size - file.Size;
        file.Size = size;
        TotalBytes += delta;
        CheckedBytes += file.IsChecked ? delta : 0;
        for (var f = file.Parent; f is not null; f = f.Parent)
        {
            f.TotalBytes += delta;
        }
    }

    /// <summary>The dates of a file as a new listing saw them (spec/40 date columns); a default value leaves the known date as it is.</summary>
    public static void SetDates(FileNode file, DateTime modifiedUtc, DateTime createdUtc = default)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (modifiedUtc != default)
        {
            file.ModifiedUtc = modifiedUtc;
        }

        if (createdUtc != default)
        {
            file.CreatedUtc = createdUtc;
        }
    }

    /// <summary>The files a row stands for that pass the filter: itself, or the files of a folder (only its own in the "File folders only" view).</summary>
    public IReadOnlyList<FileNode> FilesOf(ListRow row) => row.Node switch
    {
        FileNode file => [file],
        FolderNode folder => [.. (row.DirectFilesOnly ? folder.OwnFiles : EnumerateFiles(folder)).Where(IsInScope)],
        GroupNode group => [.. group.FileList.Where(IsInScope)],
        _ => [],
    };

    /// <summary>The user stopped the analysis (spec/40): every file still waiting stops waiting, sent or not. How many.</summary>
    public int StopWaitingFiles()
    {
        var files = Files.Where(f => f.ProbeState == MediaProbeState.Pending).ToList();
        foreach (var file in files)
        {
            CountProbeState(file, -1);
            file.ProbeState = MediaProbeState.Stopped;
            CountProbeState(file, 1);
        }

        _newFiles.Clear();
        return files.Count;
    }

    /// <summary>Files added and not sent to the analysis yet.</summary>
    public bool HasNewFiles => _newFiles.Count > 0;

    /// <summary>The count of the files in each state from the files themselves, in case it ever drifted. True when it had: a bug to report.</summary>
    public bool RecountProbeStates()
    {
        int pending = 0, failed = 0, timedOut = 0, notAnalysed = 0, stopped = 0;
        foreach (var file in Files)
        {
            pending += file.ProbeState == MediaProbeState.Pending ? 1 : 0;
            failed += file.ProbeState == MediaProbeState.Failed ? 1 : 0;
            timedOut += file.ProbeState == MediaProbeState.TimedOut ? 1 : 0;
            notAnalysed += file.ProbeState == MediaProbeState.NotAnalysed ? 1 : 0;
            stopped += file.ProbeState == MediaProbeState.Stopped ? 1 : 0;
        }

        var drifted = pending != PendingProbeCount || failed != FailedProbeCount || timedOut != TimedOutProbeCount
            || notAnalysed != NotAnalysedProbeCount || stopped != StoppedProbeCount;
        (PendingProbeCount, FailedProbeCount, TimedOutProbeCount, NotAnalysedProbeCount, StoppedProbeCount) = (pending, failed, timedOut, notAnalysed, stopped);
        return drifted;
    }

    /// <summary>The analysis of network disks is on again: these files go back to waiting and the caller sends them.</summary>
    public IReadOnlyList<FileNode> ReopenNotAnalysed()
    {
        var files = Files.Where(f => f.ProbeState == MediaProbeState.NotAnalysed).ToList();
        foreach (var file in files)
        {
            CountProbeState(file, -1);
            file.ProbeState = MediaProbeState.Pending;
            CountProbeState(file, 1);
        }

        return files;
    }

    /// <summary>
    /// The filter of the Files page (spec/30): files it rejects are hidden, and folder check boxes, check all, invert and remove checked
    /// act only on the files it keeps. Null = no filter.
    /// </summary>
    public Func<FileNode, bool>? Filter { get; set; }

    /// <summary>"Show only files with name alerts": part of the scope like <see cref="Filter"/>.</summary>
    public bool OnlyAlerts { get; set; }

    /// <summary>
    /// How the list is drawn (spec/30). In <see cref="ListViewMode.FileFolders"/> a folder row stands for its own files only: its check box
    /// and totals leave the subfolders (shown as rows of their own) alone.
    /// </summary>
    public ListViewMode View
    {
        get => _view;
        set
        {
            if (_view != value)
            {
                _view = value;
                ReleaseKeptUpdates();
            }
        }
    }

    private ListViewMode _view;

    /// <summary>The files seen inside the "WF updates" view leave it (the view changed, or Mark all seen).</summary>
    private void ReleaseKeptUpdates()
    {
        foreach (var file in _files.Values)
        {
            file.KeptInUpdates = false;
        }
    }

    /// <summary>
    /// The active groups of Accepted files (spec/40): they divide the files in the "By group" view. A section keeps its open or closed state
    /// when its group stays under the same name.
    /// </summary>
    public AcceptedMatcher Groups
    {
        get => _groups;
        set
        {
            _groups = value ?? throw new ArgumentNullException(nameof(value));
            var old = _sections;
            _sections = [];
            if (_groups.HasActiveGroups)
            {
                _sections.AddRange(_groups.ActiveGroups.Select((g, i) => new GroupNode(g.DisplayName, g.Color, TipOf(i))));
                _sections.Add(new GroupNode("Rejected", HighlightSettings.RejectedColor, "Rejected: the files that match no active group. Their rows are red."));
                _sections.Add(new GroupNode("Not decided", null, "Files without values (waiting, timeout, not analysed, could not be read) or with a value the metadata cannot tell."));
            }

            foreach (var section in _sections)
            {
                section.IsExpanded = old.FirstOrDefault(s => s.Name == section.Name)?.IsExpanded ?? true;
            }
        }
    }

    private string TipOf(int activeGroup) =>
        "The files that match every rule of the group, unless a group above it took them:"
        + string.Concat(_groups.RuleTexts(activeGroup).Select(r => Environment.NewLine + "- " + r));

    private AcceptedMatcher _groups = AcceptedMatcher.Empty;

    /// <summary>The active groups in order, then "Rejected" and "Not decided"; empty without active groups.</summary>
    private List<GroupNode> _sections = [];

    /// <summary>The order chosen on the column titles (spec/30): inside each folder, folders stay by name. Null = natural order of the names.</summary>
    public ListSort? Sort { get; set; }

    private IEnumerable<FileNode> FilesInOrder(FolderNode folder) => Sort?.Apply(folder.FileList) ?? folder.FileList;

    /// <summary>True when a filter, "only alerts" or the WF updates view hides files.</summary>
    public bool HasScope => Filter is not null || OnlyAlerts || View == ListViewMode.WatchUpdates;

    /// <summary>The file is shown and reached by the list commands.</summary>
    public bool IsInScope(FileNode file) => PassesFilter(file, OnlyAlerts);

    /// <summary>Files that pass the filter (all files without a filter).</summary>
    public IEnumerable<FileNode> ScopeFiles => HasScope ? Files.Where(IsInScope) : Files;

    public int ScopeFileCount => HasScope ? ScopeFiles.Count() : FileCount;

    public int ScopeCheckedCount => HasScope ? ScopeFiles.Count(f => f.IsChecked) : CheckedCount;

    /// <summary>Checks or unchecks a file, or every file of a folder that passes the filter.</summary>
    public void SetChecked(ListNode node, bool isChecked)
    {
        ArgumentNullException.ThrowIfNull(node);
        var files = node switch
        {
            FileNode file => [file],
            FolderNode folder => (View == ListViewMode.FileFolders ? folder.OwnFiles : EnumerateFiles(folder)).Where(IsInScope),
            GroupNode group => group.FileList.Where(IsInScope).ToList(),
            _ => [],
        };
        foreach (var file in files)
        {
            SetFileChecked(file, isChecked);
        }
    }

    /// <summary>Checks or unchecks every file that passes the filter.</summary>
    public void SetAllChecked(bool isChecked)
    {
        foreach (var file in _files.Values.Where(IsInScope))
        {
            SetFileChecked(file, isChecked);
        }
    }

    /// <summary>
    /// Versioning (decisions R2-8, R5-2): among the files that pass the filter, the older versions of each set get checked and the latest
    /// unchecked, or the other way round (<see cref="VersioningCheck.Latest"/>); other files keep their check mark.
    /// </summary>
    public VersionPick CheckVersions(VersioningSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);
        var pick = VersionSearch.Find(ScopeFiles, options);
        var latestChecked = options.Check == VersioningCheck.Latest;
        foreach (var file in pick.Older)
        {
            SetFileChecked(file, !latestChecked);
        }

        foreach (var file in pick.Latest)
        {
            SetFileChecked(file, latestChecked);
        }

        // Requests 6: files with the same number are both checked, with an alert; the alerts of the last time go
        foreach (var file in _versionTwins.Where(f => !pick.Twins.ContainsKey(f)))
        {
            file.VersionTwinTip = "";
        }

        _versionTwins.Clear();
        foreach (var (file, tip) in pick.Twins)
        {
            SetFileChecked(file, true);
            file.VersionTwinTip = tip;
            _versionTwins.Add(file);
        }

        return pick;
    }

    /// <summary>The files marked by the last Versioning as sharing a version number.</summary>
    private readonly List<FileNode> _versionTwins = [];

    /// <summary>Checked files that pass the filter become unchecked and the other way round.</summary>
    public void InvertChecked()
    {
        foreach (var file in _files.Values.Where(IsInScope))
        {
            SetFileChecked(file, !file.IsChecked);
        }
    }

    /// <summary>
    /// Removes the checked files that pass the filter from the list (never from disk); folders left empty go too. Returns how many were removed.
    /// </summary>
    public int RemoveChecked() => Remove(_files.Values.Where(f => f.IsChecked && IsInScope(f)).ToList());

    /// <summary>What <see cref="RemoveChecked"/> takes off the list: the checked files shown and the files converted from them (spec/30).</summary>
    public IReadOnlyList<FileNode> CheckedToRemove() =>
        [.. _files.Values.Where(f => f.IsChecked && IsInScope(f)).SelectMany(f => f.SelfAndConverted()).Distinct()];

    /// <summary>Every folder and section is open (the expand/collapse-all button then closes them, decision R1-3). True for an empty list.</summary>
    public bool AllExpanded => _folders.Values.All(f => f.IsExpanded) && _sections.All(s => s.IsExpanded);

    /// <summary>Expands or collapses every folder, root folders included.</summary>
    public void SetAllExpanded(bool isExpanded)
    {
        foreach (var folder in _folders.Values)
        {
            folder.IsExpanded = isExpanded;
        }

        foreach (var section in _sections)
        {
            section.IsExpanded = isExpanded;
        }
    }

    /// <summary>State of the header "Select all" check box, over the files that pass the filter.</summary>
    public CheckState AllCheckState
    {
        get
        {
            var (count, total) = HasScope ? (ScopeCheckedCount, ScopeFileCount) : (CheckedCount, FileCount);
            return count == 0 ? CheckState.Unchecked : count == total ? CheckState.Checked : CheckState.Mixed;
        }
    }

    public static void SetExpanded(FolderNode folder, bool isExpanded)
    {
        ArgumentNullException.ThrowIfNull(folder);
        folder.IsExpanded = isExpanded;
    }

    public static void SetExpanded(GroupNode group, bool isExpanded)
    {
        ArgumentNullException.ThrowIfNull(group);
        group.IsExpanded = isExpanded;
    }

    /// <summary>The rules differ at most in the colour: no name needs checking again.</summary>
    public bool OnlyColorDiffers(FilenameAlertRules rules)
    {
        ArgumentNullException.ThrowIfNull(rules);
        return rules with { AlertColor = _rules.AlertColor } == _rules;
    }

    /// <summary>Takes a new alert colour; the results of the checks stay valid.</summary>
    public void UpdateAlertColor(string color) => _rules = _rules with { AlertColor = color };

    /// <summary>The custom pattern ran out of time and is not being applied (spec/45).</summary>
    public bool PatternGaveUp => _checker.PatternGaveUp;

    /// <summary>Applies new filename alert rules to every row.</summary>
    public void UpdateRules(FilenameAlertRules rules)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _checker = FilenameChecker.Create(rules);
        AlertFileCount = 0;
        foreach (var root in _roots)
        {
            Recheck(root);
        }
    }

    /// <summary>
    /// First half of a rules change on a large list (spec/45): new files already use the new rules. Run <see cref="CheckNames"/> on any
    /// thread with what this returns, then <see cref="ApplyChecked"/> on the list thread.
    /// </summary>
    public (IReadOnlyList<ListNode> Nodes, FilenameChecker Checker) BeginRulesUpdate(FilenameAlertRules rules)
    {
        _rules = rules ?? throw new ArgumentNullException(nameof(rules));
        _checker = FilenameChecker.Create(rules);
        var nodes = new List<ListNode>(_files.Count + _folders.Count);
        nodes.AddRange(_folders.Values);
        nodes.AddRange(_files.Values);
        return (nodes, _checker);
    }

    /// <summary>Touches nothing in the list: node names and paths never change.</summary>
    public static Dictionary<ListNode, FilenameCheckResult> CheckNames(
        IReadOnlyList<ListNode> nodes, FilenameChecker checker, FilenameAlertRules rules, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(nodes);
        ArgumentNullException.ThrowIfNull(checker);
        ArgumentNullException.ThrowIfNull(rules);
        var results = new Dictionary<ListNode, FilenameCheckResult>(nodes.Count);
        foreach (var node in nodes)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (node is FolderNode folder)
            {
                var name = folder.IsRoot ? LastSegment(PathKey.Normalize(folder.Path)) : folder.Name;
                results[node] = rules.CheckFolderNames && !string.IsNullOrEmpty(name) ? checker.Check(name, folder.Path) : FilenameCheckResult.None;
            }
            else
            {
                results[node] = checker.Check(node.Name, node.Path);
            }
        }

        return results;
    }

    /// <summary>Stores the results and recounts. A node added or renamed meanwhile is not in them and is checked here.</summary>
    public void ApplyChecked(IReadOnlyDictionary<ListNode, FilenameCheckResult> results)
    {
        ArgumentNullException.ThrowIfNull(results);
        AlertFileCount = 0;
        foreach (var root in _roots)
        {
            Recheck(root, results);
        }
    }

    /// <summary>
    /// The visible rows in display order: each root, then (when expanded) its subfolders and files, folders first, natural name order.
    /// With <paramref name="onlyAlerts"/>, only files with alerts (and folders containing such files or flagged themselves) are kept.
    /// </summary>
    public List<ListRow> Flatten(bool onlyAlerts = false)
    {
        var rows = new List<ListRow>(_files.Count + _folders.Count);
        if (View == ListViewMode.ByGroup && _groups.HasActiveGroups)
        {
            AddGroupRows(onlyAlerts || OnlyAlerts, rows);
            return rows;
        }

        // By group without an active group has nothing to divide the files by
        if (View is ListViewMode.FilesOnly or ListViewMode.ByGroup or ListViewMode.WatchUpdates or ListViewMode.Selected)
        {
            var only = onlyAlerts || OnlyAlerts;
            // Converted files stay under their source
            var sources = Files.Where(f => !f.IsConverted);
            var ordered = Sort?.Apply(sources) ?? sources;
            if (View == ListViewMode.Selected)
            {
                // Checked files on top, then the others, each part in the column order (decision R5-2)
                var list = ordered.ToList();
                ordered = list.Where(f => f.IsChecked).Concat(list.Where(f => !f.IsChecked));
            }

            foreach (var file in ordered)
            {
                AddFileRows(file, 0, f => PassesFilter(f, only), rows);
            }

            return rows;
        }

        if (View == ListViewMode.FileFolders)
        {
            foreach (var root in RootsInOrder())
            {
                AddFileFolderRows(root, onlyAlerts || OnlyAlerts, rows);
            }

            return rows;
        }

        if (Filter is not null)
        {
            // With a filter, a folder is shown only when files below it pass (a flagged folder still shows with "only alerts")
            var only = onlyAlerts || OnlyAlerts;
            var counts = new Dictionary<FolderNode, int>();
            foreach (var root in _roots)
            {
                CountScope(root, only, counts);
            }

            foreach (var root in RootsInOrder())
            {
                AddScopedRows(root, 0, only, counts, rows);
            }

            return rows;
        }

        foreach (var root in RootsInOrder())
        {
            AddRows(root, 0, onlyAlerts || OnlyAlerts, rows);
        }

        return rows;
    }

    /// <summary>
    /// The top-level folders as drawn: the watched folders first, by their ID (WF1 at the top, then WF2...; user 2026-11-15), then the
    /// others in name order.
    /// </summary>
    public IEnumerable<FolderNode> RootsInOrder() =>
        _roots.Any(r => r.WatchId > 0) ? _roots.OrderBy(r => r.WatchId > 0 ? r.WatchId : int.MaxValue) : _roots;

    /// <summary>While true, <see cref="Flatten"/> draws every folder, section and converted file as open.</summary>
    private bool _allOpen;

    /// <summary>
    /// The files that pass the filter in the order the list draws them in the current view and order, as if every folder, section and
    /// converted file were open (requests 7, Export list).
    /// </summary>
    public List<FileNode> FilesInListOrder()
    {
        _allOpen = true;
        try
        {
            return [.. Flatten().Select(r => r.Node).OfType<FileNode>().Where(f => PassesFilter(f, OnlyAlerts))];
        }
        finally
        {
            _allOpen = false;
        }
    }

    /// <summary>
    /// The files that pass the filter divided by the groups of Accepted files, as in the "By group" view: the groups in their order; the rejected
    /// and "Not decided" files are left out (requests 7, Export group; Not decided left out by the user 2026-11-16). Inside a group the files keep <see cref="FilesInListOrder"/>.
    /// Empty without an active group.
    /// </summary>
    public List<(string Group, FileNode File)> FilesByGroupInListOrder()
    {
        if (!_groups.HasActiveGroups || _sections.Count < 2)
        {
            return [];
        }

        var buckets = _sections.Select(_ => new List<FileNode>()).ToList();
        foreach (var file in FilesInListOrder())
        {
            var index = _groups.SectionOf(file.Media);
            if (index >= 0)
            {
                buckets[index].Add(file);
            }
        }

        return [.. buckets.SelectMany((files, i) => files.Select(f => (_sections[i].Name, f)))];
    }

    /// <summary>"By group": the files of each section without any folder, in the chosen order; a section without files is left out.</summary>
    private void AddGroupRows(bool onlyAlerts, List<ListRow> rows)
    {
        var rejected = _sections.Count - 2;
        var notDecided = _sections.Count - 1;
        foreach (var section in _sections)
        {
            section.FileList.Clear();
        }

        foreach (var file in (Sort?.Apply(Files) ?? Files).Where(f => PassesFilter(f, onlyAlerts)))
        {
            var index = _groups.SectionOf(file.Media);
            _sections[index switch { AcceptedMatcher.Rejected => rejected, AcceptedMatcher.NotDecided => notDecided, _ => index }].FileList.Add(file);
        }

        foreach (var section in _sections.Where(s => s.FileList.Count > 0))
        {
            rows.Add(new ListRow(section, 0));
            if (_allOpen || section.IsExpanded)
            {
                rows.AddRange(section.FileList.Select(f => new ListRow(f, 1)));
            }
        }
    }

    /// <summary>"File folders only": every folder with files of its own, at the top level, in tree order; folders without own files are left out.</summary>
    private void AddFileFolderRows(FolderNode folder, bool onlyAlerts, List<ListRow> rows)
    {
        bool Passes(FileNode f) => PassesFilter(f, onlyAlerts);
        var files = FilesInOrder(folder).Where(f => Shows(f, Passes)).ToList();
        if (files.Count > 0 || (onlyAlerts && folder.Alerts.HasIssues && folder.FileList.Count > 0))
        {
            rows.Add(new ListRow(folder, 0, DirectFilesOnly: true));
            if (_allOpen || folder.IsExpanded)
            {
                foreach (var file in files)
                {
                    AddFileRows(file, 1, Passes, rows);
                }
            }
        }

        foreach (var sub in folder.FolderList)
        {
            AddFileFolderRows(sub, onlyAlerts, rows);
        }
    }

    /// <summary>
    /// A file row, then (when open) the files converted from it, one level deeper. A file that does not pass is still shown when a file
    /// converted from it passes, so that one keeps its place under its source.
    /// </summary>
    private void AddFileRows(FileNode file, int depth, Func<FileNode, bool> passes, List<ListRow> rows)
    {
        if (!Shows(file, passes))
        {
            return;
        }

        rows.Add(new ListRow(file, depth));
        if (_allOpen || file.IsConvertedExpanded)
        {
            foreach (var child in Sort?.Apply(file.ConvertedList) ?? file.ConvertedList)
            {
                AddFileRows(child, depth + 1, passes, rows);
            }
        }
    }

    private static bool Shows(FileNode file, Func<FileNode, bool> passes) => passes(file) || file.ConvertedList.Exists(c => Shows(c, passes));

    private bool PassesFilter(FileNode file, bool onlyAlerts) =>
        (View != ListViewMode.WatchUpdates || file.IsNew || file.KeptInUpdates) && (!onlyAlerts || file.Alerts.HasIssues) && (Filter is null || Filter(file));

    private int CountScope(FolderNode folder, bool onlyAlerts, Dictionary<FolderNode, int> counts)
    {
        var count = 0;
        foreach (var sub in folder.FolderList)
        {
            count += CountScope(sub, onlyAlerts, counts);
        }

        foreach (var file in folder.OwnFiles)
        {
            count += PassesFilter(file, onlyAlerts) ? 1 : 0;
        }

        counts[folder] = count;
        return count;
    }

    private void AddScopedRows(FolderNode folder, int depth, bool onlyAlerts, Dictionary<FolderNode, int> counts, List<ListRow> rows)
    {
        if (counts[folder] == 0 && !(onlyAlerts && folder.Alerts.HasIssues))
        {
            return;
        }

        rows.Add(new ListRow(folder, depth));
        if (!_allOpen && !folder.IsExpanded)
        {
            return;
        }

        foreach (var sub in folder.FolderList)
        {
            AddScopedRows(sub, depth + 1, onlyAlerts, counts, rows);
        }

        foreach (var file in FilesInOrder(folder))
        {
            AddFileRows(file, depth + 1, f => PassesFilter(f, onlyAlerts), rows);
        }
    }

    private void AddRows(FolderNode folder, int depth, bool onlyAlerts, List<ListRow> rows)
    {
        if (onlyAlerts && folder.AlertCount == 0)
        {
            return;
        }

        rows.Add(new ListRow(folder, depth));
        if (!_allOpen && !folder.IsExpanded)
        {
            return;
        }

        foreach (var sub in folder.FolderList)
        {
            AddRows(sub, depth + 1, onlyAlerts, rows);
        }

        foreach (var file in FilesInOrder(folder))
        {
            AddFileRows(file, depth + 1, f => !onlyAlerts || f.Alerts.HasIssues, rows);
        }
    }

    /// <summary>Goes up at every check box change: the "Selected" view (decision R5-2) orders its rows by it, so it is built again when this moves.</summary>
    public long CheckVersion { get; private set; }

    private void SetFileChecked(FileNode file, bool isChecked)
    {
        if (file.IsChecked == isChecked)
        {
            return;
        }

        file.IsChecked = isChecked;
        CheckVersion++;
        var delta = isChecked ? 1 : -1;
        CheckedCount += delta;
        CheckedBytes += delta * file.Size;
        for (var f = file.Parent; f is not null; f = f.Parent)
        {
            f.CheckedCount += delta;
        }
    }

    private void CountProbeState(FileNode file, int delta)
    {
        if (file.ProbeState == MediaProbeState.Pending)
        {
            PendingProbeCount += delta;
        }
        else if (file.ProbeState == MediaProbeState.Failed)
        {
            FailedProbeCount += delta;
        }
        else if (file.ProbeState == MediaProbeState.TimedOut)
        {
            TimedOutProbeCount += delta;
        }
        else if (file.ProbeState == MediaProbeState.Stopped)
        {
            StoppedProbeCount += delta;
        }
        else if (file.ProbeState == MediaProbeState.NotAnalysed)
        {
            NotAnalysedProbeCount += delta;
        }
    }

    private void RemoveFile(FileNode file)
    {
        if (!_files.Remove(PathKey.Normalize(file.Path)))
        {
            return;
        }

        SetFileChecked(file, false);
        CountProbeState(file, -1);
        _newFiles.Remove(file);
        if (file.IsNew)
        {
            file.IsNew = false;
            NewFileCount--;
        }

        TotalBytes -= file.Size;
        if (file.Alerts.HasIssues)
        {
            AlertFileCount--;
        }

        var folder = file.Parent!;
        if (file.Source is { } source)
        {
            source.ConvertedList.Remove(file);
        }
        else
        {
            folder.FileList.Remove(file);
        }

        for (var f = folder; f is not null; f = f.Parent)
        {
            f.FileCount--;
            f.TotalBytes -= file.Size;
            f.AlertCount -= file.Alerts.HasIssues ? 1 : 0;
        }

        PruneEmpty(folder);
    }

    private void PruneEmpty(FolderNode? folder)
    {
        while (folder is not null && folder.FileCount == 0)
        {
            var parent = folder.Parent;
            _folders.Remove(PathKey.Normalize(folder.Path));
            if (parent is null)
            {
                _roots.Remove(folder);
            }
            else
            {
                parent.FolderList.Remove(folder);
                if (folder.Alerts.HasIssues)
                {
                    for (var f = parent; f is not null; f = f.Parent)
                    {
                        f.AlertCount--;
                    }
                }
            }

            folder = parent;
        }
    }

    private FolderNode GetOrCreateFolder(string folderPath, string rootPath)
    {
        if (_folders.TryGetValue(folderPath, out var existing))
        {
            return existing;
        }

        var ancestor = _roots.FirstOrDefault(r => IsSameOrAncestor(PathKey.Normalize(r.Path), folderPath));
        if (ancestor is null)
        {
            ancestor = CreateRoot(rootPath);
        }

        return CreateChain(ancestor, folderPath);
    }

    /// <summary>Creates a root; existing roots inside it become its subfolders (importing a parent of an already listed folder).</summary>
    private FolderNode CreateRoot(string rootPath)
    {
        var root = new FolderNode(rootPath, rootPath);
        root.Alerts = CheckFolderName(root, LastSegment(rootPath));
        root.AlertCount = root.Alerts.HasIssues ? 1 : 0;
        _folders[rootPath] = root;

        var nested = _roots.Where(r => IsSameOrAncestor(rootPath, PathKey.Normalize(r.Path))).ToList();
        InsertSorted(_roots, root);
        foreach (var old in nested)
        {
            _roots.Remove(old);
            Reattach(old, root);
        }

        return root;
    }

    /// <summary>Moves an old root (and its subtree) below a new root, recreating it as a normal subfolder.</summary>
    private void Reattach(FolderNode oldRoot, FolderNode newRoot)
    {
        var files = EnumerateFiles(oldRoot).ToList();
        foreach (var folder in EnumerateFolders(oldRoot))
        {
            _folders.Remove(PathKey.Normalize(folder.Path));
        }

        // A file comes before the files converted from it: those follow their source's new folder
        foreach (var file in files)
        {
            var target = file.Source is { } source ? source.Parent! : CreateChain(newRoot, ParentOf(PathKey.Normalize(file.Path))!);
            file.Parent = target;
            if (file.Source is null)
            {
                InsertSorted(target.FileList, file);
            }

            for (var f = target; f is not null; f = f.Parent)
            {
                f.FileCount++;
                f.TotalBytes += file.Size;
                f.CheckedCount += file.IsChecked ? 1 : 0;
                f.AlertCount += file.Alerts.HasIssues ? 1 : 0;
            }
        }

        // Keep the expanded/collapsed state of folders that existed before.
        foreach (var folder in EnumerateFolders(oldRoot))
        {
            if (!folder.IsExpanded && _folders.TryGetValue(PathKey.Normalize(folder.Path), out var moved))
            {
                moved.IsExpanded = false;
            }
        }
    }

    private FolderNode CreateChain(FolderNode ancestor, string folderPath)
    {
        var ancestorKey = PathKey.Normalize(ancestor.Path);
        if (PathKey.Comparer.Equals(ancestorKey, folderPath))
        {
            return ancestor;
        }

        var current = ancestor;
        var relative = folderPath[ancestorKey.Length..].TrimStart('\\');
        foreach (var segment in relative.Split('\\', StringSplitOptions.RemoveEmptyEntries))
        {
            var childPath = current.Path.TrimEnd('\\') + "\\" + segment;
            var childKey = PathKey.Normalize(childPath);
            if (!_folders.TryGetValue(childKey, out var child))
            {
                child = new FolderNode(childPath, segment) { Parent = current };
                child.Alerts = CheckFolderName(child, segment);
                InsertSorted(current.FolderList, child);
                _folders[childKey] = child;
                if (child.Alerts.HasIssues)
                {
                    for (var f = child; f is not null; f = f.Parent)
                    {
                        f.AlertCount++;
                    }
                }
            }

            current = child;
        }

        return current;
    }

    private void Recheck(FolderNode folder, IReadOnlyDictionary<ListNode, FilenameCheckResult>? known = null)
    {
        var name = folder.IsRoot ? LastSegment(PathKey.Normalize(folder.Path)) : folder.Name;
        folder.Alerts = known?.GetValueOrDefault(folder) ?? CheckFolderName(folder, name);
        folder.AlertCount = folder.Alerts.HasIssues ? 1 : 0;
        foreach (var sub in folder.FolderList)
        {
            Recheck(sub, known);
            folder.AlertCount += sub.AlertCount;
        }

        foreach (var file in folder.OwnFiles)
        {
            file.Alerts = known?.GetValueOrDefault(file) ?? CheckName(file);
            if (file.Alerts.HasIssues)
            {
                folder.AlertCount++;
                AlertFileCount++;
            }
        }
    }

    private FilenameCheckResult CheckName(FileNode file) => _checker.Check(file.Name, file.Path);

    private FilenameCheckResult CheckFolderName(FolderNode folder, string? name) =>
        _rules.CheckFolderNames && !string.IsNullOrEmpty(name) ? _checker.Check(name, folder.Path) : FilenameCheckResult.None;

    private static IEnumerable<FileNode> EnumerateFiles(FolderNode folder)
    {
        foreach (var sub in folder.FolderList)
        {
            foreach (var file in EnumerateFiles(sub))
            {
                yield return file;
            }
        }

        foreach (var file in folder.FileList.SelectMany(f => f.SelfAndConverted()))
        {
            yield return file;
        }
    }

    private static IEnumerable<FolderNode> EnumerateFolders(FolderNode folder)
    {
        yield return folder;
        foreach (var sub in folder.FolderList)
        {
            foreach (var f in EnumerateFolders(sub))
            {
                yield return f;
            }
        }
    }

    private static void InsertSorted<T>(List<T> list, T node)
        where T : ListNode
    {
        var index = list.BinarySearch(node, NodeNameComparer.Instance);
        list.Insert(index < 0 ? ~index : index, node);
    }

    /// <summary>True when <paramref name="ancestor"/> equals <paramref name="path"/> or contains it (both normalised keys).</summary>
    public static bool IsSameOrAncestor(string ancestor, string path)
    {
        if (PathKey.Comparer.Equals(ancestor, path))
        {
            return true;
        }

        var prefix = ancestor.EndsWith('\\') ? ancestor : ancestor + "\\";
        return path.StartsWith(prefix, StringComparison.OrdinalIgnoreCase);
    }

    private static string? ParentOf(string key)
    {
        var index = key.LastIndexOf('\\');
        if (index <= 0)
        {
            return null;
        }

        var parent = key[..index];
        if (parent.StartsWith(@"\\", StringComparison.Ordinal) && parent.Count(c => c == '\\') < 3)
        {
            return null; // "\\server\file" has no share
        }

        return PathKey.Normalize(parent.Length == 2 && parent[1] == ':' ? parent + "\\" : parent);
    }

    private static string FileNameOf(string key) => key[(key.LastIndexOf('\\') + 1)..];

    internal static string? LastSegment(string key)
    {
        var trimmed = key.TrimEnd('\\');
        var segments = trimmed.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        // A drive root ("D:") or a bare share ("\\server\share") has no folder name of its own to check.
        if (segments.Length <= 1 || (trimmed.StartsWith(@"\\", StringComparison.Ordinal) && segments.Length <= 2))
        {
            return null;
        }

        return segments[^1];
    }

    private sealed class NodeNameComparer : IComparer<ListNode>
    {
        public static NodeNameComparer Instance { get; } = new();

        public int Compare(ListNode? x, ListNode? y) => NaturalNameComparer.Instance.Compare(x?.Name, y?.Name);
    }
}
