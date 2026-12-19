using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Settings;

/// <summary>
/// Everything the app remembers between sessions (spec/10). Saved automatically, never edited by hand.
/// Add new members with safe defaults: a missing JSON property keeps the default, so additive changes need no migration.
/// Breaking changes bump <see cref="CurrentVersion"/> and add a step to <see cref="SettingsMigrations"/>.
/// </summary>
public sealed record AppSettings
{
    public const int CurrentVersion = 1;

    public int Version { get; init; } = CurrentVersion;

    public UiSettings Ui { get; init; } = new();

    public MapBuilderSettings MapBuilder { get; init; } = new();

    /// <summary>Accepted file types (spec/30).</summary>
    public ImportSettings Import { get; init; } = new();

    /// <summary>Filename alert criteria (spec/45).</summary>
    public FilenameAlertRules FilenameAlerts { get; init; } = new();

    /// <summary>Servers with saved credentials; passwords are NOT here (spec/30).</summary>
    public NetworkShareSettings NetworkShares { get; init; } = new();

    /// <summary>Saved filters of the Files page (spec/30).</summary>
    public FilterSettings Filters { get; init; } = new();

    /// <summary>Rules that colour matching values in the list (spec/40).</summary>
    public HighlightSettings Highlight { get; init; } = new();

    /// <summary>Settings > Players and MediaInfo (spec/50).</summary>
    public PlayerSettings Players { get; init; } = new();

    /// <summary>The Render Queue panel: targets, options, output rules, parallel jobs (spec/60).</summary>
    public ConversionSettings Conversion { get; init; } = new();

    /// <summary>Settings > Notifications: completion sounds of the Render Queue (spec/60).</summary>
    public NotificationSettings Notifications { get; init; } = new();

    /// <summary>Watched folders and the cache of their analysis (spec/30 "Watch folders").</summary>
    public WatchSettings Watch { get; init; } = new();

    /// <summary>Settings > Versioning: how the Versioning button finds the versions of a file and which ones it checks (decision R5-2).</summary>
    public VersioningSettings Versioning { get; init; } = new();

    /// <summary>The Timecoder page: the last values of its fields (spec/58).</summary>
    public TimecoderSettings Timecoder { get; init; } = new();

    /// <summary>The Slideshow Builder page: sequence, output, folder and named presets (spec/57, decision M5e-5).</summary>
    public SlideshowSettings Slideshow { get; init; } = new();

    /// <summary>The Cutter page: joins, export and output values (spec/59, decision M5f-7).</summary>
    public CutterSettings Cutter { get; init; } = new();

    /// <summary>The minigame: the state its game keeps (spec/90, decisions M6-8, M6-12).</summary>
    public MinigameSettings Minigame { get; init; } = new();

    /// <summary>Settings > Storage: analysis results are kept between sessions (spec/40). Off by default.</summary>
    public bool SaveAnalysisCache { get; init; }

    /// <summary>
    /// Settings > Storage: conversions and Display Builder saves may replace an existing file, after the usual question (decisions R2-1 (3),
    /// R2-3). Off by default: an existing file is never replaced, the new file gets a free numbered name. Never the source of a running or queued
    /// conversion.
    /// </summary>
    public bool AllowOverwritingFiles { get; init; }

    public static AppSettings Defaults { get; } = new();
}

/// <summary>Window and layout state.</summary>
public sealed record UiSettings
{
    public const double MinConversionPanelHeight = 120;
    public const double MaxConversionPanelHeight = 2000;
    public const double MinMinigameWidth = 320;
    public const double MaxMinigameWidth = 900;
    public const double DefaultMinigameWidth = 400;

    /// <summary>Height of the bottom conversion panel in device-independent pixels (spec/20).</summary>
    public double ConversionPanelHeight { get; init; } = 280;

    public bool ConversionPanelExpanded { get; init; }

    /// <summary>Sidebar shown as a narrow icon rail (spec/20); default expanded.</summary>
    public bool SidebarCollapsed { get; init; }


