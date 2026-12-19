using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Theme;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;

namespace SeekAndDecode.Core.Settings;

public enum SettingsDecodeStatus
{
    Ok,

    /// <summary>Not JSON, not an object, missing/invalid version, or values of the wrong type.</summary>
    Corrupt,

    /// <summary>Written by a newer app version: never overwrite it.</summary>
    TooNew,
}

public sealed record SettingsDecodeResult(SettingsDecodeStatus Status, AppSettings? Settings, string? Error)
{
    public static SettingsDecodeResult Ok(AppSettings settings) => new(SettingsDecodeStatus.Ok, settings, null);

    public static SettingsDecodeResult Corrupt(string error) => new(SettingsDecodeStatus.Corrupt, null, error);
}

/// <summary>Pure JSON (de)serialisation of <see cref="AppSettings"/>: version check, migrations, value normalisation.</summary>
public static class SettingsCodec
{
    public static string Encode(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return JsonSerializer.Serialize(Normalize(settings with { Version = AppSettings.CurrentVersion }), SettingsJsonContext.Default.AppSettings);
    }

    public static SettingsDecodeResult Decode(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return SettingsDecodeResult.Corrupt("The file is empty.");
        }

        JsonObject document;
        try
        {
            if (JsonNode.Parse(json, documentOptions: new JsonDocumentOptions { AllowTrailingCommas = true }) is not JsonObject parsed)
            {
                return SettingsDecodeResult.Corrupt("The file does not contain a JSON object.");
            }

            document = parsed;
        }
        catch (JsonException ex)
        {
            return SettingsDecodeResult.Corrupt($"Invalid JSON: {ex.Message}");
        }

        if (document["version"] is not JsonValue versionNode || !versionNode.TryGetValue(out int version) || version < 1)
        {
            return SettingsDecodeResult.Corrupt("Missing or invalid 'version' field.");
        }

        if (version > AppSettings.CurrentVersion)
        {
            return new SettingsDecodeResult(SettingsDecodeStatus.TooNew, null,
                $"Settings version {version} was written by a newer version of the app (this one understands up to {AppSettings.CurrentVersion}).");
        }

        if (!SettingsMigrations.TryMigrate(document, version))
        {
            return SettingsDecodeResult.Corrupt($"No migration from settings version {version}.");
        }

