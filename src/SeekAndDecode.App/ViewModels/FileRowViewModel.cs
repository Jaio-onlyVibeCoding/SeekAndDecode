using System.Collections.Concurrent;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.App.Services;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// One visible line of the file list (spec/30): a folder node or a file row. Created for a <see cref="ListRow"/> and reused
/// while the row stays visible; <see cref="Refresh"/> pulls the changing values (check state, sizes, alerts) from the node.
/// </summary>
public sealed partial class FileRowViewModel : ObservableObject
{
    public const double IndentStep = 18;

    public static readonly IBrush RejectedBrush = new ImmutableSolidColorBrush(Color.Parse(HighlightSettings.RejectedRowColor));

    private static readonly ConcurrentDictionary<string, IBrush> GroupBrushes = new(StringComparer.OrdinalIgnoreCase);

    private readonly Action<FileRowViewModel, bool> _setChecked;
    private readonly Action<FileRowViewModel> _toggleExpanded;
    private readonly Func<HighlightMatcher> _highlights;
    private readonly Func<AcceptedMatcher> _accepted;
    private readonly Func<ExternalToolsSnapshot> _tools;
    private PlayerAction? _player;
    private AcceptedResult? _acceptedResult;

    public FileRowViewModel(ListRow row, Action<FileRowViewModel, bool> setChecked, Action<FileRowViewModel> toggleExpanded, Func<HighlightMatcher> highlights, Func<AcceptedMatcher> accepted, Func<ExternalToolsSnapshot> tools)
    {
        _tools = tools;
        Row = row;
        _setChecked = setChecked;
        _toggleExpanded = toggleExpanded;
        _highlights = highlights;
        _accepted = accepted;
        Refresh();
    }

    public ListRow Row { get; }

    public ListNode Node => Row.Node;

    public bool IsFolder => Node is FolderNode;

    public bool IsFile => Node is FileNode;

    /// <summary>A section of the "By group" view.</summary>
    public bool IsGroup => Node is GroupNode;

    /// <summary>A folder, a section, or a file with converted files under it: its arrow opens and closes it.</summary>
    public bool IsExpandable => !IsFile || HasConverted;

    /// <summary>The file has converted files under it (spec/30).</summary>
    [ObservableProperty]
    public partial bool HasConverted { get; private set; }

    /// <summary>A file made by a conversion, shown under its source.</summary>
    public bool IsConverted => Node is FileNode { IsConverted: true };

    /// <summary>A file row that is not a converted one: the plain file icon.</summary>
    public bool IsPlainFile => Node is FileNode { IsConverted: false };

    /// <summary>The target of the conversion, e.g. "HAP Q".</summary>
    public string ConversionTag => (Node as FileNode)?.ConversionTag ?? "";

    public string ConversionTip => Node is FileNode { Source: { } source } file
        ? $"Converted to {file.ConversionTag} from {source.Name}" + Environment.NewLine + file.Path
        : "";

    /// <summary>The line on the left that ties a converted row to its source, half a step left of the row's own icons.</summary>
    public Avalonia.Thickness ConnectorMargin => new(Math.Max(0, (Row.Depth - 1) * IndentStep) + 8, 0, 0, 0);

    /// <summary>The colour in the title of a section; a section without one shows an empty box.</summary>
    public IBrush GroupSwatch => Node is GroupNode { Color: { } color } ? new ImmutableSolidColorBrush(Color.Parse(color)) : Brushes.Transparent;

    /// <summary>The folder's own name in the "File folders only" view (the tooltip has the full path), otherwise the node's name.</summary>
    public string Name => Row.DirectFilesOnly && Node is FolderNode folder ? folder.ShortName : Node.Name;

    public string FullPath => Node.Path;

    /// <summary>Left margin of the name cell: one step per level.</summary>
    public Avalonia.Thickness Indent => new(Row.Depth * IndentStep, 0, 0, 0);

    public string KindText => Node switch
    {
        FileNode file => file.Kind.ToString(),
        GroupNode => "Group",
        _ => "Folder",
    };

    [ObservableProperty]
    public partial bool? IsChecked { get; private set; }

    [ObservableProperty]
    public partial bool IsExpanded { get; private set; }

    [ObservableProperty]
    public partial string SizeText { get; private set; } = "";

