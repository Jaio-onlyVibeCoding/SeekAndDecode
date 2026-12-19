using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.App.Theme;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.Media;
using SeekAndDecode.Infrastructure.Settings;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>Settings page (spec/10): all configuration happens here. Sections are added by later milestones.</summary>
public sealed partial class SettingsPageViewModel : PageViewModel
{
    private readonly SettingsService _settings;
    private readonly IThemeColorSource _themeColors;
    private readonly AnalysisCache _analysisCache;
    private bool _loading;

    public SettingsPageViewModel(SettingsService settings, AppDataLocation location, NetworkSharesService network, IThemeColorSource themeColors, IShellLauncher shell, AnalysisCache analysisCache, ExternalToolsService externalTools, IImportPicker picker,
        SeekAndDecode.Infrastructure.Sound.ISoundPlayer? sounds = null, SeekAndDecode.Infrastructure.Logging.IAppLog? log = null, AnalysisCache? watchCache = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _analysisCache = analysisCache ?? throw new ArgumentNullException(nameof(analysisCache));
        _saveAnalysisCache = settings.Current.SaveAnalysisCache;
        _allowOverwritingFiles = settings.Current.AllowOverwritingFiles;
        _analysisCache.Changed += (_, _) => Dispatcher.UIThread.Post(RefreshDeleteCache);
        RefreshDeleteCache();
        _watchCache = watchCache;
        KeepWatchAnalysis = settings.Current.Watch.KeepAnalysis;
        if (_watchCache is not null)
        {
            _watchCache.Changed += (_, _) => Dispatcher.UIThread.Post(RefreshDeleteWatchCache);
        }

        RefreshDeleteWatchCache();
        SettingsFilePath = (location ?? throw new ArgumentNullException(nameof(location))).SettingsFile;
        AnalysisCacheFilePath = location.AnalysisCacheFile;
        WatchCacheFilePath = location.WatchCacheFile;
        LoadNotice = settings.LoadResult.Source switch
        {
            SettingsSource.Backup or SettingsSource.DefaultsAfterError or SettingsSource.DefaultsNewerFile or SettingsSource.DefaultsUnavailable => settings.LoadResult.Message,
            _ => null,
        };
        Swatches = ThemeColors.Presets.Select(p => new ThemeSwatch(p.Name, p.Color)).ToList();
        NetworkShares = new NetworkSharesViewModel(settings, network, shell);
        HighlightRules = new HighlightRulesViewModel(settings);
        FilenameAlerts = new FilenameAlertsViewModel(settings);
        FilterFields = new FilterFieldsViewModel(settings);
        Versioning = new VersioningViewModel(settings);
        Players = new PlayersViewModel(settings, externalTools, picker);
        Notifications = new NotificationsViewModel(settings, picker, sounds, log);
        SlideshowPresets = new SlideshowPresetsViewModel(settings);
        _themeColors = themeColors ?? throw new ArgumentNullException(nameof(themeColors));
        ThemeBrush = ToBrush(_themeColors.Current);
        _themeColors.Changed += (_, _) => ThemeBrush = ToBrush(_themeColors.Current);
        LoadTheme();
        settings.Reset += (_, _) =>
        {
            LoadTheme();
            SaveAnalysisCache = _settings.Current.SaveAnalysisCache;
            AllowOverwritingFiles = _settings.Current.AllowOverwritingFiles;
            KeepWatchAnalysis = _settings.Current.Watch.KeepAnalysis;
            HighlightRules.Load();
            FilenameAlerts.Load();
            FilterFields.Load();
            Versioning.Load();
            Players.Load();
            Notifications.Load();
            RaiseSectionsChanged();
        };
    }

    public override string Title => "Settings";

    /// <summary>Settings > Storage: analysis results are kept between sessions (spec/40).</summary>
    [ObservableProperty]
    private bool _saveAnalysisCache;

    /// <summary>Settings > Storage: an existing file may be replaced by a conversion or a Display Builder save (decision R2-3). Off by default.</summary>
    [ObservableProperty]
    private bool _allowOverwritingFiles;

