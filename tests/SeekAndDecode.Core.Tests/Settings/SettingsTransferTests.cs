using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Settings.Transfer;

namespace SeekAndDecode.Core.Tests.Settings;

/// <summary>File > Export settings / Import settings (spec/10, decisions M6-1 .. M6-3).</summary>
public class SettingsTransferTests
{
    private static readonly HighlightRule HapRed = new(MediaField.VideoCodec, FilterOperator.Is, "hap", "", HighlightSettings.NearestColor("#FF0000"));

    private static AppSettings Source() => SettingsCodec.Normalize(new AppSettings
    {
        Ui = new UiSettings
        {
            ConversionPanelHeight = 600,
            ConversionPanelExpanded = true,
            SidebarCollapsed = true,
            CollapsedSettingsSections = ["appearance"],
            LogPanel = new LogPanelSettings { DockedFraction = 0.6, Detached = true, WindowX = 3000, WindowY = 40 },
            Theme = new ThemeSettings { Mode = ThemeColorMode.Custom, CustomColor = "#123456" },
        },
        Highlight = new HighlightSettings { Rules = [HapRed] },
        NetworkShares = new NetworkShareSettings { Servers = [new NetworkShareEntry("nas", "editor")] },
        Players = new PlayerSettings { MediaInfoPath = @"C:\Tools\MediaInfo.exe", Overrides = [new PlayerOverride(".mov", @"C:\VLC\vlc.exe")] },
        Watch = new WatchSettings { Folders = [new WatchedFolder { Id = 1, Path = @"D:\Incoming", Subfolders = true }] },
        Slideshow = new SlideshowSettings { OutputFolder = @"D:\Out" },
        AllowOverwritingFiles = true,
    });

    private static IReadOnlyList<SettingsImportGroup> Groups(AppSettings current, AppSettings imported) =>
        SettingsTransfer.Read(SettingsTransfer.Encode(imported), current).Groups;

    private static SettingsImportItem Item(IReadOnlyList<SettingsImportGroup> groups, string id) =>
        groups.SelectMany(g => g.Items).Single(i => i.Id == id);

    [Fact]
    public void The_export_leaves_window_and_panel_places_out_and_keeps_everything_else()
    {
        var exported = SettingsTransfer.ForExport(Source());

        Assert.Equal(new UiSettings().ConversionPanelHeight, exported.Ui.ConversionPanelHeight);
        Assert.False(exported.Ui.ConversionPanelExpanded);
        Assert.Equal(new LogPanelSettings(), exported.Ui.LogPanel);
        Assert.Empty(exported.Ui.CollapsedSettingsSections);
        Assert.True(exported.Ui.SidebarCollapsed);
        Assert.Equal("#123456", exported.Ui.Theme.CustomColor);
        Assert.Equal([HapRed], exported.Highlight.Rules);
        Assert.Equal("editor", exported.NetworkShares.Servers[0].UserName);
        Assert.True(exported.AllowOverwritingFiles);
    }