    [ObservableProperty]
    public partial string SizeTip { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasAlerts { get; private set; }

    [ObservableProperty]
    public partial string AlertTip { get; private set; } = "";

    [ObservableProperty]
    public partial IReadOnlyList<NameRun> NameRuns { get; private set; } = [];

    /// <summary>Check box value set by the user (two-way binding). A click on a mixed folder checks everything.</summary>
    public bool? CheckBoxValue
    {
        get => IsChecked;
        set => _setChecked(this, value ?? true);
    }

    /// <summary>The name is being edited in the list (spec/35).</summary>
    [ObservableProperty]
    public partial bool IsEditing { get; set; }

    /// <summary>The name typed while editing.</summary>
    [ObservableProperty]
    public partial string EditName { get; set; } = "";

    /// <summary>"2/5" next to a partly checked folder (checked files / files); empty otherwise.</summary>
    [ObservableProperty]
    public partial string CheckCountText { get; private set; } = "";

    [ObservableProperty]
    public partial string CheckCountTip { get; private set; } = "";

    public string ExpandTip => (IsExpanded ? "Collapse " : "Expand ") + (IsGroup ? "group" : IsFile ? "converted files" : "folder");

    /// <summary>Changes when the values of the cells changed: the row cells draw again.</summary>
    [ObservableProperty]
    public partial int CellsVersion { get; private set; }

    /// <summary>The analysis failed: the Name cell shows a red icon with the reason.</summary>
    [ObservableProperty]
    public partial bool HasProbeError { get; private set; }

    /// <summary>No answer in time: its own icon, as the file may be fine and only slow.</summary>
    [ObservableProperty]
    public partial bool HasProbeTimeout { get; private set; }

    [ObservableProperty]
    public partial string ProbeErrorTip { get; private set; } = "";

    /// <summary>A file added by a reading of a watched folder and not seen yet (spec/30 "Watch folders"): a bar in the theme colour.</summary>
    [ObservableProperty]
    public partial bool IsNewFile { get; private set; }

    /// <summary>Versioning found another file of the set with the same number (requests 6): an alert next to the name.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasVersionTwin))]
    public partial string VersionTwinTip { get; private set; } = "";

    public bool HasVersionTwin => VersionTwinTip.Length > 0;

    /// <summary>A file of a watched folder that may still be being copied: an hourglass, analysed once stable.</summary>
    [ObservableProperty]
    public partial bool IsSettling { get; private set; }

    public string SettlingTip => "Still being copied: it is analysed once its size stays the same.";

    /// <summary>The ID of the watched folder ("1"), in a small square at the bottom right of its eye (decision R2-5).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(WatchTip))]
    public partial string WatchIdText { get; private set; } = "";

    /// <summary>The folder is watched: an open eye while Watching, a crossed-out eye while Stopped.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasWatchEye), nameof(IsWatchingEye), nameof(IsStoppedEye), nameof(WatchTip))]
    public partial FolderWatchState WatchState { get; private set; }

    public bool HasWatchEye => WatchState != FolderWatchState.None;

    public bool IsWatchingEye => WatchState == FolderWatchState.Watching;

    public bool IsStoppedEye => WatchState == FolderWatchState.Stopped;

    public string WatchTip => WatchState switch
    {
        FolderWatchState.Watching => $"Watched folder WF{WatchIdText}: Watching. New files appear by themselves.",
        FolderWatchState.Stopped => $"Watched folder WF{WatchIdText}: Stopped. Use Refresh in the Watch folders panel to read it again.",
        _ => "",
    };

    /// <summary>A subfolder of a watched folder that watches its subfolders (requests 6): a grey eye after the folder icon, no ID.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsInsideWatched), nameof(IsInsideWatching), nameof(IsInsideStopped), nameof(InsideWatchTip))]
    public partial FolderWatchState InsideWatchState { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(InsideWatchTip))]
    public partial int InsideWatchId { get; private set; }

    public bool IsInsideWatched => InsideWatchState != FolderWatchState.None;

    public bool IsInsideWatching => InsideWatchState == FolderWatchState.Watching;

    public bool IsInsideStopped => InsideWatchState == FolderWatchState.Stopped;

    public string InsideWatchTip => InsideWatchState switch
    {
        FolderWatchState.Watching => $"Inside watched folder WF{InsideWatchId}: Watching. Its new files appear by themselves.",
        FolderWatchState.Stopped => $"Inside watched folder WF{InsideWatchId}: Stopped.",
        _ => "",
    };

    /// <summary>What this row shows in a column. A folder has only its total size.</summary>
    public RowCell CellFor(ListColumn column)
    {
        if (Node is not FileNode file)
        {
            return column == ListColumn.Size ? new RowCell(SizeText, SizeTip, null) : new RowCell("", "", null);
        }

        var value = ListColumns.ReadFile(file, column);
        if (value.Text.Length == 0 && file.Media is not null && ListColumns.MediaFieldOf(column) is not null)
        {
            // Not waiting and not unreadable, which stay empty: the file really has no such value
            return new RowCell(ListColumns.MissingValue, ListColumns.MissingValueTip, null);
        }

        var rule = ListColumns.MediaFieldOf(column) is { } field && file.Media is { } media ? _highlights().RuleFor(media, field) : null;
        return rule is null
            ? new RowCell(value.Text, value.Tip, null)
            : new RowCell(value.Text, (value.Tip.Length > 0 ? value.Tip + Environment.NewLine : "") + "Highlighted by the rule: " + rule.Describe(), rule.Color);
    }