    partial void OnAllowOverwritingFilesChanged(bool value)
    {
        if (_settings.Current.AllowOverwritingFiles != value)
        {
            _settings.Update(s => s with { AllowOverwritingFiles = value });
        }
    }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteCacheCommand))]
    private bool _hasCache;

    [ObservableProperty]
    private string _deleteCacheTip = string.Empty;

    partial void OnSaveAnalysisCacheChanged(bool value)
    {
        if (_settings.Current.SaveAnalysisCache != value)
        {
            _settings.Update(s => s with { SaveAnalysisCache = value });
        }
    }

    [RelayCommand(CanExecute = nameof(HasCache))]
    private async Task DeleteCacheAsync()
    {
        await _analysisCache.ClearAsync().ConfigureAwait(true);
        RefreshDeleteCache();
    }

    private void RefreshDeleteCache()
    {
        var bytes = _analysisCache.SizeBytes;
        HasCache = bytes > 0;
        DeleteCacheTip = bytes > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Deletes the saved analysis results ({bytes / 1_000_000.0:0.0} MB). Your media files are not touched.")
            : "No analysis results saved.";
    }

    private readonly AnalysisCache? _watchCache;

    /// <summary>Settings > Storage: the analysis of files in watched folders is kept between sessions, separately from the analysis cache (spec/40).</summary>
    [ObservableProperty]
    public partial bool KeepWatchAnalysis { get; set; }

    [ObservableProperty]
    [NotifyCanExecuteChangedFor(nameof(DeleteWatchCacheCommand))]
    public partial bool HasWatchCache { get; private set; }

    [ObservableProperty]
    public partial string DeleteWatchCacheTip { get; private set; } = string.Empty;

    public string WatchCacheFilePath { get; }

    partial void OnKeepWatchAnalysisChanged(bool value)
    {
        if (_settings.Current.Watch.KeepAnalysis != value)
        {
            _settings.Update(s => s with { Watch = s.Watch with { ForgetAnalysis = !value } });
        }
    }

    [RelayCommand(CanExecute = nameof(HasWatchCache))]
    private async Task DeleteWatchCacheAsync()
    {
        if (_watchCache is not null)
        {
            await _watchCache.ClearAsync().ConfigureAwait(true);
        }

        RefreshDeleteWatchCache();
    }

    private void RefreshDeleteWatchCache()
    {
        var bytes = _watchCache?.SizeBytes ?? 0;
        HasWatchCache = bytes > 0;
        DeleteWatchCacheTip = bytes > 0
            ? string.Create(CultureInfo.InvariantCulture, $"Deletes the saved analysis of the files in watched folders ({bytes / 1_000_000.0:0.0} MB). Your media files are not touched.")
            : "No analysis of watched folders saved.";
    }

    /// <summary>
    /// The theme colour in use (Windows accent colour by default, or the custom colour): border and icon of the Storage highlight.
    /// </summary>
    [ObservableProperty]
    public partial IBrush ThemeBrush { get; private set; } = Brushes.Transparent;

    private static SolidColorBrush ToBrush(Rgb color) => new(Color.FromRgb(color.R, color.G, color.B));

    /// <summary>Section ids for <see cref="UiSettings.CollapsedSettingsSections"/>. Storage and Reset are always open.</summary>
    public const string AppearanceSection = "appearance";
    public const string NetworkSharesSection = "network-shares";
    public const string HighlightRulesSection = "highlight-rules";
    public const string FilenameAlertsSection = "filename-alerts";
    public const string FilterFieldsSection = "filter-fields";
    public const string VersioningSection = "versioning";
    public const string PlayersSection = "players";
    public const string NotificationsSection = "notifications";
    public const string SlideshowSection = "slideshow";

    public bool IsSlideshowExpanded
    {
        get => IsSectionExpanded(SlideshowSection);
        set => SetSectionExpanded(SlideshowSection, value);
    }

    public bool IsNotificationsExpanded
    {
        get => IsSectionExpanded(NotificationsSection);
        set => SetSectionExpanded(NotificationsSection, value);
    }

    public bool IsFilterFieldsExpanded
    {
        get => IsSectionExpanded(FilterFieldsSection);
        set => SetSectionExpanded(FilterFieldsSection, value);
    }

    public bool IsVersioningExpanded
    {
        get => IsSectionExpanded(VersioningSection);
        set => SetSectionExpanded(VersioningSection, value);
    }

    public bool IsHighlightRulesExpanded
    {
        get => IsSectionExpanded(HighlightRulesSection);
        set => SetSectionExpanded(HighlightRulesSection, value);
    }

    public bool IsFilenameAlertsExpanded
    {
        get => IsSectionExpanded(FilenameAlertsSection);
        set => SetSectionExpanded(FilenameAlertsSection, value);
    }

    public bool IsAppearanceExpanded
    {
        get => IsSectionExpanded(AppearanceSection);
        set => SetSectionExpanded(AppearanceSection, value);
    }

    public bool IsNetworkSharesExpanded
    {
        get => IsSectionExpanded(NetworkSharesSection);
        set => SetSectionExpanded(NetworkSharesSection, value);
    }

    public bool IsPlayersExpanded
    {
        get => IsSectionExpanded(PlayersSection);
        set => SetSectionExpanded(PlayersSection, value);
    }

    private bool IsSectionExpanded(string id) => !_settings.Current.Ui.CollapsedSettingsSections.Contains(id);

    private void SetSectionExpanded(string id, bool expanded)
    {
        if (IsSectionExpanded(id) == expanded)
        {
            return;
        }

        _settings.Update(s =>
        {
            var collapsed = s.Ui.CollapsedSettingsSections.Where(x => x != id);
            var next = expanded ? collapsed : collapsed.Append(id);
            return s with { Ui = s.Ui with { CollapsedSettingsSections = new(next.Order(StringComparer.Ordinal)) } };
        });
        RaiseSectionsChanged();
    }

    private static readonly string[] CollapsibleSections = [NetworkSharesSection, AppearanceSection, HighlightRulesSection, FilenameAlertsSection, FilterFieldsSection, VersioningSection, PlayersSection, NotificationsSection, SlideshowSection];

    /// <summary>True when at least one collapsible section is open: the button then reads "Collapse all".</summary>
    public bool AnySectionExpanded => CollapsibleSections.Any(IsSectionExpanded);

    public string ToggleAllSectionsText => AnySectionExpanded ? "Collapse all" : "Expand all";

    /// <summary>One button: collapses every section when any is open, otherwise opens them all. Storage and Reset are not affected.</summary>
    [RelayCommand]
    private void ToggleAllSections()
    {
        var expand = !AnySectionExpanded;
        _settings.Update(s => s with
        {
            Ui = s.Ui with
            {
                CollapsedSettingsSections = expand ? default : new(CollapsibleSections.Order(StringComparer.Ordinal)),
            },
        });
        RaiseSectionsChanged();
    }

    private void RaiseSectionsChanged()
    {
        OnPropertyChanged(nameof(IsAppearanceExpanded));
        OnPropertyChanged(nameof(IsNetworkSharesExpanded));
        OnPropertyChanged(nameof(IsHighlightRulesExpanded));
        OnPropertyChanged(nameof(IsFilenameAlertsExpanded));
        OnPropertyChanged(nameof(IsFilterFieldsExpanded));
        OnPropertyChanged(nameof(IsVersioningExpanded));
        OnPropertyChanged(nameof(IsPlayersExpanded));
        OnPropertyChanged(nameof(IsNotificationsExpanded));
        OnPropertyChanged(nameof(IsSlideshowExpanded));
        OnPropertyChanged(nameof(AnySectionExpanded));
        OnPropertyChanged(nameof(ToggleAllSectionsText));
    }

    /// <summary>Where the page was scrolled when it was left: back on the page the same place shows (user, decision M6-7). For this session only, not saved.</summary>
    public double ScrollOffset { get; set; }

    /// <summary>Settings > Players and MediaInfo (spec/50).</summary>
    public PlayersViewModel Players { get; }

    /// <summary>Settings > Slideshow: the named presets of the Slideshow Builder (decision M5e-5).</summary>
    public SlideshowPresetsViewModel SlideshowPresets { get; }

    /// <summary>Settings > Notifications (spec/60).</summary>
    public NotificationsViewModel Notifications { get; }

    /// <summary>Settings > Highlight rules (spec/40).</summary>
    public HighlightRulesViewModel HighlightRules { get; }

    /// <summary>Settings > Filter fields (spec/30).</summary>
    public FilterFieldsViewModel FilterFields { get; }

    /// <summary>Settings > Versioning (spec/30, decision R5-2).</summary>
    public VersioningViewModel Versioning { get; }

    /// <summary>Settings > Filename alerts (spec/45).</summary>
    public FilenameAlertsViewModel FilenameAlerts { get; }

    /// <summary>Settings > Network shares (spec/30).</summary>
    public NetworkSharesViewModel NetworkShares { get; }

    /// <summary>The 12 preset theme colours (spec/25).</summary>
    public IReadOnlyList<ThemeSwatch> Swatches { get; }

    /// <summary>True: custom colour; false: follow the Windows accent colour.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAccentTheme))]
    public partial bool IsCustomTheme { get; set; }

    public bool IsAccentTheme
    {
        get => !IsCustomTheme;
        set
        {
            if (value)
            {
                IsCustomTheme = false;
            }
        }
    }

    /// <summary>Hex field: applied as soon as it is a valid <c>#RRGGBB</c>, otherwise flagged and never applied.</summary>
    [ObservableProperty]
    public partial string CustomHex { get; set; } = string.Empty;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasCustomHexError))]
    public partial string? CustomHexError { get; set; }

    public bool HasCustomHexError => CustomHexError is not null;

    /// <summary>Preview of the stored custom colour.</summary>
    [ObservableProperty]
    public partial IBrush CustomPreview { get; set; } = Brushes.Transparent;

    [RelayCommand]
    private void SelectSwatch(ThemeSwatch swatch)
    {
        ArgumentNullException.ThrowIfNull(swatch);
        IsCustomTheme = true;
        CustomHex = swatch.Hex;
    }

    partial void OnIsCustomThemeChanged(bool value)
    {
        if (!_loading)
        {
            var mode = value ? ThemeColorMode.Custom : ThemeColorMode.WindowsAccent;
            _settings.Update(s => s with { Ui = s.Ui with { Theme = s.Ui.Theme with { Mode = mode } } });
        }
    }

    partial void OnCustomHexChanged(string value)
    {
        if (!Rgb.TryParseHex(value, out var color))
        {
            CustomHexError = "Enter a colour as #RRGGBB, for example #B7410E.";
            return;
        }

        CustomHexError = null;
        if (!_loading)
        {
            _settings.Update(s => s with { Ui = s.Ui with { Theme = s.Ui.Theme with { CustomColor = color.ToHex() } } });
        }

        ShowCustomColor(color);
    }

    private void LoadTheme()
    {
        _loading = true;
        try
        {
            var theme = _settings.Current.Ui.Theme;
            IsCustomTheme = theme.Mode == ThemeColorMode.Custom;
            CustomHex = theme.GetCustomColor().ToHex();
            CustomHexError = null;
            ShowCustomColor(theme.GetCustomColor());
        }
        finally
        {
            _loading = false;
        }
    }

    private void ShowCustomColor(Rgb color)
    {
        CustomPreview = new SolidColorBrush(Color.FromRgb(color.R, color.G, color.B));
        foreach (var swatch in Swatches)
        {
            swatch.IsSelected = swatch.Color == color;
        }
    }

    public string SettingsFilePath { get; }

    public string AnalysisCacheFilePath { get; }

    /// <summary>Shown when the settings could not be loaded normally (backup restored, defaults used, newer file).</summary>
    public string? LoadNotice { get; }

    public bool HasLoadNotice => LoadNotice is not null;

    [ObservableProperty]
    public partial bool IsConfirmingReset { get; set; }

    [ObservableProperty]
    public partial string? StatusMessage { get; set; }

    [RelayCommand]
    private void AskReset()
    {
        StatusMessage = null;
        IsConfirmingReset = true;
    }

    [RelayCommand]
    private void CancelReset() => IsConfirmingReset = false;

    [RelayCommand]
    private void ConfirmReset()
    {
        IsConfirmingReset = false;
        if (_settings.IsReadOnly)
        {
            StatusMessage = "Settings cannot be saved: the settings file was written by a newer version of the app.";
            return;
        }

        // The network share list mirrors credentials stored in Windows: it survives a reset so they can still be removed here.
        // The watched folders survive it too: their files are in the list and the panel is where they are removed (decision R1-7c)
        var shares = _settings.Current.NetworkShares;
        var watched = _settings.Current.Watch.Folders;
        _settings.ResetToDefaults();
        _settings.Update(s => s with { NetworkShares = shares, Watch = s.Watch with { Folders = watched } });
        StatusMessage = "All settings were reset to their defaults.";
    }
}

/// <summary>One preset colour of the theme palette.</summary>
public sealed partial class ThemeSwatch(string name, Rgb color) : ObservableObject
{
    public string Name { get; } = name;

    public Rgb Color { get; } = color;

    public string Hex => Color.ToHex();

    public string Label => $"{Name} ({Hex})";

    public IBrush Brush { get; } = new SolidColorBrush(Avalonia.Media.Color.FromRgb(color.R, color.G, color.B));

    [ObservableProperty]
    public partial bool IsSelected { get; set; }
}
