using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Settings.Transfer;

/// <summary>
/// The groups and check boxes of the Import dialog (decision M6-2). A value item replaces the current value; every element of a list is its own
/// item and is added, or replaces the element with the same name. Window and panel places are never offered (decision M6-1).
/// </summary>
public static class SettingsImportCatalog
{
    public static IReadOnlyList<SettingsImportGroup> Build(AppSettings current, AppSettings imported)
    {
        ArgumentNullException.ThrowIfNull(current);
        ArgumentNullException.ThrowIfNull(imported);
        var i = imported;
        var groups = new List<SettingsImportGroup>();

        var g = new Group("appearance", "Appearance", current);
        g.Value("Theme", "theme", "Theme colour", i.Ui.Theme.Mode == ThemeColorMode.Custom ? $"Custom {i.Ui.Theme.CustomColor}" : "Windows accent colour",
            s => s with { Ui = s.Ui with { Theme = i.Ui.Theme } });
        g.Value("Theme", "sidebar", "Sidebar open or as icons", i.Ui.SidebarCollapsed ? "Icons only" : "Open",
            s => s with { Ui = s.Ui with { SidebarCollapsed = i.Ui.SidebarCollapsed } });
        groups.Add(g.Done());

        g = new Group("files", "Files list", current);
        g.Value("List", "columns", "Columns (shown, order, widths, locked columns)", null,
            s => s with { Ui = s.Ui with { Columns = i.Ui.Columns, LockedColumn = i.Ui.LockedColumn, LockedRightColumn = i.Ui.LockedRightColumn } });
        g.Value("List", "view", "View and sort order", i.Ui.ListView.ToString(),
            s => s with { Ui = s.Ui with { ListView = i.Ui.ListView, Sort = i.Ui.Sort } });
        g.Value("List", "switches", "Toolbar, Watch folders panel and Actions column open or closed", null,
            s => s with { Ui = s.Ui with { HideFunctionsToolbar = i.Ui.HideFunctionsToolbar, ShowWatchPanel = i.Ui.ShowWatchPanel, CollapseActions = i.Ui.CollapseActions } });
        g.Value("Filters", "filter-fields", "Filter fields", $"{i.Filters.ShownFields.Count} fields",
            s => s with { Filters = s.Filters with { ShownFields = i.Filters.ShownFields } });
        foreach (var filter in i.Filters.Saved)
        {
            g.Element("Saved filters", "filter", filter.Name, null,
                s => s with { Filters = s.Filters with { Saved = Upsert(s.Filters.Saved, filter, f => Same(f.Name, filter.Name)) } });
        }

        groups.Add(g.Done());

        g = new Group("highlight", "Highlight rules", current);
        foreach (var rule in i.Highlight.Rules)
        {
            g.Element("Colour rules", "rule", rule.Describe(), rule.Color,
                s => s with { Highlight = s.Highlight with { Rules = Upsert(s.Highlight.Rules, rule, r => SameRule(r.Field, r.Operator, r.Value, r.Value2, rule)) } });
        }

        foreach (var group in i.Highlight.Groups)
        {
            g.Element("Accepted groups", "group", group.DisplayName, $"{group.Rules.Count} rules{(group.IsEnabled ? "" : ", off")}",
                s => s with { Highlight = s.Highlight with { Groups = Upsert(s.Highlight.Groups, group, x => Same(x.Name, group.Name)) } });
        }

        foreach (var rule in i.Highlight.MasterRules)
        {
            g.Element("Rules of every group", "master", rule.Describe(), null,
                s => s with { Highlight = s.Highlight with { MasterRules = Upsert(s.Highlight.MasterRules, rule, r => r == rule) } });
        }

        groups.Add(g.Done());

        g = new Group("alerts", "Filename alerts", current);
        var alerts = i.FilenameAlerts;
        g.Value("Filename alerts", "enabled", "Enable filename alerts", alerts.Enabled ? "On" : "Off",
            s => s with { FilenameAlerts = s.FilenameAlerts with { Enabled = alerts.Enabled } });
        g.Value("Filename alerts", "checks", "Checks (spaces, non-ASCII, symbols, extra characters, folder names)", null,
            s => s with
            {
                FilenameAlerts = s.FilenameAlerts with
                {
                    CheckSpaces = alerts.CheckSpaces, CheckNonAscii = alerts.CheckNonAscii, CheckDisallowedSymbols = alerts.CheckDisallowedSymbols,
                    AllowedSymbols = alerts.AllowedSymbols, ExtraForbiddenCharacters = alerts.ExtraForbiddenCharacters, CheckFolderNames = alerts.CheckFolderNames,
                },
            });
        g.Value("Filename alerts", "lengths", "Name and path length limits", null,
            s => s with
            {
                FilenameAlerts = s.FilenameAlerts with
                {
                    CheckMaxNameLength = alerts.CheckMaxNameLength, MaxNameLength = alerts.MaxNameLength,
                    CheckMaxPathLength = alerts.CheckMaxPathLength, MaxPathLength = alerts.MaxPathLength,
                },
            });
        g.Value("Filename alerts", "pattern", "Custom pattern", alerts.CustomPattern.Length == 0 ? "None" : alerts.CustomPattern,
            s => s with { FilenameAlerts = s.FilenameAlerts with { CustomPattern = alerts.CustomPattern } });
        g.Value("Filename alerts", "color", "Alert colour", alerts.AlertColor,
            s => s with { FilenameAlerts = s.FilenameAlerts with { AlertColor = alerts.AlertColor } });
        groups.Add(g.Done());

        g = new Group("import", "Import, network and watch folders", current);
        g.Value("File types", "video-types", "Video file types", Join(i.Import.VideoExtensions),
            s => s with { Import = s.Import with { VideoExtensions = i.Import.VideoExtensions } });
        g.Value("File types", "image-types", "Image file types", Join(i.Import.ImageExtensions),
            s => s with { Import = s.Import with { ImageExtensions = i.Import.ImageExtensions } });
        g.Value("File types", "audio-types", "Audio file types", Join(i.Import.AudioExtensions),
            s => s with { Import = s.Import with { AudioExtensions = i.Import.AudioExtensions } });
        foreach (var path in i.Import.SavedPaths)
        {
            g.Element("Saved paths (Import path)", "path", path, null,
                s => s with { Import = s.Import with { SavedPaths = Upsert(s.Import.SavedPaths, path, p => Same(p, path)) } },
                [new SettingsPath("Saved path", path, SettingsPathKind.Folder)]);
        }

        foreach (var server in i.NetworkShares.Servers)
        {
            g.Element("Network shares (the password is never exported)", "server", server.Server, server.UserName.Length == 0 ? null : $"User {server.UserName}",
                s => s with { NetworkShares = s.NetworkShares with { Servers = Upsert(s.NetworkShares.Servers, server, x => Same(x.Server, server.Server)) } });
        }

        g.Value("Network shares (the password is never exported)", "timeout", "Force analysis timeout on network disks",
            i.NetworkShares.ForceAnalysisTimeout ? $"{i.NetworkShares.AnalysisTimeoutSeconds} s" : "Automatic",
            s => s with { NetworkShares = s.NetworkShares with { ForceAnalysisTimeout = i.NetworkShares.ForceAnalysisTimeout, AnalysisTimeoutSeconds = i.NetworkShares.AnalysisTimeoutSeconds } });
        foreach (var folder in i.Watch.Folders)
        {
            g.Element("Watch folders", "watch", folder.Path, WatchDetail(folder),
                s => s with { Watch = s.Watch with { Folders = UpsertWatched(s.Watch.Folders, folder) } },
                [new SettingsPath("Watch folder", folder.Path, SettingsPathKind.Folder)]);
        }

        groups.Add(g.Done());

        g = new Group("players", "Players and MediaInfo", current);
        var players = i.Players;
        g.Value("Players", "default-player", "Default player", players.DefaultPlayerPath.Length == 0 ? "Bundled mpv" : players.DefaultPlayerPath,
            s => s with { Players = s.Players with { DefaultPlayerPath = players.DefaultPlayerPath, DefaultPlayerArguments = players.DefaultPlayerArguments } },
            Program("Default player", players.DefaultPlayerPath));
        foreach (var player in players.Overrides)
        {
            g.Element("Players by file type", "player", "." + player.Extension,
                player.Disabled ? "Off" : player.PlayerPath.Length == 0 ? "Default player" : player.PlayerPath,
                s => s with { Players = s.Players with { Overrides = Upsert(s.Players.Overrides, player, p => Same(p.Extension, player.Extension)) } },
                player.Disabled ? [] : Program($"Player for .{player.Extension}", player.PlayerPath));
        }

        g.Value("MediaInfo", "mediainfo", "MediaInfo", players.MediaInfoPath.Length == 0 ? "Installed or bundled" : players.MediaInfoPath,
            s => s with { Players = s.Players with { MediaInfoPath = players.MediaInfoPath } },
            Program("MediaInfo", players.MediaInfoPath));
        groups.Add(g.Done());

        g = new Group("queue", "Render Queue", current);
        var conversion = i.Conversion;
        g.Value("Render Queue", "targets", "Video, image and audio targets", $"{conversion.VideoFunction}, {conversion.ImageFunction}, {conversion.AudioFunction}",
            s => s with { Conversion = s.Conversion with { VideoFunction = conversion.VideoFunction, ImageFunction = conversion.ImageFunction, AudioFunction = conversion.AudioFunction } });
        g.Value("Render Queue", "options", "Conversion options (HAP chunks, quality, profile, frame rates, audio tracks)", null,
            s => s with { Conversion = s.Conversion with { Options = conversion.Options } });
        g.Value("Render Queue", "output", "Output folder, suffix and name",
            conversion.Output.SaveInSourceFolder ? "Next to the source" : conversion.Output.Folder,
            s => s with { Conversion = s.Conversion with { Output = conversion.Output } },
            conversion.Output.SaveInSourceFolder ? [] : Folder("Render Queue output folder", conversion.Output.Folder));
        g.Value("Render Queue", "parallel", "Jobs at the same time", conversion.ParallelJobs.ToString(System.Globalization.CultureInfo.InvariantCulture),
            s => s with { Conversion = s.Conversion with { ParallelJobs = conversion.ParallelJobs } });
        groups.Add(g.Done());

        g = new Group("versioning", "Versioning", current);
        g.Value("Versioning", "rules", "How versions are found and which ones are checked", null,
            s => s with { Versioning = i.Versioning });
        groups.Add(g.Done());

        g = new Group("notifications", "Notifications", current);
        var sounds = i.Notifications;
        g.Value("Notifications", "when", "When a sound plays", null,
            s => s with { Notifications = s.Notifications with { PlayWhenQueueFinishes = sounds.PlayWhenQueueFinishes, PlayAfterEachFile = sounds.PlayAfterEachFile, PlayForWatchedNewFiles = sounds.PlayForWatchedNewFiles } });
        g.Value("Notifications", "success-sound", "Success sound", sounds.SuccessSound ?? "Default",
            s => s with { Notifications = s.Notifications with { SuccessSound = sounds.SuccessSound } }, SoundFile("Success sound", sounds.SuccessSound));
        g.Value("Notifications", "error-sound", "Error sound", sounds.ErrorSound ?? "Default",
            s => s with { Notifications = s.Notifications with { ErrorSound = sounds.ErrorSound } }, SoundFile("Error sound", sounds.ErrorSound));
        g.Value("Notifications", "watch-sound", "New file in a watch folder sound", sounds.WatchSound ?? "Default",
            s => s with { Notifications = s.Notifications with { WatchSound = sounds.WatchSound } }, SoundFile("Watch folder sound", sounds.WatchSound));
        groups.Add(g.Done());

        g = new Group("storage", "Storage", current);
        // The names of Settings > Storage
        g.Value("Storage", "cache", "Save analysis cache", i.SaveAnalysisCache ? "On" : "Off",
            s => s with { SaveAnalysisCache = i.SaveAnalysisCache });
        g.Value("Storage", "watch-analysis", "Keep the analysis of watched folders between sessions", i.Watch.KeepAnalysis ? "On" : "Off",
            s => s with { Watch = s.Watch with { ForgetAnalysis = i.Watch.ForgetAnalysis } });
        g.Value("Storage", "overwrite", "Allow overwriting files", i.AllowOverwritingFiles ? "On: existing files can be replaced" : "Off",
            s => s with { AllowOverwritingFiles = i.AllowOverwritingFiles }, followsGroup: false);
        groups.Add(g.Done());

        g = new Group("pixelmap", "Pixelmap Builder", current);
        var map = i.MapBuilder;
        g.Value("Pixelmap Builder", "display", "Display Builder displays and settings", $"{map.DisplayCanvas.Displays.Count} displays",
            s => s with { MapBuilder = s.MapBuilder with { DisplayCanvas = map.DisplayCanvas } });
        g.Value("Pixelmap Builder", "screen", "Screen Builder layout", null,
            s => s with { MapBuilder = s.MapBuilder with { ScreenCanvas = map.ScreenCanvas } });
        g.Value("Pixelmap Builder", "colors", "Custom colours of the colour dialog", null,
            s => s with { MapBuilder = s.MapBuilder with { CustomColors = map.CustomColors } });
        g.Value("Pixelmap Builder", "folders", "Last export and logo folders", map.ExportFolder,
            s => s with { MapBuilder = s.MapBuilder with { ExportFolder = map.ExportFolder, LogoFolder = map.LogoFolder, LastTab = map.LastTab } },
            [.. Folder("Pixelmap export folder", map.ExportFolder), .. Folder("Pixelmap logo folder", map.LogoFolder)]);
        foreach (var preset in map.ProjectorPresets)
        {
            g.Element("Projector presets", "projector", $"{preset.Width} x {preset.Height}", null,
                s => s with { MapBuilder = s.MapBuilder with { ProjectorPresets = Upsert(s.MapBuilder.ProjectorPresets, preset, p => p == preset) } });
        }

        groups.Add(g.Done());

        g = new Group("slideshow", "Slideshow Builder", current);
        var slideshow = i.Slideshow;
        g.Value("Slideshow Builder", "sequence", "Sequence values (durations, joins, fill)", null,
            s => s with { Slideshow = s.Slideshow with { Sequence = slideshow.Sequence } });
        g.Value("Slideshow Builder", "output", "Output format", null,
            s => s with { Slideshow = s.Slideshow with { Output = slideshow.Output } });
        g.Value("Slideshow Builder", "folder", "Output folder", NoneIfEmpty(slideshow.OutputFolder),
            s => s with { Slideshow = s.Slideshow with { OutputFolder = slideshow.OutputFolder } },
            Folder("Slideshow output folder", slideshow.OutputFolder));
        foreach (var preset in slideshow.Presets)
        {
            g.Element("Slideshow presets", "preset", preset.Name, null,
                s => s with { Slideshow = s.Slideshow with { Presets = Upsert(s.Slideshow.Presets, preset, p => Same(p.Name, preset.Name)) } });
        }

        groups.Add(g.Done());

        g = new Group("cutter", "Cutter", current);
        var cutter = i.Cutter;
        g.Value("Cutter", "joins", "Joins between parts", null,
            s => s with { Cutter = s.Cutter with { Joins = cutter.Joins } });
        g.Value("Cutter", "export", "Export format", null,
            s => s with { Cutter = s.Cutter with { Export = cutter.Export } });
        g.Value("Cutter", "output", "Output folder and suffix", cutter.SaveInSourceFolder ? "Next to the source" : NoneIfEmpty(cutter.OutputFolder),
            s => s with { Cutter = s.Cutter with { SaveInSourceFolder = cutter.SaveInSourceFolder, OutputFolder = cutter.OutputFolder, Suffix = cutter.Suffix } },
            cutter.SaveInSourceFolder ? [] : Folder("Cutter output folder", cutter.OutputFolder));
        g.Value("Cutter", "waveform", "Waveform under videos", cutter.ShowVideoWaveform ? "On" : "Off",
            s => s with { Cutter = s.Cutter with { ShowVideoWaveform = cutter.ShowVideoWaveform } });
        groups.Add(g.Done());

        g = new Group("timecoder", "Timecoder", current);
        var tc = i.Timecoder;
        g.Value("Timecoder", "generate", "Generate values (frame rate, start, length, sound format, level, user bits, batch)", null,
            s => s with
            {
                Timecoder = s.Timecoder with
                {
                    FrameRate = tc.FrameRate, Start = tc.Start, LengthMode = tc.LengthMode, Duration = tc.Duration, End = tc.End, SampleRate = tc.SampleRate,
                    BitDepth = tc.BitDepth, Channels = tc.Channels, LevelDbfs = tc.LevelDbfs, UserBits = tc.UserBits, BatchOpen = tc.BatchOpen,
                    BatchFiles = tc.BatchFiles, BatchOffset = tc.BatchOffset,
                },
            });
        g.Value("Timecoder", "output", "Generate output folder", NoneIfEmpty(tc.OutputFolder),
            s => s with { Timecoder = s.Timecoder with { OutputFolder = tc.OutputFolder } }, Folder("Timecoder output folder", tc.OutputFolder));
        g.Value("Timecoder", "read", "Read folder and channel", NoneIfEmpty(tc.ReadFolder),
            s => s with { Timecoder = s.Timecoder with { ReadFolder = tc.ReadFolder, ReadChannel = tc.ReadChannel, LastTool = tc.LastTool } },
            Folder("Timecoder read folder", tc.ReadFolder));
        groups.Add(g.Done());

        return groups;
    }