    /// <summary>The verdict of Accepted files. Asked only by the rows on screen: a long list stays fast when the rules change.</summary>
    private AcceptedResult AcceptedResult => _acceptedResult ??= Node is FileNode file ? _accepted().Evaluate(file.Media) : AcceptedResult.None;

    /// <summary>The verdict of Accepted files as the colour of the whole row, translucent so that the selection shows through.</summary>
    public IBrush RowBackground => AcceptedResult.Verdict switch
    {
        AcceptedVerdict.Accepted => GroupBrush(AcceptedResult.Group!.Color),
        AcceptedVerdict.Rejected => RejectedBrush,
        _ => Brushes.Transparent,
    };

    /// <summary>The path, then why the row has its colour; a section says what it holds.</summary>
    public string RowTip => Node is GroupNode group
        ? group.Tip
        : Node is FileNode { ProbeState: MediaProbeState.Stopped } ? FullPath + Environment.NewLine + "Analysis stopped: use Analyse again to read this file."
        : AcceptedResult.Reason.Length > 0 ? FullPath + Environment.NewLine + AcceptedResult.Reason : FullPath;

    /// <summary>The background of a row in the group of this colour. The same colour always gives the same brush.</summary>
    public static IBrush GroupBrush(string color) => GroupBrushes.GetOrAdd(color, c =>
    {
        var solid = Color.Parse(c);
        return new ImmutableSolidColorBrush(new Color(HighlightSettings.RowOpacity, solid.R, solid.G, solid.B));
    });

    /// <summary>The analysis, the rules or the alerts changed.</summary>
    public void RefreshCells()
    {
        _acceptedResult = null;
        OnPropertyChanged(nameof(RowBackground));
        OnPropertyChanged(nameof(RowTip));
        if (Node is FileNode file)
        {
            HasProbeError = file.ProbeState == MediaProbeState.Failed;
            HasProbeTimeout = file.ProbeState == MediaProbeState.TimedOut;
            OnPropertyChanged(nameof(CanInspectFrames));
            OnPropertyChanged(nameof(InspectFramesTip));
            OnPropertyChanged(nameof(CanSendToCutter));
            OnPropertyChanged(nameof(SendToCutterTip));
            ProbeErrorTip = file.ProbeError is { } error
                ? (HasProbeTimeout ? "Timeout:" : "This file could not be analysed:") + Environment.NewLine + error
                : "";
        }

        CellsVersion++;
    }

    /// <summary>The Actions column: Explorer, MediaInfo, Player and Convert on a file, only Explorer on a folder, nothing on a section of By group (spec/30).</summary>
    public bool HasExplorerAction => !IsGroup;

    public string ExplorerTip => IsFile ? "Show in Explorer" : "Open this folder in Explorer";

    private ToolAction MediaInfoAction => ExternalActions.MediaInfo(_tools().Players, _tools().Available);

    public bool CanOpenInMediaInfo => IsFile && MediaInfoAction.IsEnabled;

    public string MediaInfoTip => MediaInfoAction.Tip;

    /// <summary>Asked only by the rows on screen.</summary>
    public PlayerAction PlayerAction => _player ??= ExternalActions.Player(_tools().Players, _tools().Available, FullPath);

    public bool CanOpenInPlayer => IsFile && PlayerAction.IsEnabled;

    public string PlayerTip => IsFile ? PlayerAction.Tip : "";

    /// <summary>The Convert icon is lit while the file is the source of a job waiting or running in the Render Queue (decision M4b-8).</summary>
    [ObservableProperty]
    public partial bool IsInRenderQueue { get; set; }

    /// <summary>Inspect frames (spec/50): video and image files; audio has no picture.</summary>
    public bool CanInspectFrames => Node is FileNode file && SeekAndDecode.Core.Frames.FrameViewerTexts.Row(file.EffectiveKind).IsEnabled;

    public string InspectFramesTip => Node is FileNode file ? SeekAndDecode.Core.Frames.FrameViewerTexts.Row(file.EffectiveKind).Tip : "";

    public bool CanSendToCutter => Node is FileNode file && SeekAndDecode.Core.Cutter.CutterPage.Send(file.EffectiveKind).IsEnabled;

