using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Settings;

public class SettingsCodecTests
{
    [Fact]
    public void Log_panel_values_out_of_range_become_safe()
    {
        var settings = new AppSettings { Ui = new UiSettings { LogPanel = new LogPanelSettings { DockedFraction = 5, WindowWidth = double.NaN, WindowHeight = 1 } } };

        var panel = SettingsCodec.Normalize(settings).Ui.LogPanel;

        Assert.Equal(0.9, panel.DockedFraction);
        Assert.Equal(900, panel.WindowWidth);
        Assert.Equal(320, panel.WindowHeight);
        Assert.Equal(0.25, new LogPanelSettings().DockedFraction);
        Assert.Null(panel.WindowX);
    }

    [Fact]
    public void Round_trip_keeps_all_values()
    {
        var settings = new AppSettings
        {
            Ui = new UiSettings
            {
                ConversionPanelHeight = 333,
                ConversionPanelExpanded = true,
                SidebarCollapsed = true,
                Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#4682B4" },
                LogPanel = new LogPanelSettings { DockedFraction = 0.4, Detached = true, WindowWidth = 700, WindowHeight = 400, WindowX = -1200, WindowY = 80 },
            },
            MapBuilder = new MapBuilderSettings { LastTab = MapBuilderTab.Screen },
        };

        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(settings));

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
        Assert.Equal(settings, decoded.Settings);
    }

    [Fact]
    public void Encoded_file_has_version_field_and_readable_enum()
    {
        var json = SettingsCodec.Encode(AppSettings.Defaults);

        Assert.Contains("\"version\": 1", json, StringComparison.Ordinal);
        Assert.Contains("\"lastTab\": \"Display\"", json, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("{ not json")]
    [InlineData("[1, 2, 3]")]
    [InlineData("\"text\"")]
    [InlineData("{}")]
    [InlineData("{\"version\": \"one\"}")]
    [InlineData("{\"version\": 0}")]
    [InlineData("{\"version\": 1, \"ui\": {\"conversionPanelHeight\": \"tall\"}}")]
    [InlineData("{\"version\": 1, \"mapBuilder\": {\"lastTab\": \"Nope\"}}")]
    public void Corrupt_content_is_reported_not_thrown(string? json)
    {
        var decoded = SettingsCodec.Decode(json);

        Assert.Equal(SettingsDecodeStatus.Corrupt, decoded.Status);
        Assert.Null(decoded.Settings);
        Assert.False(string.IsNullOrWhiteSpace(decoded.Error));
    }

    [Fact]
    public void Filter_fields_are_the_six_defaults_in_an_old_file_and_a_choice_survives_the_file()
    {
        var old = SettingsCodec.Decode("{\"version\":1}").Settings!;
        Assert.Equal(FilterSettings.DefaultShownFields, FilterSettings.Shown(old.Filters));

        var chosen = old with { Filters = old.Filters with { ShownFields = new([SeekAndDecode.Core.Listing.FilterField.BitDepth]) } };
        var read = SettingsCodec.Decode(SettingsCodec.Encode(chosen)).Settings!;
        Assert.Equal([SeekAndDecode.Core.Listing.FilterField.BitDepth], FilterSettings.Shown(read.Filters));
    }

    [Fact]
    public void A_file_saved_with_the_old_file_folders_switch_opens_in_the_file_folders_view_and_the_old_key_goes()
    {
        var decoded = SettingsCodec.Decode("{\"version\":1,\"ui\":{\"fileFoldersOnly\":true}}");

        Assert.Equal(SeekAndDecode.Core.Listing.ListViewMode.FileFolders, decoded.Settings!.Ui.ListView);
        Assert.Equal(SettingsDecodeStatus.Ok, SettingsCodec.Decode("{\"version\":1,\"ui\":{\"hideNotAnalysed\":true}}").Status); // the key of the removed "Not analysed" switch is ignored
        var saved = SettingsCodec.Encode(decoded.Settings);
        Assert.DoesNotContain("fileFoldersOnly", saved, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(SeekAndDecode.Core.Listing.ListViewMode.FileFolders, SettingsCodec.Decode(saved).Settings!.Ui.ListView);
    }

    [Fact]
    public void Truncated_file_is_corrupt()
    {
        var json = SettingsCodec.Encode(AppSettings.Defaults);

        var decoded = SettingsCodec.Decode(json[..(json.Length / 2)]);

        Assert.Equal(SettingsDecodeStatus.Corrupt, decoded.Status);
    }

    [Fact]
    public void Newer_version_is_too_new()
    {
        var decoded = SettingsCodec.Decode("{\"version\": 99}");

        Assert.Equal(SettingsDecodeStatus.TooNew, decoded.Status);
        Assert.Null(decoded.Settings);
        Assert.Contains("99", decoded.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Missing_sections_get_defaults()
    {
        var decoded = SettingsCodec.Decode("{\"version\": 1}");

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
        Assert.Equal(AppSettings.Defaults, decoded.Settings);
    }

    [Fact]
    public void Null_sections_get_defaults()
    {
        var decoded = SettingsCodec.Decode("{\"version\": 1, \"ui\": null, \"mapBuilder\": null}");

        Assert.Equal(AppSettings.Defaults, decoded.Settings);
    }

    [Fact]
    public void Unknown_properties_are_ignored()
    {
        var decoded = SettingsCodec.Decode("{\"version\": 1, \"futureThing\": {\"a\": 1}}");

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
    }

    [Theory]
    [InlineData(5, UiSettings.MinConversionPanelHeight)]
    [InlineData(1e9, UiSettings.MaxConversionPanelHeight)]
    [InlineData(400, 400)]
    public void Panel_height_is_clamped(double stored, double expected)
    {
        var json = $"{{\"version\": 1, \"ui\": {{\"conversionPanelHeight\": {stored.ToString(System.Globalization.CultureInfo.InvariantCulture)}}}}}";

        var decoded = SettingsCodec.Decode(json);

        Assert.Equal(expected, decoded.Settings!.Ui.ConversionPanelHeight);
    }

    [Fact]
    public void Encoding_always_writes_current_version()
    {
        var json = SettingsCodec.Encode(AppSettings.Defaults with { Version = 0 });

        Assert.Equal(AppSettings.CurrentVersion, SettingsCodec.Decode(json).Settings!.Version);
    }

    [Fact]
    public void Theme_defaults_to_the_Windows_accent_with_the_rust_custom_colour()
    {
        var theme = AppSettings.Defaults.Ui.Theme;

        Assert.Equal(ThemeColorMode.WindowsAccent, theme.Mode);
        Assert.Equal("#B7410E", theme.CustomColor);
        Assert.Contains("\"mode\": \"WindowsAccent\"", SettingsCodec.Encode(AppSettings.Defaults), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("\"#4682b4\"", "#4682B4")]
    [InlineData("\"4682B4\"", "#4682B4")]
    [InlineData("\"#12345\"", "#B7410E")]
    [InlineData("\"red\"", "#B7410E")]
    [InlineData("\"\"", "#B7410E")]
    [InlineData("null", "#B7410E")]
    public void Custom_theme_colour_is_normalised(string stored, string expected)
    {
        var decoded = SettingsCodec.Decode($"{{\"version\": 1, \"ui\": {{\"theme\": {{\"mode\": \"Custom\", \"customColor\": {stored}}}}}}}");

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
        Assert.Equal(ThemeColorMode.Custom, decoded.Settings!.Ui.Theme.Mode);
        Assert.Equal(expected, decoded.Settings.Ui.Theme.CustomColor);
    }

    [Fact]
    public void Unknown_theme_mode_falls_back_to_the_Windows_accent()
    {
        var decoded = SettingsCodec.Decode("{\"version\": 1, \"ui\": {\"theme\": {\"mode\": 7}}}");

        Assert.Equal(ThemeColorMode.WindowsAccent, decoded.Settings!.Ui.Theme.Mode);
    }

    [Fact]
    public void Null_theme_gets_defaults()
    {
        var decoded = SettingsCodec.Decode("{\"version\": 1, \"ui\": {\"theme\": null}}");

        Assert.Equal(new ThemeSettings(), decoded.Settings!.Ui.Theme);
    }

    [Fact]
    public void Import_filename_alert_and_network_share_sections_round_trip()
    {
        var settings = new AppSettings
        {
            Import = new ImportSettings { VideoExtensions = new EquatableArray<string>(["mp4", "mov"]) },
            FilenameAlerts = new FilenameAlertRules
            {
                CheckSpaces = false,
                AllowedSymbols = ".-_&",
                CheckMaxPathLength = true,
                MaxPathLength = 200,
                CustomPattern = "final",
                AlertColor = "#00FF00",
            },
            NetworkShares = new NetworkShareSettings
            {
                Servers = new EquatableArray<NetworkShareEntry>([new NetworkShareEntry("10.0.10.100", "editor")]),
            },
        };

        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(settings));

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
        Assert.Equal(settings, decoded.Settings);
    }

    [Fact]
    public void Old_file_without_the_new_sections_gets_their_defaults()
    {
        var decoded = SettingsCodec.Decode("{\"version\": 1}");

        Assert.Equal(new ImportSettings(), decoded.Settings!.Import);
        Assert.Equal(FilenameAlertRules.Defaults, decoded.Settings.FilenameAlerts);
        Assert.Empty(decoded.Settings.NetworkShares.Servers);
        Assert.Contains("mp4", decoded.Settings.Import.VideoExtensions);
        Assert.Empty(decoded.Settings.Import.SavedPaths);
    }

    [Fact]
    public void Saved_import_paths_round_trip_trimmed_without_blanks_or_duplicates()
    {
        var settings = new AppSettings
        {
            Import = new ImportSettings { SavedPaths = new EquatableArray<string>([@"\\nas\media ", "", @"\\NAS\Media", @"D:\Shows"]) },
        };

        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!;

        Assert.Equal([@"\\nas\media", @"D:\Shows"], decoded.Import.SavedPaths);
    }

    [Fact]
    public void Saved_import_paths_are_capped()
    {
        var many = Enumerable.Range(0, ImportSettings.MaxSavedPaths + 10).Select(i => $@"D:\Folder{i}");

        var normalised = ImportSettings.NormalizeSavedPaths(many);

        Assert.Equal(ImportSettings.MaxSavedPaths, normalised.Count);
        Assert.Equal(@"D:\Folder0", normalised[0]);
    }

    [Fact]
    public void Network_share_entries_never_carry_a_password()
    {
        var json = SettingsCodec.Encode(new AppSettings
        {
            NetworkShares = new NetworkShareSettings { Servers = new EquatableArray<NetworkShareEntry>([new NetworkShareEntry("nas", "me")]) },
        });

        Assert.DoesNotContain("password", json, StringComparison.OrdinalIgnoreCase);
        var properties = typeof(NetworkShareEntry).GetProperties().Select(p => p.Name).ToArray();
        Assert.Equal(["Server", "UserName"], properties);
    }

    [Fact]
    public void A_password_field_in_a_file_is_ignored()
    {
        var decoded = SettingsCodec.Decode(
            "{\"version\": 1, \"networkShares\": {\"servers\": [{\"server\": \"nas\", \"userName\": \"me\", \"password\": \"secret\"}]}}");

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
        Assert.DoesNotContain("secret", SettingsCodec.Encode(decoded.Settings!), StringComparison.Ordinal);
    }
    [Theory]
    [InlineData(99, 50)]
    [InlineData(-3, 0)]
    [InlineData(12.3, 12.5)]
    [InlineData(12.2, 12)]
    [InlineData(0, 0)]
    [InlineData(50, 50)]
    public void The_network_analysis_timeout_is_brought_into_range_and_on_a_step(double stored, double expected) =>
        Assert.Equal(expected, NetworkShareSettings.NormalizeAnalysisTimeout(stored));

    [Fact]
    public void Saving_analysis_results_is_off_by_default_and_the_choice_survives_the_file()
    {
        Assert.False(SettingsCodec.Decode("{\"version\":1}").Settings!.SaveAnalysisCache);

        var json = SettingsCodec.Encode(AppSettings.Defaults with { SaveAnalysisCache = true });

        Assert.Contains("\"saveAnalysisCache\"", json, StringComparison.Ordinal);
        Assert.True(SettingsCodec.Decode(json).Settings!.SaveAnalysisCache);
    }

    [Fact]
    public void Allow_overwriting_files_is_off_by_default_and_the_choice_survives_the_file()
    {
        // Decision R2-3: older settings files have no such field and keep never replacing files
        Assert.False(AppSettings.Defaults.AllowOverwritingFiles);
        Assert.False(SettingsCodec.Decode("{\"version\":1}").Settings!.AllowOverwritingFiles);

        var json = SettingsCodec.Encode(AppSettings.Defaults with { AllowOverwritingFiles = true });

        Assert.Contains("\"allowOverwritingFiles\"", json, StringComparison.Ordinal);
        Assert.True(SettingsCodec.Decode(json).Settings!.AllowOverwritingFiles);
    }

    [Fact]
    public void A_settings_file_without_the_timeout_gets_30()
    {
        var decoded = SettingsCodec.Decode("{\"version\":1,\"networkShares\":{\"servers\":[{\"server\":\"nas\",\"userName\":\"me\"}]}}");

        Assert.False(decoded.Settings!.NetworkShares.ForceAnalysisTimeout);
        Assert.Equal(30, decoded.Settings.NetworkShares.AnalysisTimeoutSeconds);
    }

    [Fact]
    public void While_the_option_is_off_a_saved_value_goes_back_to_30()
    {
        var decoded = SettingsCodec.Decode("{\"version\":1,\"networkShares\":{\"forceAnalysisTimeout\":false,\"analysisTimeoutSeconds\":0}}");

        Assert.Equal(30, decoded.Settings!.NetworkShares.AnalysisTimeoutSeconds);
    }

    [Fact]
    public void While_the_option_is_on_a_saved_zero_stays()
    {
        var decoded = SettingsCodec.Decode("{\"version\":1,\"networkShares\":{\"forceAnalysisTimeout\":true,\"analysisTimeoutSeconds\":0}}");

        Assert.Equal(TimeSpan.Zero, decoded.Settings!.NetworkShares.ForcedAnalysisTimeout);
    }

    [Fact]
    public void The_network_analysis_timeout_is_saved_and_off_at_30_by_default()
    {
        Assert.False(AppSettings.Defaults.NetworkShares.ForceAnalysisTimeout);
        Assert.Equal(30, AppSettings.Defaults.NetworkShares.AnalysisTimeoutSeconds);
        Assert.Null(AppSettings.Defaults.NetworkShares.ForcedAnalysisTimeout);

        var settings = AppSettings.Defaults with { NetworkShares = new NetworkShareSettings { ForceAnalysisTimeout = true, AnalysisTimeoutSeconds = 2.5 } };
        var json = SettingsCodec.Encode(settings);
        var decoded = SettingsCodec.Decode(json);

        Assert.DoesNotContain("forcedAnalysisTimeout", json, StringComparison.Ordinal);
        Assert.Equal(TimeSpan.FromSeconds(2.5), decoded.Settings!.NetworkShares.ForcedAnalysisTimeout);
    }


    [Fact]
    public void New_sections_are_normalised()
    {
        var decoded = SettingsCodec.Decode("""
            {"version": 1,
             "import": {"videoExtensions": [".MP4", " mov ", "mp4", "", "*.mkv", "a b"], "imageExtensions": null},
             "filenameAlerts": {"allowedSymbols": null, "customPattern": "([a-", "maxNameLength": -5, "alertColor": "nope"},
             "networkShares": {"servers": [{"server": "\\10.0.10.100\\", "userName": " me "}, {"server": "10.0.10.100", "userName": "x"},
                                           {"server": "  ", "userName": "y"}, null]}}
            """);

        Assert.Equal(SettingsDecodeStatus.Ok, decoded.Status);
        var s = decoded.Settings!;
        Assert.Equal(["mp4", "mov", "mkv"], s.Import.VideoExtensions);
        Assert.Empty(s.Import.ImageExtensions);
        Assert.Equal(FilenameAlertRules.DefaultAllowedSymbols, s.FilenameAlerts.AllowedSymbols);
        Assert.Equal("", s.FilenameAlerts.CustomPattern);
        Assert.Equal(FilenameAlertRules.MinLengthLimit, s.FilenameAlerts.MaxNameLength);
        Assert.Equal(FilenameAlertRules.DefaultAlertColor, s.FilenameAlerts.AlertColor);
        Assert.Equal([new NetworkShareEntry("10.0.10.100", "me")], s.NetworkShares.Servers);
    }

    [Fact]
    public void The_last_timecoder_tool_is_kept_and_an_unknown_one_is_generate()
    {
        var settings = new AppSettings { Timecoder = new TimecoderSettings { LastTool = TimecoderTool.Read } };
        Assert.Equal(TimecoderTool.Read, SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!.Timecoder.LastTool);
        Assert.Equal(TimecoderTool.Generate, new AppSettings().Timecoder.LastTool);
        Assert.Equal(TimecoderTool.Generate, (new TimecoderSettings { LastTool = (TimecoderTool)7 }).Normalized().LastTool);
    }
}