    private static string Join(EquatableArray<string> items) => items.Count == 0 ? "None" : string.Join(" ", items);

    private static string? NoneIfEmpty(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static string WatchDetail(WatchedFolder folder) =>
        string.Join(", ", new[] { folder.Subfolders ? "with subfolders" : null, folder.Notify ? "notifies" : null, folder.Stopped ? "stopped" : null }
            .Where(t => t is not null)) is { Length: > 0 } text ? text : "watching";

    private static SettingsPath[] Program(string label, string? path) =>
        string.IsNullOrWhiteSpace(path) ? [] : [new SettingsPath(label, path, SettingsPathKind.Program)];

    private static SettingsPath[] Folder(string label, string? path) =>
        string.IsNullOrWhiteSpace(path) ? [] : [new SettingsPath(label, path, SettingsPathKind.Folder)];

    private static SettingsPath[] SoundFile(string label, string? path) =>
        string.IsNullOrWhiteSpace(path) ? [] : [new SettingsPath(label, path, SettingsPathKind.File)];

    private static bool Same(string? a, string? b) => string.Equals((a ?? "").Trim(), (b ?? "").Trim(), StringComparison.OrdinalIgnoreCase);

    private static bool SameRule(MediaField field, Listing.FilterOperator op, string value, string value2, HighlightRule rule) =>
        field == rule.Field && op == rule.Operator && Same(value, rule.Value) && Same(value2, rule.Value2);

    /// <summary>Replaces the first element <paramref name="same"/> finds, in its place, or adds the item at the end.</summary>
    private static EquatableArray<T> Upsert<T>(EquatableArray<T> list, T item, Func<T, bool> same)
    {
        var items = list.ToList();
        var index = items.FindIndex(x => x is not null && same(x));
        if (index >= 0)
        {
            items[index] = item;
        }
        else
        {
            items.Add(item);
        }

        return new EquatableArray<T>(items);
    }

    /// <summary>A watched folder keeps the number (WF1, WF2...) it has on this PC; a new one gets a free number when normalised.</summary>
    private static EquatableArray<WatchedFolder> UpsertWatched(EquatableArray<WatchedFolder> list, WatchedFolder folder)
    {
        var existing = list.FirstOrDefault(f => f is not null && TransferPaths.SamePath(f.Path, folder.Path));
        return Upsert(list, folder with { Id = existing?.Id ?? 0 }, f => TransferPaths.SamePath(f.Path, folder.Path));
    }

    /// <summary>Collects the items of one group with unique ids.</summary>
    private sealed class Group(string id, string title, AppSettings current)
    {
        private readonly List<SettingsImportItem> _items = [];
        private readonly HashSet<string> _ids = new(StringComparer.Ordinal);

        public void Value(string section, string key, string title, string? detail, Func<AppSettings, AppSettings> apply,
            IReadOnlyList<SettingsPath>? paths = null, bool followsGroup = true) =>
            _items.Add(new SettingsImportItem(UniqueId(key), section, title, detail, isElement: false, followsGroup, paths ?? [], apply, current));

        public void Element(string section, string key, string title, string? detail, Func<AppSettings, AppSettings> apply,
            IReadOnlyList<SettingsPath>? paths = null) =>
            _items.Add(new SettingsImportItem(UniqueId($"{key}:{title}"), section, title, detail, isElement: true, followsGroup: true, paths ?? [], apply, current));

        public SettingsImportGroup Done() => new(id, title, _items);

        private string UniqueId(string key)
        {
            var candidate = $"{id}/{key}";
            for (var n = 2; !_ids.Add(candidate); n++)
            {
                candidate = $"{id}/{key}#{n}";
            }

            return candidate;
        }
    }
}

/// <summary>Path comparison of the transfer (Windows paths are case-insensitive; a trailing separator does not matter).</summary>
internal static class TransferPaths
{
    public static bool SamePath(string? a, string? b) =>
        string.Equals(Trim(a), Trim(b), StringComparison.OrdinalIgnoreCase);

    private static string Trim(string? path) => (path ?? "").Trim().TrimEnd('\\', '/');
}