    [Fact]
    public void The_file_is_read_back_with_the_same_settings()
    {
        var reading = SettingsTransfer.Read(SettingsTransfer.Encode(Source()), AppSettings.Defaults);

        Assert.True(reading.IsOk);
        Assert.Equal(SettingsTransfer.ForExport(Source()), reading.Imported);
        Assert.Contains(reading.Groups, g => g.Title == "Highlight rules");
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("{\"theme\": 1}")]
    public void A_damaged_or_foreign_file_is_refused_with_a_message(string text)
    {
        var reading = SettingsTransfer.Read(text, AppSettings.Defaults);

        Assert.False(reading.IsOk);
        Assert.Empty(reading.Groups);
        Assert.StartsWith("This is not a Seek and Decode settings file", reading.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void A_file_of_a_newer_version_is_refused()
    {
        var reading = SettingsTransfer.Read("{\"version\": 999}", AppSettings.Defaults);

        Assert.False(reading.IsOk);
        Assert.Contains("newer version", reading.Problem, StringComparison.Ordinal);
    }

    [Fact]
    public void Nothing_checked_changes_nothing()
    {
        var current = SettingsCodec.Normalize(AppSettings.Defaults);

        Assert.Equal(current, SettingsTransfer.Apply(current, []));
    }

    [Fact]
    public void A_checked_value_replaces_the_current_one_and_unchecked_values_stay()
    {
        var current = SettingsCodec.Normalize(new AppSettings { Players = new PlayerSettings { MediaInfoPath = @"E:\Mine\MediaInfo.exe" } });
        var groups = Groups(current, Source());

        var result = SettingsTransfer.Apply(current, [Item(groups, "appearance/theme")]);

        Assert.Equal("#123456", result.Ui.Theme.CustomColor);
        Assert.False(result.Ui.SidebarCollapsed);
        Assert.Equal(@"E:\Mine\MediaInfo.exe", result.Players.MediaInfoPath);
        Assert.False(result.AllowOverwritingFiles);
    }

    [Fact]
    public void Every_element_of_a_list_is_its_own_item()
    {
        var imported = Source() with
        {
            Filters = new FilterSettings { Saved = [new SavedFilter("HAP only", new ListFilter()), new SavedFilter("Long", new ListFilter())] },
        };

        var filters = Groups(AppSettings.Defaults, imported).Single(g => g.Id == "files").Items.Where(i => i.Section == "Saved filters").ToList();

        Assert.Equal(["HAP only", "Long"], filters.Select(i => i.Title));
        Assert.All(filters, i => Assert.True(i.IsElement));
    }

    [Fact]
    public void An_element_with_the_same_name_is_replaced_in_its_place_and_a_new_one_is_added_at_the_end()
    {
        var current = SettingsCodec.Normalize(new AppSettings
        {
            Filters = new FilterSettings { Saved = [new SavedFilter("hap only", new ListFilter()), new SavedFilter("Mine", new ListFilter())] },
        });
        var inverted = new ListFilter { Invert = true };
        var imported = current with { Filters = new FilterSettings { Saved = [new SavedFilter("HAP only", inverted), new SavedFilter("New", new ListFilter())] } };
        var items = Groups(current, imported).SelectMany(g => g.Items).Where(i => i.Section == "Saved filters").ToList();

        var result = SettingsTransfer.Apply(current, items);

        Assert.Equal(["HAP only", "Mine", "New"], result.Filters.Saved.Select(f => f.Name));
        Assert.True(result.Filters.Saved[0].Filter.Invert);
        Assert.False(items[0].IsNew);
        Assert.True(items[1].IsNew);
    }

    [Fact]
    public void A_highlight_rule_with_the_same_condition_takes_the_imported_colour()
    {
        var current = SettingsCodec.Normalize(new AppSettings { Highlight = new HighlightSettings { Rules = [HapRed with { Color = HighlightSettings.NearestColor("#00FF00"), Value = "HAP" }] } });
        var item = Groups(current, Source()).Single(g => g.Id == "highlight").Items.Single();

        var result = SettingsTransfer.Apply(current, [item]);

        Assert.Equal(HapRed.Color, Assert.Single(result.Highlight.Rules).Color);
    }

    [Fact]
    public void A_watched_folder_keeps_its_number_here_and_a_new_one_gets_a_free_number()
    {
        var current = SettingsCodec.Normalize(new AppSettings
        {
            Watch = new WatchSettings { Folders = [new WatchedFolder { Id = 1, Path = @"E:\Drops" }, new WatchedFolder { Id = 2, Path = @"d:\incoming\" }] },
        });
        var imported = Source() with
        {
            Watch = new WatchSettings { Folders = [new WatchedFolder { Id = 1, Path = @"D:\Incoming", Subfolders = true }, new WatchedFolder { Id = 2, Path = @"F:\New" }] },
        };
        var items = Groups(current, imported).SelectMany(g => g.Items).Where(i => i.Section == "Watch folders" && i.IsElement).ToList();

        var result = SettingsTransfer.Apply(current, items);

        Assert.Equal([(1, @"E:\Drops"), (2, @"D:\Incoming"), (3, @"F:\New")], result.Watch.Folders.Select(f => (f.Id, f.Path)));
        Assert.True(result.Watch.Folders[1].Subfolders);
    }

    [Fact]
    public void Allow_overwriting_files_never_follows_its_group()
    {
        var items = Groups(AppSettings.Defaults, Source()).SelectMany(g => g.Items).ToList();

        Assert.False(items.Single(i => i.Id == "storage/overwrite").FollowsGroup);
        Assert.All(items.Where(i => i.Id != "storage/overwrite"), i => Assert.True(i.FollowsGroup));
    }

    [Fact]
    public void An_item_equal_to_this_pc_is_marked_unchanged()
    {
        var source = Source();
        var groups = Groups(source, source);

        Assert.All(groups.SelectMany(g => g.Items), i => Assert.False(i.Changed, i.Id));
        Assert.True(Item(Groups(AppSettings.Defaults, source), "appearance/theme").Changed);
    }

    [Fact]
    public void Applying_every_item_never_touches_window_and_panel_places()
    {
        var current = SettingsCodec.Normalize(new AppSettings
        {
            Ui = new UiSettings { ConversionPanelHeight = 333, LogPanel = new LogPanelSettings { DockedFraction = 0.4 }, CollapsedSettingsSections = ["storage"] },
        });

        var result = SettingsTransfer.Apply(current, Groups(current, Source()).SelectMany(g => g.Items));

        Assert.Equal(333, result.Ui.ConversionPanelHeight);
        Assert.Equal(0.4, result.Ui.LogPanel.DockedFraction);
        Assert.Equal(["storage"], result.Ui.CollapsedSettingsSections);
        Assert.Equal(SettingsTransfer.ForExport(Source()) with { Ui = result.Ui }, result);
    }

    [Fact]
    public void Item_ids_are_unique()
    {
        var imported = Source() with { Highlight = new HighlightSettings { Rules = [HapRed, HapRed with { Color = HighlightSettings.NearestColor("#0000FF") }] } };

        var ids = Groups(AppSettings.Defaults, imported).SelectMany(g => g.Items).Select(i => i.Id).ToList();

        Assert.Equal(ids.Count, ids.Distinct(StringComparer.Ordinal).Count());
    }

    [Fact]
    public void The_paths_of_the_checked_items_are_listed_for_the_check_on_this_pc()
    {
        var groups = Groups(AppSettings.Defaults, Source());
        var items = groups.SelectMany(g => g.Items).ToList();

        var all = SettingsTransfer.PathsOf(items);
        var onlyPlayers = SettingsTransfer.PathsOf(groups.Single(g => g.Id == "players").Items);

        Assert.Contains(new SettingsPath("MediaInfo", @"C:\Tools\MediaInfo.exe", SettingsPathKind.Program), all);
        Assert.Contains(new SettingsPath("Player for .mov", @"C:\VLC\vlc.exe", SettingsPathKind.Program), all);
        Assert.Contains(new SettingsPath("Watch folder", @"D:\Incoming", SettingsPathKind.Folder), all);
        Assert.Contains(new SettingsPath("Slideshow output folder", @"D:\Out", SettingsPathKind.Folder), all);
        Assert.DoesNotContain(all, p => p.Label == "Render Queue output folder");
        Assert.All(onlyPlayers, p => Assert.Equal(SettingsPathKind.Program, p.Kind));
        Assert.Equal(2, onlyPlayers.Count);
    }
}
