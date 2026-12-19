using CommunityToolkit.Mvvm.ComponentModel;

namespace SeekAndDecode.App.ViewModels;

/// <summary>A page shown in the main area when its sidebar item is selected (spec/20).</summary>
public abstract class PageViewModel : ObservableObject
{
    public abstract string Title { get; }
}

/// <summary>One entry of the left sidebar.</summary>
public sealed partial class SidebarItem : ObservableObject
{
    private readonly Action<SidebarItem> _onSelected;

    public SidebarItem(string title, string iconData, PageViewModel page, Action<SidebarItem> onSelected, IReadOnlyList<SidebarSubItem>? subItems = null)
    {
        Title = title;
        IconData = iconData;
        Page = page;
        _onSelected = onSelected;
        SubItems = subItems ?? [];
    }

    public string Title { get; }

    /// <summary>Stroke geometry (24 x 24 box) of the icon.</summary>
    public string IconData { get; }

    public PageViewModel Page { get; }

    /// <summary>Actions shown under the item while it is selected.</summary>
    public IReadOnlyList<SidebarSubItem> SubItems { get; }

    public bool ShowSubItems => IsSelected && SubItems.Count > 0;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ShowSubItems))]
    public partial bool IsSelected { get; set; }

    partial void OnIsSelectedChanged(bool value)
    {
        if (value)
        {
            _onSelected(this);
        }
    }
}

/// <summary>Own simple stroke icons (no third-party icon set).</summary>
public static class SidebarIcons
{
    public const string Files = "M8,6 H20 M8,12 H20 M8,18 H20 M4,6 H4.01 M4,12 H4.01 M4,18 H4.01";
    /// <summary>A frame with a play mark, and the next frames behind it.</summary>
    public const string Slideshow = "M3,4 H16 V20 H3 Z M7.5,9 L12,12 L7.5,15 Z M19,6 V18 M22,8 V16";

    /// <summary>A pair of scissors.</summary>
    public const string Cutter = "M3,6 A3,3 0 1 0 9,6 A3,3 0 1 0 3,6 M3,18 A3,3 0 1 0 9,18 A3,3 0 1 0 3,18 M8.2,8 L21,19 M8.2,16 L21,5";

    /// <summary>The square wave of a timecode signal.</summary>
    public const string Timecoder = "M2,20 V4 H7 V20 H12 V4 H14 V20 H16 V4 H22";

    /// <summary>Timecoder > Generate: a square wave and a plus.</summary>
    public const string TimecodeGenerate = "M2,17 H5 V9 H9 V17 H12 V9 H14 M19,6 V14 M15,10 H23";

    /// <summary>Timecoder > Read: a square wave under a magnifying glass.</summary>
    public const string TimecodeRead = "M2,17 H5 V9 H9 V17 H11 M13,10 A4,4 0 1 0 21,10 A4,4 0 1 0 13,10 M20,13 L23,16";

    /// <summary>Arrow heads without a stem on the conversion panel button (user 2026-11-05): up shows it, down hides it.</summary>
    public const string ChevronUp = "M5,15 L12,8 L19,15";

    public const string ChevronDown = "M5,9 L12,16 L19,9";

    public const string MapBuilder = "M4,4 H10 V10 H4 Z M14,4 H20 V10 H14 Z M4,14 H10 V20 H4 Z M14,14 H20 V20 H14 Z";
    public const string Settings = "M4,6 H12 M16,6 H20 M14,4 V8 M4,12 H6 M10,12 H20 M8,10 V14 M4,18 H14 M18,18 H20 M16,16 V20";
    public const string Diagnostics = "M2,12 H7 L9.5,5 L14.5,19 L17,12 H22";