    /// <summary>Width of the minigame panel (spec/90).</summary>
    public double MinigameWidth { get; init; } = DefaultMinigameWidth;

    /// <summary>Files page switch "File folders only": the list shows only the folders that directly contain files (spec/30).</summary>
    [System.Text.Json.Serialization.JsonIgnore(Condition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingDefault)]
    public bool FileFoldersOnly { get; init; }

    /// <summary>Files page: the view of the list (spec/30). A file saved with the old <see cref="FileFoldersOnly"/> switch on opens in File folders.</summary>
    public Listing.ListViewMode ListView { get; init; }

    /// <summary>Files page switch "Toolbar" is off: the row with the functions is closed (spec/30). Saved as "hide" so that a missing key means open: the generated reader gives a missing init property its type default, not the initializer.</summary>
    public bool HideFunctionsToolbar { get; init; }

    /// <summary>Files page: the Watch folders panel is open (spec/30, decision R1-7b).</summary>
    public bool ShowWatchPanel { get; init; }

    /// <summary>Files page: the Actions column is closed to its Convert icon (decision M4b-8). A missing key means open.</summary>
    public bool CollapseActions { get; init; }

    /// <summary>Files page: the order chosen on the column titles (spec/30); null = natural order of the names.</summary>
    public Listing.ListSort? Sort { get; init; }

    /// <summary>Theme colour of the sidebar artwork (spec/25).</summary>
    public ThemeSettings Theme { get; init; } = new();

    /// <summary>Settings page sections the user collapsed (section ids such as "appearance"); all other sections are open.</summary>
    public Collections.EquatableArray<string> CollapsedSettingsSections { get; init; }

    /// <summary>Columns of the file list: shown or not, width (spec/40). Empty = defaults.</summary>
    public Collections.EquatableArray<ColumnSetting> Columns { get; init; } = ListColumns.Defaults;

    /// <summary>Right click on a title > Lock here: this column and the ones at its left do not scroll sideways (decision M5-12); null = none.</summary>
    public ListColumn? LockedColumn { get; init; }

    /// <summary>Right click on a title > Lock Right: this column and the ones at its right stay at the right edge (decision R5-2); null = none.</summary>
    public ListColumn? LockedRightColumn { get; init; }

    /// <summary>Log panel layout (spec/70 "Log panel").</summary>
    public LogPanelSettings LogPanel { get; init; } = new();
}

/// <summary>Log panel: its share of the main area when docked at the top, or its own window when detached.</summary>
public sealed record LogPanelSettings
{
    public const double MinDockedFraction = 0.1;
    public const double MaxDockedFraction = 0.9;
    public const double MinWindowSize = 320;
    public const double MaxWindowSize = 10000;

    /// <summary>Share of the main area (above the page) the docked panel takes; default a quarter (user 2026-11-04).</summary>
    public double DockedFraction { get; init; } = 0.25;

    /// <summary>Shown in its own window instead of above the page.</summary>
    public bool Detached { get; init; }

    public double WindowWidth { get; init; } = 900;

    public double WindowHeight { get; init; } = 500;

    /// <summary>Last position of the log window in screen pixels; null = centred on the main window.</summary>
    public int? WindowX { get; init; }

    public int? WindowY { get; init; }

    /// <summary>Out-of-range or broken values become safe ones.</summary>
    public LogPanelSettings Normalized() => this with
    {
        DockedFraction = double.IsFinite(DockedFraction) ? Math.Clamp(DockedFraction, MinDockedFraction, MaxDockedFraction) : 0.25,
        WindowWidth = double.IsFinite(WindowWidth) ? Math.Clamp(WindowWidth, MinWindowSize, MaxWindowSize) : 900,
        WindowHeight = double.IsFinite(WindowHeight) ? Math.Clamp(WindowHeight, MinWindowSize, MaxWindowSize) : 500,
    };
}