    public string SendToCutterTip => Node is FileNode file ? SeekAndDecode.Core.Cutter.CutterPage.Send(file.EffectiveKind).Tip : "";

    /// <summary>The settings of the players or what is installed changed.</summary>
    public void RefreshActions()
    {
        _player = null;
        OnPropertyChanged(nameof(CanOpenInMediaInfo));
        OnPropertyChanged(nameof(MediaInfoTip));
        OnPropertyChanged(nameof(CanOpenInPlayer));
        OnPropertyChanged(nameof(PlayerTip));
    }

    public void ToggleExpanded() => _toggleExpanded(this);

    /// <summary>Re-reads the node; raises change notifications only for values that changed.</summary>
    public void Refresh()
    {
        switch (Node)
        {
            case FileNode file:
                IsChecked = file.IsChecked;
                HasConverted = file.Converted.Count > 0;
                IsExpanded = file.IsConvertedExpanded;
                SizeText = SizeFormatter.Format(file.Size);
                SizeTip = SizeFormatter.FormatExact(file.Size);
                IsNewFile = file.IsNew;
                VersionTwinTip = file.VersionTwinTip;
                IsSettling = file.IsSettling;
                break;
            case FolderNode folder:
                // In the "File folders only" view the row stands for the folder's own files; subfolders have their own rows
                var direct = Row.DirectFilesOnly;
                var checkedCount = direct ? folder.DirectCheckedCount : folder.CheckedCount;
                var fileCount = direct ? folder.Files.Count : folder.FileCount;
                var bytes = direct ? folder.DirectBytes : folder.TotalBytes;
                var isMixed = checkedCount > 0 && checkedCount < fileCount;
                IsChecked = isMixed ? null : checkedCount > 0;
                IsExpanded = folder.IsExpanded;
                WatchState = folder.WatchState;
                WatchIdText = folder.WatchId > 0 ? folder.WatchId.ToString(System.Globalization.CultureInfo.InvariantCulture) : "";
                InsideWatchState = folder.InsideWatchState;
                InsideWatchId = folder.InsideWatchId;
                CheckCountText = isMixed ? $"{checkedCount}/{fileCount}" : "";
                CheckCountTip = isMixed ? $"{checkedCount} of {SizeFormatter.Count(fileCount, "file", "files")} checked" : "";
                SizeText = SizeFormatter.Format(bytes);
                SizeTip = $"{SizeFormatter.Count(fileCount, "file", "files")}, {SizeFormatter.FormatExact(bytes)}";
                break;
            case GroupNode group:
                var groupChecked = group.CheckedCount;
                var groupFiles = group.Files.Count;
                var groupMixed = groupChecked > 0 && groupChecked < groupFiles;
                IsChecked = groupMixed ? null : groupChecked > 0;
                IsExpanded = group.IsExpanded;
                CheckCountText = groupMixed ? $"{groupChecked}/{groupFiles}" : "";
                CheckCountTip = groupMixed ? $"{groupChecked} of {SizeFormatter.Count(groupFiles, "file", "files")} checked" : "";
                SizeText = SizeFormatter.Format(group.TotalBytes);
                SizeTip = $"{SizeFormatter.Count(groupFiles, "file", "files")}, {SizeFormatter.FormatExact(group.TotalBytes)}";

                // The Size column can be off: the title always tells how much the section holds
                var title = $"{group.Name} - {SizeFormatter.Count(groupFiles, "file", "files")} - {SizeText}";
                if (title != _lastGroupTitle)
                {
                    _lastGroupTitle = title;
                    NameRuns = [new NameRun(title, false)];
                }

                break;
        }

        var alerts = Node.Alerts;
        if (!ReferenceEquals(alerts, _lastAlerts))
        {
            _lastAlerts = alerts;
            HasAlerts = alerts.HasIssues;
            AlertTip = alerts.HasIssues ? "File name alerts:" + Environment.NewLine + alerts.Describe() : "";
            if (!IsGroup)
            {
                NameRuns = alerts.HasIssues ? alerts.GetRuns(Name) : [new NameRun(Name, false)];
            }

            RefreshCells();
        }

        if (SizeText != _lastSizeText)
        {
            _lastSizeText = SizeText;
            CellsVersion++;
        }
    }

    private FilenameCheckResult? _lastAlerts;
    private string _lastSizeText = "";
    private string _lastGroupTitle = "";

    partial void OnIsCheckedChanged(bool? value) => OnPropertyChanged(nameof(CheckBoxValue));

    partial void OnIsExpandedChanged(bool value) => OnPropertyChanged(nameof(ExpandTip));

    partial void OnHasConvertedChanged(bool value) => OnPropertyChanged(nameof(IsExpandable));
}