    /// <summary>Minigame: a die with five dots (spec/90).</summary>
    public const string Minigame = "M6,4 H18 A2,2 0 0 1 20,6 V18 A2,2 0 0 1 18,20 H6 A2,2 0 0 1 4,18 V6 A2,2 0 0 1 6,4 Z M8.5,8.5 L8.6,8.6 M15.5,8.5 L15.6,8.6 M12,12 L12.1,12.1 M8.5,15.5 L8.6,15.6 M15.5,15.5 L15.6,15.6";

    /// <summary>An open book.</summary>
    public const string Guide = "M3,5 C6,4 9,4 12,6 C15,4 18,4 21,5 V19 C18,18 15,18 12,20 C9,18 6,18 3,19 Z M12,6 V20";

    /// <summary>A bug: body, head and legs.</summary>
    public const string BugReport = "M8,9 H16 V15 A4,4 0 0 1 8,15 Z M9,9 A3,3 0 0 1 15,9 M12,9 V19 M4,11 H8 M16,11 H20 M4,17 L8,15 M20,17 L16,15 M9,5 L10,6.5 M15,5 L14,6.5";

    /// <summary>A magnifier.</summary>
    public const string Search = "M16,10 A6,6 0 1 1 4,10 A6,6 0 1 1 16,10 M14.5,14.5 L20,20";

    /// <summary>A row of buttons under a bar.</summary>
    public const string FunctionsToolbar = "M3,5 H21 M3,11 H9 V17 H3 Z M15,11 H21 V17 H15 Z";

    // The buttons of the Files and Conversion Toolbar (decision M6-7): icon only, the name in the tooltip

    /// <summary>Rename: a name field with the text cursor in it.</summary>
    public const string Rename = "M11,7 H3 V17 H11 M19,7 H21 V17 H19 M15,4 V20 M13,4 H17 M13,20 H17 M6,12 H9";

    /// <summary>Versioning: versions stacked on each other.</summary>
    public const string Versioning = "M12,3 L21,8 L12,13 L3,8 Z M3,12 L12,17 L21,12 M3,16 L12,21 L21,16";

    /// <summary>Convert: the two arrows of the Convert jobs of the Render Queue.</summary>
    public const string Convert = "M4,8 H18 M14,4 L18,8 L14,12 M20,16 H6 M10,12 L6,16 L10,20";

    /// <summary>Copy to...: two sheets, as on the Copy jobs.</summary>
    public const string Copy = "M3,8 H15 V20 H3 Z M8,4 H21 V16";

    /// <summary>Move to...: an arrow into a folder.</summary>
    public const string Move = "M3,6 H10 L12,8 H21 V19 H3 Z M7,13.5 H16 M13,10.5 L16,13.5 L13,16.5";

    /// <summary>Compare frames: two pictures side by side.</summary>
    public const string Compare = "M2,6 H11 V18 H2 Z M13,6 H22 V18 H13 Z M4,15 L6.5,11.5 L9,15 M15,15 L17.5,11.5 L20,15";

    /// <summary>Analyse selected: a lens over a signal.</summary>
    public const string Analyse = "M16,10 A6,6 0 1 1 4,10 A6,6 0 1 1 16,10 M14.5,14.5 L20,20 M6,10 H7.5 L8.75,7.5 L11.25,12.5 L12.5,10 H14";

    /// <summary>Remove from list: lines of a list and a cross (nothing is deleted from the disk, so no bin).</summary>
    public const string RemoveFromList = "M3,6 H15 M3,12 H11 M3,18 H9 M15,13 L21,19 M21,13 L15,19";

    /// <summary>A warning triangle, like the mark of a name with alerts.</summary>
    public const string NameAlerts = "M12,4 L22,20 H2 Z M12,10 V15 M12,17.5 V17.6";

    /// <summary>An open eye: Watch folders in the sidebar, and a watched folder that is Watching in the list (spec/30).</summary>
    public const string WatchEye = "M2,12 C5,6.5 19,6.5 22,12 C19,17.5 5,17.5 2,12 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12";