/// <summary>Theme colour of the sidebar artwork (spec/25): the Windows accent colour (default) or a custom colour.</summary>
public sealed record ThemeSettings
{
    public ThemeColorMode Mode { get; init; } = ThemeColorMode.WindowsAccent;

    /// <summary>Custom colour as <c>#RRGGBB</c>; kept when following the Windows accent so switching back restores it.</summary>
    public string CustomColor { get; init; } = ThemeColors.Fallback.ToHex();

    /// <summary>The custom colour, or the fallback colour if the stored text is not a valid <c>#RRGGBB</c>.</summary>
    public Rgb GetCustomColor() => Rgb.TryParseHex(CustomColor, out var color) ? color : ThemeColors.Fallback;
}

public enum ThemeColorMode
{
    WindowsAccent,
    Custom,
}

/// <summary>Map Builder page (spec/55, spec/56): the Display Builder displays, the Screen Builder layout and the user projector presets.</summary>
public sealed record MapBuilderSettings
{
    /// <summary>The custom colours of the Windows colour dialog (16, like the dialog).</summary>
    public const int CustomColorCount = 16;

    /// <summary>Most user projector presets kept.</summary>
    public const int MaxProjectorPresets = 100;

    public MapBuilderTab LastTab { get; init; } = MapBuilderTab.Display;

    /// <summary>
    /// The Display Builder displays and shared settings as they were last left. The single-wall layout of checkpoint 1 ("display"), the named layouts and the
    /// panel presets of M5b-3 are not read any more (decision M5b-4, never released).
    /// </summary>
    public Pixelmap.LedCanvasLayout DisplayCanvas { get; init; } = new();

    /// <summary>The Screen Builder layout as it was last left (spec/56, decision M5c-1: no named layouts).</summary>
    public Pixelmap.ScreenLayout ScreenCanvas { get; init; } = new();

    /// <summary>Projector resolutions saved by the user (spec/56), landscape, without the built-in ones.</summary>
    public Collections.EquatableArray<Pixelmap.ProjectorPreset> ProjectorPresets { get; init; }

    /// <summary>The folder of the last PNG export (start of the save and folder dialogs).</summary>
    public string? ExportFolder { get; init; }

    /// <summary>The folder of the last logo opened.</summary>
    public string? LogoFolder { get; init; }

    /// <summary>The 16 custom colours of the colour dialog as #RRGGBB (none saved yet = empty; otherwise 16, missing ones white).</summary>
    public Collections.EquatableArray<string> CustomColors { get; init; }

    /// <summary>Missing parts get their defaults, bad values are repaired.</summary>
    public MapBuilderSettings Normalized() => this with
    {
        LastTab = Enum.IsDefined(LastTab) ? LastTab : MapBuilderTab.Display,
        DisplayCanvas = Pixelmap.LedCanvas.Normalize(DisplayCanvas),
        ScreenCanvas = Pixelmap.ScreenCanvas.Normalize(ScreenCanvas),
        ProjectorPresets = [.. ProjectorPresets.Where(p => p is not null && p.Width is >= Pixelmap.PatternScene.MinSide and <= Pixelmap.PatternScene.MaxSide
            && p.Height is >= Pixelmap.PatternScene.MinSide and <= Pixelmap.PatternScene.MaxSide).Distinct().Take(MaxProjectorPresets)],
        ExportFolder = string.IsNullOrWhiteSpace(ExportFolder) ? null : ExportFolder,
        LogoFolder = string.IsNullOrWhiteSpace(LogoFolder) ? null : LogoFolder,
        CustomColors = CustomColors.Count == 0 ? CustomColors : [.. Enumerable.Range(0, CustomColorCount)
            .Select(i => i < CustomColors.Count && Pixelmap.PatternColor.TryParse(CustomColors[i], out var c) ? c.ToHex() : "#FFFFFF")],
    };
}

public enum MapBuilderTab
{
    Display,
    Screen,
}
