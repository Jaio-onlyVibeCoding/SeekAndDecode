using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.App.Theme;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Core.BugReports;
using SeekAndDecode.Infrastructure.BugReports;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>Main window: menu, left sidebar, current page, status bar, error and About overlays (spec/20).</summary>
public sealed partial class MainWindowViewModel : ObservableObject, IErrorPresenter
{
    private readonly SettingsService _settings;
    private readonly IToolsService _tools;
    private readonly IShellLauncher _shell;
    private readonly AppDataLocation _location;
    private readonly SidebarSubItem _displayTool;
    private readonly SidebarSubItem _screenTool;
    private readonly SidebarSubItem _generateTool;
    private readonly SidebarSubItem _readTool;
    private int _extraErrors;

    public MainWindowViewModel(
        SettingsService settings, IToolsService tools, IShellLauncher shell, AppDataLocation location, SidebarThemeService sidebarTheme,
        FilesPageServices filesServices, IAppLog log, IBugReportStore bugReports, ILogFeed logFeed)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _location = location ?? throw new ArgumentNullException(nameof(location));
        SidebarTheme = sidebarTheme ?? throw new ArgumentNullException(nameof(sidebarTheme));

        Files = new FilesPageViewModel(settings, filesServices, log);
        MapBuilder = new MapBuilderPageViewModel(settings, log, filesServices.PatternExporter, filesServices.Pixelmap, filesServices.Shell);
        MapBuilder.Display.IsUsedByRenderQueue = Files.IsUsedByRenderQueue;
        MapBuilder.Display.FileReplaced = Files.FileReplaced;
        MapBuilder.Screen.IsUsedByRenderQueue = Files.IsUsedByRenderQueue;
        MapBuilder.Screen.FileReplaced = Files.FileReplaced;
        // The Slideshow Builder (spec/57): its items use the analysis of the Files list, its jobs go in the shared Render Queue
        Slideshow = new SlideshowPageViewModel(settings, Files, filesServices.Picker.PickFilesAsync, start => filesServices.Picker.PickExportFolderAsync(start, null),
            path => filesServices.Lister.GetEntry(path).Entry is { IsDirectory: true }, log,
            async hex =>
            {
                // The Windows colour dialog of the Display Builder, with the same 16 custom colours (decision M5e-8)
                if (filesServices.Pixelmap is not { } pixelmap)
                {
                    return null;
                }

                var (colour, custom) = await pixelmap.Dialogs.PickColorAsync(hex, settings.Current.MapBuilder.CustomColors);
                if (custom.Count > 0)
                {
                    settings.Update(s => s with { MapBuilder = s.MapBuilder with { CustomColors = [.. custom] } });
                }

                return colour;
            });
        Files.AddToSlideshow = Slideshow.AddPaths;
        Files.ShowSlideshow = () => Navigate(Slideshow);
        // The Cutter (spec/59): its file uses the analysis of the Files list, its jobs go in the shared Render Queue
        Cutter = new CutterPageViewModel(settings, Files, filesServices.Frames?.Frames, filesServices.Waveform, filesServices.Picker.PickMediaFileAsync,
            start => filesServices.Picker.PickExportFolderAsync(start, null), path => filesServices.Lister.GetEntry(path).Entry is { IsDirectory: true }, log,
            filesServices.Scrubber);
        Cutter.UsePlayer(filesServices.Shell, () => filesServices.ExternalTools.Current.Available);
        filesServices.ExternalTools.Changed += (_, _) => Avalonia.Threading.Dispatcher.UIThread.Post(Cutter.PlayerChanged);
        Files.SendToCutter = path =>
        {
            Cutter.Send(path);
            Navigate(Cutter);
        };
        // The Timecoder (spec/58): its jobs go in the Render Queue of the Files page, whose panel it shows too.
        Timecoder = new TimecoderPageViewModel(settings, Files, start => filesServices.Picker.PickExportFolderAsync(start, null),
            path => filesServices.Lister.GetEntry(path).Entry is { IsDirectory: true }, log,
            new TimecodeReadViewModel(filesServices.LtcReader ?? new UnavailableLtcReader(), filesServices.Picker.PickMediaFileAsync, settings, log));
        Settings = new SettingsPageViewModel(settings, location, filesServices.Network, SidebarTheme.Colors, shell, filesServices.AnalysisCache, filesServices.ExternalTools, filesServices.Picker, filesServices.Sounds, log, filesServices.Watch?.Cache);
        // File > Export / Import settings (spec/10)
        Transfer = new SettingsTransferViewModel(settings, filesServices.Picker, filesServices.SettingsTransfer, log, () => Navigate(Settings));
        Diagnostics = new DiagnosticsPageViewModel(tools, settings, location, shell);
        Guide = new GuidePageViewModel();
        BugReport = new BugReportPageViewModel(bugReports, shell, log, CurrentEnvironment);
        Log = new LogPanelViewModel(logFeed, settings);
        Minigame = new MinigamePanelViewModel(settings, filesServices.Minigame, log);
        Files.ShowFilesRequested += (_, _) => Navigate(Files);
        Files.PropertyChanged += (_, _) => UpdatePageDialog();