    /// <summary>A crossed-out eye: a watched folder that is Stopped.</summary>
    public const string WatchEyeStopped = "M2,12 C5,6.5 19,6.5 22,12 C19,17.5 5,17.5 2,12 Z M15,12 A3,3 0 1 1 9,12 A3,3 0 1 1 15,12 M4,4 L20,20";

    /// <summary>An hourglass: a file of a watched folder still being copied.</summary>
    public const string Hourglass = "M6,3 H18 M6,21 H18 M7,3 C7,9 17,9 17,12 C17,15 7,15 7,21 M17,3 C17,9 7,9 7,12 C7,15 17,15 17,21";

    /// <summary>Two arrows in a circle: Refresh of a watched folder.</summary>
    public const string Refresh = "M20,11 A8,8 0 0 0 5.5,6.5 L4,8 M4,3 V8 H9 M4,13 A8,8 0 0 0 18.5,17.5 L20,16 M20,21 V16 H15";

    /// <summary>A bin: Remove of a watched folder.</summary>
    public const string Remove = "M4,6 H20 M9,6 V4 H15 V6 M6,6 L7,21 H17 L18,6 M10,10 V17 M14,10 V17";

    /// <summary>Sidebar collapse/expand button: a window with a side panel.</summary>
    public const string Toggle = "M3,5 H21 V19 H3 Z M9,5 V19";

    /// <summary>A file with a folded corner, the same as the file rows of the list.</summary>
    public const string ImportFiles = "M6,3 H14 L19,8 V21 H6 Z M14,3 V8 H19";

    /// <summary>A folder, the same as the folder rows of the list.</summary>
    public const string ImportFolder = "M3,7 V19 H21 V9 H12 L10,7 Z";

    /// <summary>Import path: a text icon, the start of a network path.</summary>
    public const string ImportPathText = "\\\\";

    /// <summary>A wall of LED panels on a stand.</summary>
    public const string DisplayBuilder = "M3,4 H21 V16 H3 Z M3,10 H21 M9,4 V16 M15,4 V16 M12,16 V20 M8,20 H16";

    /// <summary>A projector with its lens.</summary>
    public const string ScreenBuilder = "M3,8 H21 V16 H3 Z M14,12 A2,2 0 1 1 18,12 A2,2 0 1 1 14,12 M6,11 H10 M6,16 V19 M18,16 V19";
}

/// <summary>
/// An action shown under its sidebar item only while that item is selected (spec/20): the Files imports, the two Pixelmap Builder tools.
/// The icon is a stroke geometry or, when there is none, a short text.
/// </summary>
public sealed partial class SidebarSubItem : ObservableObject
{
    public SidebarSubItem(string title, string tip, System.Windows.Input.ICommand command, string? iconData = null, string? iconText = null)
    {
        Title = title;
        Tip = tip;
        Command = command;
        IconData = iconData;
        IconText = iconText;
    }

    public string Title { get; }

    /// <summary>Tooltip: what the action does.</summary>
    public string Tip { get; }

    public System.Windows.Input.ICommand Command { get; }

    public string? IconData { get; }

    public string? IconText { get; }

    /// <summary>A line between groups, not a button.</summary>
    public bool IsSeparator { get; private init; }

    public static SidebarSubItem Separator() => new("", "", new CommunityToolkit.Mvvm.Input.RelayCommand(() => { })) { IsSeparator = true };

    public bool HasIconData => IconData is not null;

    public bool HasIconText => IconData is null && IconText is not null;

    /// <summary>The sub-page now shown (Display or Screen Builder); always false for one-off actions such as the imports.</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>A button that stays lit while what it controls is on (user 2026-11-06): the Toolbar row, Name alerts.</summary>
    [ObservableProperty]
    public partial bool IsLit { get; set; }

    /// <summary>A count on the button (Watch folders: the new files not seen yet); empty = none.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasBadge))]
    public partial string Badge { get; set; } = "";

    public bool HasBadge => Badge.Length > 0;
}