        try
        {
            var settings = document.Deserialize(SettingsJsonContext.Default.AppSettings);
            return settings is null
                ? SettingsDecodeResult.Corrupt("The file does not contain settings.")
                : SettingsDecodeResult.Ok(Normalize(settings));
        }
        catch (JsonException ex)
        {
            return SettingsDecodeResult.Corrupt($"Invalid value: {ex.Message}");
        }
    }

    /// <summary>Replaces missing sections and out-of-range values with safe ones.</summary>
    public static AppSettings Normalize(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var ui = settings.Ui ?? new UiSettings();
        var height = double.IsFinite(ui.ConversionPanelHeight)
            ? Math.Clamp(ui.ConversionPanelHeight, UiSettings.MinConversionPanelHeight, UiSettings.MaxConversionPanelHeight)
            : new UiSettings().ConversionPanelHeight;
        var mapBuilder = (settings.MapBuilder ?? new MapBuilderSettings()).Normalized();

        var columns = ListColumns.Normalize(ui.Columns);
        var theme = ui.Theme ?? new ThemeSettings();
        theme = theme with
        {
            Mode = Enum.IsDefined(theme.Mode) ? theme.Mode : ThemeColorMode.WindowsAccent,
            CustomColor = theme.GetCustomColor().ToHex(),
        };

        return settings with
        {
            Ui = ui with
            {
                ConversionPanelHeight = height,
                MinigameWidth = double.IsFinite(ui.MinigameWidth) && ui.MinigameWidth > 0 ? Math.Clamp(ui.MinigameWidth, UiSettings.MinMinigameWidth, UiSettings.MaxMinigameWidth) : UiSettings.DefaultMinigameWidth,
                Theme = theme,
                LogPanel = (ui.LogPanel ?? new LogPanelSettings()).Normalized(),
                Columns = columns,
                LockedColumn = ColumnArrangement.NormalizeLock(columns, ui.LockedColumn),
                LockedRightColumn = ColumnArrangement.NormalizeLock(columns, ui.LockedRightColumn),
                FileFoldersOnly = false,
                Sort = ui.Sort is { } sort && Enum.IsDefined(sort.Column) ? sort : null,
                ListView = !Enum.IsDefined(ui.ListView) ? ListViewMode.Tree : ui.FileFoldersOnly && ui.ListView == ListViewMode.Tree ? ListViewMode.FileFolders : ui.ListView,
            },
            MapBuilder = mapBuilder,
            Import = NormalizeImport(settings.Import ?? new ImportSettings()),
            FilenameAlerts = NormalizeFilenameAlerts(settings.FilenameAlerts ?? new FilenameAlertRules()),
            NetworkShares = NormalizeNetworkShares(settings.NetworkShares ?? new NetworkShareSettings()),
            Players = (settings.Players ?? new PlayerSettings()).Normalized(),
            Conversion = (settings.Conversion ?? new ConversionSettings()).Normalized(),
            Notifications = (settings.Notifications ?? new NotificationSettings()).Normalized(),
            Watch = (settings.Watch ?? new WatchSettings()).Normalized(),
            Versioning = (settings.Versioning ?? new VersioningSettings()).Normalized(),
            Timecoder = (settings.Timecoder ?? new TimecoderSettings()).Normalized(),
            Slideshow = (settings.Slideshow ?? new SlideshowSettings()).Normalized(),
            Cutter = (settings.Cutter ?? new CutterSettings()).Normalized(),
            Minigame = (settings.Minigame ?? new MinigameSettings()).Normalized(),
            Filters = new FilterSettings { Saved = FilterSettings.NormalizeSaved(settings.Filters?.Saved), ShownFields = FilterSettings.NormalizeShownFields(settings.Filters?.ShownFields) },
            Highlight = new HighlightSettings
            {
                Rules = HighlightSettings.Normalize(settings.Highlight?.Rules),
                Groups = HighlightSettings.NormalizeGroups(settings.Highlight?.Groups, settings.Highlight?.AcceptedRules),
                MasterRules = HighlightSettings.NormalizeAccepted(settings.Highlight?.MasterRules),
            },
        };
    }

    private static ImportSettings NormalizeImport(ImportSettings import) => import with
    {
        VideoExtensions = ImportSettings.NormalizeExtensions(import.VideoExtensions),
        ImageExtensions = ImportSettings.NormalizeExtensions(import.ImageExtensions),
        AudioExtensions = ImportSettings.NormalizeExtensions(import.AudioExtensions),
        SavedPaths = ImportSettings.NormalizeSavedPaths(import.SavedPaths),
    };

    private static FilenameAlertRules NormalizeFilenameAlerts(FilenameAlertRules rules) => rules with
    {
        AllowedSymbols = rules.AllowedSymbols ?? FilenameAlertRules.DefaultAllowedSymbols,
        ExtraForbiddenCharacters = rules.ExtraForbiddenCharacters ?? "",
        CustomPattern = FilenameChecker.IsValidPattern(rules.CustomPattern, out _) ? rules.CustomPattern ?? "" : "",
        MaxNameLength = Math.Clamp(rules.MaxNameLength, FilenameAlertRules.MinLengthLimit, FilenameAlertRules.MaxLengthLimit),
        MaxPathLength = Math.Clamp(rules.MaxPathLength, FilenameAlertRules.MinLengthLimit, FilenameAlertRules.MaxLengthLimit),
        AlertColor = Rgb.TryParseHex(rules.AlertColor, out var color) ? color.ToHex() : FilenameAlertRules.DefaultAlertColor,
    };

    private static NetworkShareSettings NormalizeNetworkShares(NetworkShareSettings shares) => shares with
    {
        AnalysisTimeoutSeconds = shares.ForceAnalysisTimeout
            ? NetworkShareSettings.NormalizeAnalysisTimeout(shares.AnalysisTimeoutSeconds)
            : NetworkShareSettings.DefaultAnalysisTimeoutSeconds,
        Servers = new EquatableArray<NetworkShareEntry>(shares.Servers
            .Where(s => s is not null)
            .Select(s => new NetworkShareEntry((s.Server ?? "").Trim().Trim('\\', '/'), (s.UserName ?? "").Trim()))
            .Where(s => s.Server.Length > 0)
            .DistinctBy(s => s.Server, StringComparer.OrdinalIgnoreCase)),
    };
}

[JsonSourceGenerationOptions(
    WriteIndented = true,
    PropertyNamingPolicy = JsonKnownNamingPolicy.CamelCase,
    UseStringEnumConverter = true,
    AllowTrailingCommas = true,
    ReadCommentHandling = JsonCommentHandling.Skip)]
[JsonSerializable(typeof(AppSettings))]
[JsonSerializable(typeof(string))]
[JsonSerializable(typeof(NetworkShareEntry))]
[JsonSerializable(typeof(WatchedFolder))]
[JsonSerializable(typeof(SavedFilter))]
[JsonSerializable(typeof(FilterCondition))]
[JsonSerializable(typeof(ColumnSetting))]
[JsonSerializable(typeof(HighlightRule))]
[JsonSerializable(typeof(AcceptedRule))]
[JsonSerializable(typeof(AcceptedGroup))]
[JsonSerializable(typeof(PlayerOverride))]
[JsonSerializable(typeof(Pixelmap.LedDisplayLayout))]
[JsonSerializable(typeof(Pixelmap.ProjectorPreset))]
[JsonSerializable(typeof(SlideshowPreset))]
internal sealed partial class SettingsJsonContext : JsonSerializerContext;