        // Sub-items appear under their item only while it is selected (spec/20)
        SidebarSubItem[] imports =
        [
            // The imports; Toolbar and Watch folders are buttons of the Files window, Name alerts is in its Toolbar (requests 7)
            new("Import files...", "Import video, image and audio files (Ctrl+O)", ImportFilesCommand, iconData: SidebarIcons.ImportFiles),
            new("Import folder...", "Import folders and everything inside them", ImportFolderCommand, iconData: SidebarIcons.ImportFolder),
            new("Import path...", "Type or paste a path, also a network folder such as \\\\10.0.10.100\\share", ImportPathCommand,
                iconText: SidebarIcons.ImportPathText),
        ];
        _displayTool = new SidebarSubItem("Display", "Display Builder: test grids and pixel maps for LED walls",
            new RelayCommand(() => MapBuilder.SelectedTab = Core.Settings.MapBuilderTab.Display), iconData: SidebarIcons.DisplayBuilder);
        _screenTool = new SidebarSubItem("Screen", "Screen Builder: pixel maps for multi-projector setups with edge blend",
            new RelayCommand(() => MapBuilder.SelectedTab = Core.Settings.MapBuilderTab.Screen), iconData: SidebarIcons.ScreenBuilder);
        MapBuilder.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MapBuilderPageViewModel.SelectedTab))
            {
                UpdateMapBuilderTools();
            }
        };
        // Timecoder: Generate and Read are sidebar sub-items like Display and Screen (decision M5d2-4)
        _generateTool = new SidebarSubItem("Generate", "Write SMPTE linear timecode (LTC) as Broadcast WAV files",
            new RelayCommand(() => Timecoder.SelectedTool = Core.Settings.TimecoderTool.Generate), iconData: SidebarIcons.TimecodeGenerate);
        _readTool = new SidebarSubItem("Read", "Read the LTC of a video or audio file and the timecode at its first sample",
            new RelayCommand(() => Timecoder.SelectedTool = Core.Settings.TimecoderTool.Read), iconData: SidebarIcons.TimecodeRead);
        Timecoder.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(TimecoderPageViewModel.SelectedTool))
            {
                UpdateTimecoderTools();
            }
        };
        UpdateTimecoderTools();
        UpdateMapBuilderTools();
        TopItems =
        [
            Item("Files and Conversion", SidebarIcons.Files, Files, imports),
            Item("Pixelmap Builder", SidebarIcons.MapBuilder, MapBuilder, [_displayTool, _screenTool]),
            Item("Slideshow Builder", SidebarIcons.Slideshow, Slideshow),
            Item("Cutter", SidebarIcons.Cutter, Cutter),
            Item("Timecoder", SidebarIcons.Timecoder, Timecoder, [_generateTool, _readTool]),
        ];
        BottomItems =
        [
            Item("Settings", SidebarIcons.Settings, Settings), Item("Guide", SidebarIcons.Guide, Guide),
            Item("Bug Report", SidebarIcons.BugReport, BugReport), Item("Diagnostics", SidebarIcons.Diagnostics, Diagnostics),
        ];
        CurrentPage = Files;
        TopItems[0].IsSelected = true;

        IsSidebarCollapsed = settings.Current.Ui.SidebarCollapsed;
        settings.Reset += (_, _) => IsSidebarCollapsed = _settings.Current.Ui.SidebarCollapsed;

        _tools.StateChanged += (_, _) => Dispatcher.UIThread.Post(UpdateToolsStatus);
        UpdateToolsStatus();
    }

    /// <summary>Sidebar shown as a narrow icon rail (spec/20); remembered in settings.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSidebarExpanded), nameof(SidebarToggleTip))]
    public partial bool IsSidebarCollapsed { get; set; }

    public bool IsSidebarExpanded => !IsSidebarCollapsed;

    public string SidebarToggleTip => IsSidebarCollapsed ? "Expand sidebar (Ctrl+B)" : "Collapse sidebar (Ctrl+B)";

    public string Title => Core.Help.AppCredits.WindowTitle(AppInfo.Version);

    /// <summary>Generated sidebar background (spec/25); purely decorative.</summary>
    public SidebarThemeService SidebarTheme { get; }

    public FilesPageViewModel Files { get; }

    public MapBuilderPageViewModel MapBuilder { get; }

    public SlideshowPageViewModel Slideshow { get; }

    public CutterPageViewModel Cutter { get; }

    public TimecoderPageViewModel Timecoder { get; }

    public SettingsPageViewModel Settings { get; }

    /// <summary>File > Export settings... / Import settings... / Undo settings import (spec/10).</summary>
    public SettingsTransferViewModel Transfer { get; }

    public DiagnosticsPageViewModel Diagnostics { get; }

    public GuidePageViewModel Guide { get; }

    public BugReportPageViewModel BugReport { get; }

    /// <summary>Log panel (spec/70): the Log button at the right of the menu bar opens and closes it.</summary>
    public LogPanelViewModel Log { get; }

    /// <summary>The minigame panel at the right (spec/90).</summary>
    public MinigamePanelViewModel Minigame { get; }

    /// <summary>A dialog of the current page is open: it uses the whole main area, over the docked log (spec/70 "Log panel").</summary>
    [ObservableProperty]
    public partial bool IsPageDialogOpen { get; private set; }

    private void UpdatePageDialog() => IsPageDialogOpen = CurrentPage == Files && Files.IsAnyDialogOpen;

    /// <summary>The last page that was not the Bug Report page (written into reports).</summary>
    private PageViewModel? _lastWorkPage;

    /// <summary>Technical details for a bug report: versions, page, list size and a settings summary without names or secrets.</summary>
    private BugEnvironment CurrentEnvironment()
    {
        var s = _settings.Current;
        var summary = $"name alerts {(s.FilenameAlerts.Enabled ? "on" : "off")}, theme {s.Ui.Theme.Mode}, "
            + $"{s.NetworkShares.Servers.Count} saved servers, {s.Import.SavedPaths.Count} saved paths, {s.Filters.Saved.Count} saved filters, "
            + $"sidebar {(s.Ui.SidebarCollapsed ? "narrow" : "wide")}";
        return new BugEnvironment(AppInfo.Version, System.Runtime.InteropServices.RuntimeInformation.OSDescription, ToolsStatus,
            (_lastWorkPage ?? Files).Title, Files.List.FileCount, Files.List.CheckedCount, summary, DateTimeOffset.Now);
    }

    public ObservableCollection<SidebarItem> TopItems { get; }

    public ObservableCollection<SidebarItem> BottomItems { get; }

    [ObservableProperty]
    public partial PageViewModel CurrentPage { get; set; }

    partial void OnCurrentPageChanged(PageViewModel value)
    {
        UpdatePageDialog();
        if (value == Timecoder)
        {
            Timecoder.RecheckFolder();
        }
        else if (value == Slideshow)
        {
            Slideshow.RecheckFolder();
        }
        else if (value == Cutter)
        {
            Cutter.RecheckFolder();
        }
    }

    [ObservableProperty]
    public partial string ToolsStatus { get; set; } = string.Empty;

    [ObservableProperty]
    public partial DiagnosticStatus ToolsStatusLevel { get; set; }

    /// <summary>ffmpeg is being extracted or checked: the status bar shows an animated bar (spec/20 busy feedback).</summary>
    [ObservableProperty]
    public partial bool IsToolsPreparing { get; set; }

    [ObservableProperty]
    public partial bool IsErrorVisible { get; set; }

    [ObservableProperty]
    public partial string ErrorTitle { get; set; } = string.Empty;

    [ObservableProperty]
    public partial string ErrorMessage { get; set; } = string.Empty;

    [ObservableProperty]
    public partial bool IsAboutVisible { get; set; }

    [ObservableProperty]
    public partial string LicenseText { get; set; } = string.Empty;

    public string AboutText => Core.Help.AppCredits.AboutText(AppInfo.Version);

    /// <summary>The license of the app and where its source is (decision V-3).</summary>
    public static string AppLicenseText => $"{Core.Help.AppCredits.LicenseNotice} {Core.Help.AppCredits.SourceText}";

    public const string AppLicenseChoice = "Seek and Decode (GPL version 3)";
    public const string LibrariesLicenseChoice = "Libraries inside the exe (.NET, Avalonia...)";
    public const string ToolsLicenseChoice = "FFmpeg and mpv (GPL)";

    /// <summary>Which license text About shows.</summary>
    public IReadOnlyList<string> LicenseChoices { get; } = [AppLicenseChoice, LibrariesLicenseChoice, ToolsLicenseChoice];

    [ObservableProperty]
    public partial string SelectedLicense { get; set; } = AppLicenseChoice;

    partial void OnSelectedLicenseChanged(string value) => _ = LoadLicenseAsync();

    /// <summary>About > credits.</summary>
    public static string CreditsText => $"Created by {Core.Help.AppCredits.Author}.";

    public static string AuthorEmail => Core.Help.AppCredits.Email;

    public static string AuthorLinkedIn => Core.Help.AppCredits.LinkedInUrl;

    public static string BuiltWithText => Core.Help.AppCredits.BuiltWith;

    /// <summary>"Address copied" after the email button in About (the address goes to the clipboard; no email program is opened).</summary>
    public TimedNotice AboutNoticeLine { get; } = new();

    public string AboutNotice => AboutNoticeLine.Text;

    [RelayCommand]
    private void OpenAuthorLinkedIn() => _shell.OpenLink(Core.Help.AppCredits.LinkedInUrl);

    /// <summary>Called by the window after the email address was put on the clipboard.</summary>
    public void NoteAuthorEmailCopied() => AboutNoticeLine.Show("Email address copied to the clipboard.", NoticeKind.Success);

    public void NoteAuthorEmailCopyFailed(Exception ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        AboutNoticeLine.Show($"Could not copy the address: {ex.Message}", NoticeKind.Error);
    }

    public string FfmpegNotice =>
        "This app includes FFmpeg (ffmpeg, ffprobe) by the FFmpeg developers and mpv by the mpv developers, GPL, both run as separate programs, in a build of this app: FFmpeg is changed to read the alpha of NotchLC files. " +
        "FFmpeg is a trademark of Fabrice Bellard. Source code: https://ffmpeg.org and https://github.com/mpv-player/mpv; the change and the licenses are in the folder of these programs. " +
        "This product uses MediaInfo library, Copyright (c) 2002-2025 MediaArea.net SARL, https://mediaarea.net/MediaInfo, unchanged; its BSD license is in the folder mediainfo among these programs.";

    /// <summary>Raised when the user chooses File > Exit; the window closes itself.</summary>
    public event EventHandler? ExitRequested;

    public void ShowError(string title, string message)
    {
        if (IsErrorVisible)
        {
            _extraErrors++;
            ErrorMessage = $"{message}{Environment.NewLine}{Environment.NewLine}({_extraErrors} more error(s) since this one; see the log.)";
            return;
        }

        _extraErrors = 0;
        ErrorTitle = title;
        ErrorMessage = message;
        IsErrorVisible = true;
    }

    [RelayCommand]
    private void DismissError() => IsErrorVisible = false;

    [RelayCommand]
    private void Navigate(PageViewModel page)
    {
        foreach (var item in TopItems.Concat(BottomItems))
        {
            item.IsSelected = ReferenceEquals(item.Page, page);
        }
    }

    [RelayCommand]
    private void ToggleConversionPanel()
    {
        // On Files, Timecoder, Slideshow and Cutter the panel toggles in place; elsewhere Files opens (spec/20)
        if (CurrentPage != Timecoder && CurrentPage != Slideshow && CurrentPage != Cutter)
        {
            Navigate(Files);
        }

        Files.IsConversionPanelExpanded = !Files.IsConversionPanelExpanded;
    }

    /// <summary>File > Import files... (Ctrl+O): opens the Files page and the file dialog.</summary>
    [RelayCommand]
    private async Task ImportFilesAsync()
    {
        Navigate(Files);
        await Files.ImportFilesCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private async Task ImportFolderAsync()
    {
        Navigate(Files);
        await Files.ImportFolderCommand.ExecuteAsync(null);
    }

    [RelayCommand]
    private void ImportPath()
    {
        Navigate(Files);
        Files.ShowImportPathCommand.Execute(null);
    }

    [RelayCommand]
    private void ToggleSidebar() => IsSidebarCollapsed = !IsSidebarCollapsed;

    partial void OnIsSidebarCollapsedChanged(bool value)
    {
        if (_settings.Current.Ui.SidebarCollapsed != value)
        {
            _settings.Update(s => s with { Ui = s.Ui with { SidebarCollapsed = value } });
        }
    }

    [RelayCommand]
    private void OpenLogsFolder() => _shell.OpenFolder(_location.LogsFolder);

    [RelayCommand]
    private async Task ShowAboutAsync()
    {
        IsAboutVisible = true;
        if (LicenseText.Length == 0)
        {
            await LoadLicenseAsync().ConfigureAwait(true);
        }
    }

    /// <summary>Reads the chosen license text off the UI thread; a choice changed meanwhile wins.</summary>
    private async Task LoadLicenseAsync()
    {
        try
        {
            var choice = SelectedLicense;
            var text = await Task.Run(() => ReadLicense(choice)).ConfigureAwait(true);
            if (choice == SelectedLicense)
            {
                LicenseText = text;
            }
        }
        catch (Exception ex)
        {
            LicenseText = $"The license text could not be read: {ex.Message}";
        }
    }

    [RelayCommand]
    private void CloseAbout()
    {
        IsAboutVisible = false;
        AboutNoticeLine.Close();
    }

    [RelayCommand]
    private void Exit() => ExitRequested?.Invoke(this, EventArgs.Empty);

    // ---------- Closing while conversions run (spec/60) ----------

    public const string CloseConfirmText = "Conversions are still running or queued. Closing cancels them: their unfinished files are deleted, finished files stay.";

    private bool _closeConfirmed;

    [ObservableProperty]
    public partial bool IsCloseConfirmVisible { get; private set; }

    /// <summary>The window is closing: true when it must wait, and the user is asked whether to cancel the conversions.</summary>
    public bool HoldClose()
    {
        if (_closeConfirmed || Files.RenderQueue is not { IsActive: true })
        {
            return false;
        }

        IsCloseConfirmVisible = true;
        return true;
    }

    [RelayCommand]
    private void KeepConverting() => IsCloseConfirmVisible = false;

    [RelayCommand]
    private void CancelConversionsAndExit()
    {
        IsCloseConfirmVisible = false;
        _closeConfirmed = true;
        Files.RenderQueue?.CancelAllNow();
        ExitRequested?.Invoke(this, EventArgs.Empty);
    }


    private SidebarItem Item(string title, string icon, PageViewModel page, IReadOnlyList<SidebarSubItem>? subItems = null) =>
        new(title, icon, page, OnSidebarItemSelected, subItems);

    private void UpdateMapBuilderTools()
    {
        _displayTool.IsActive = MapBuilder.SelectedTab == Core.Settings.MapBuilderTab.Display;
        _screenTool.IsActive = MapBuilder.SelectedTab == Core.Settings.MapBuilderTab.Screen;
    }

    private void UpdateTimecoderTools()
    {
        _generateTool.IsActive = Timecoder.IsGenerate;
        _readTool.IsActive = Timecoder.IsRead;
    }

    private void OnSidebarItemSelected(SidebarItem selected)
    {
        foreach (var item in TopItems?.Concat(BottomItems ?? []) ?? [])
        {
            if (!ReferenceEquals(item, selected))
            {
                item.IsSelected = false;
            }
        }

        CurrentPage = selected.Page;
        if (selected.Page is not BugReportPageViewModel)
        {
            _lastWorkPage = selected.Page;
        }
    }

    private void UpdateToolsStatus()
    {
        var state = _tools.State;
        IsToolsPreparing = state.Phase == ToolsPhase.Preparing;
        // The reason is in the tooltip; a start blocked by Windows Security also opens the error window, once (user bug 2026-11-15, R3-1)
        var problem = state.Phase == ToolsPhase.Problem
            ? state.Preparation?.Error ?? string.Join(Environment.NewLine, state.Report?.Problems ?? [])
            : "";
        var blocked = BlockedStart.IsBlocked(problem);
        (ToolsStatus, ToolsStatusLevel) = state.Phase switch
        {
            ToolsPhase.Preparing => ("Preparing ffmpeg...", DiagnosticStatus.Info),
            ToolsPhase.Ready => ($"ffmpeg {state.Report?.FfmpegVersion} ready", DiagnosticStatus.Ok),
            _ when blocked => ("ffmpeg blocked by Windows Security: point here for the details", DiagnosticStatus.Error),
            _ => ("ffmpeg problem: point here, or see Help > Diagnostics", DiagnosticStatus.Error),
        };
        ToolsStatusTip = problem.Length > 0 ? problem : null;
        if (blocked && problem != _shownToolsProblem)
        {
            _shownToolsProblem = problem;
            ShowError("ffmpeg cannot start", problem);
        }
    }

    private string? _shownToolsProblem;

    /// <summary>Why ffmpeg is not ready, as the tooltip of the status text; null when it is ready.</summary>
    [ObservableProperty]
    public partial string? ToolsStatusTip { get; set; }

    private string ReadLicense(string choice) => choice switch
    {
        AppLicenseChoice => ReadEmbedded("SeekAndDecode.License.txt"),
        LibrariesLicenseChoice => ReadEmbedded("SeekAndDecode.ThirdPartyNotices.txt"),
        _ => ReadToolsLicense(),
    };

    /// <summary>The license texts built into the exe (see the App project).</summary>
    private static string ReadEmbedded(string name)
    {
        using var stream = typeof(MainWindowViewModel).Assembly.GetManifestResourceStream(name);
        if (stream is null)
        {
            return "This text is missing from this build.";
        }

        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }

    private string ReadToolsLicense()
    {
        var folder = _tools.State.Paths?.Folder;
        var path = folder is null ? null : Path.Combine(folder, "LICENSE.txt");
        try
        {
            return path is not null && File.Exists(path)
                ? File.ReadAllText(path)
                : "The FFmpeg license text is shown here once ffmpeg has been prepared (see Help > Diagnostics).";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"The FFmpeg license file could not be read: {ex.Message}";
        }
    }
}
