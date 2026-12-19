using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Listing;

public class ListFilterTests
{
    private const long Mb = 1024 * 1024;

    private static MediaList Sample()
    {
        var list = new MediaList();
        list.Add(@"D:\M",
        [
            new FoundFile(@"D:\M\Intro clip.mp4", 700 * Mb, MediaKind.Video),
            new FoundFile(@"D:\M\logo.png", 2 * Mb, MediaKind.Image),
            new FoundFile(@"D:\M\Music\theme.wav", 50 * Mb, MediaKind.Audio),
            new FoundFile(@"D:\M\Music\theme_v2.WAV", 60 * Mb, MediaKind.Audio),
            new FoundFile(@"D:\M\Renders\final_001.mov", 3000 * Mb, MediaKind.Video),
        ]);
        return list;
    }

    private static string[] Matching(MediaList list, ListFilter? filter, string? quick = null)
    {
        var compiled = CompiledFilter.Compile(filter, quick);
        return [.. list.Files.Where(compiled.Matches).Select(f => f.Name).Order(StringComparer.Ordinal)];
    }

    private static ListFilter Where(params FilterCondition[] conditions) => new() { Conditions = new(conditions) };

    private static FilterCondition C(FilterField field, FilterOperator op, string value = "", string value2 = "") => new(field, op, value, value2);

    [Fact]
    public void Quick_search_matches_part_of_the_name_ignoring_case_or_a_wildcard_pattern()
    {
        var list = Sample();

        Assert.Equal(["theme.wav", "theme_v2.WAV"], Matching(list, null, "THEME"));
        Assert.Equal(["final_001.mov"], Matching(list, null, "f*_0??.mov"));
        Assert.Equal(5, Matching(list, null, "  ").Length);
        Assert.False(CompiledFilter.Compile(null, " ").IsActive);
    }

    [Fact]
    public void Quick_search_with_folders_shows_a_matching_folder_with_everything_inside()
    {
        var list = Sample();
        string[] Folders(string quick) =>
            [.. list.Files.Where(CompiledFilter.Compile(null, quick, searchFolders: true).Matches).Select(f => f.Name).Order(StringComparer.Ordinal)];

        // Decision R1-2: "music" matches the Music folder, so both its files are shown although their names do not match.
        Assert.Equal(["theme.wav", "theme_v2.WAV"], Folders("music"));
        Assert.Empty(Matching(list, null, "music"));
        Assert.Equal(["final_001.mov"], Folders("Rend*"));

        // A file matching by its own name still passes.
        Assert.Equal(["logo.png"], Folders("logo"));

        // The root folder counts by its own name (M), not by its full path: "D:" matches nothing.
        Assert.Empty(Folders("D:"));
        Assert.Equal(5, Folders("m").Length);
    }

    [Fact]
    public void Name_operators()
    {
        var list = Sample();

        Assert.Equal(["Intro clip.mp4"], Matching(list, Where(C(FilterField.Name, FilterOperator.StartsWith, "intro"))));
        Assert.Equal(["logo.png"], Matching(list, Where(C(FilterField.Name, FilterOperator.EndsWith, ".PNG"))));
        Assert.Equal(["logo.png"], Matching(list, Where(C(FilterField.Name, FilterOperator.Is, "Logo.png"))));
        Assert.Equal(3, Matching(list, Where(C(FilterField.Name, FilterOperator.DoesNotContain, "theme"))).Length);
        Assert.Equal(["theme.wav", "theme_v2.WAV"], Matching(list, Where(C(FilterField.Name, FilterOperator.MatchesPattern, "theme*"))));
        Assert.Equal(["final_001.mov", "theme_v2.WAV"], Matching(list, Where(C(FilterField.Name, FilterOperator.MatchesRegex, @"_(v|0)\d"))));
    }

    [Fact]
    public void A_star_in_a_name_folder_or_extension_value_stands_for_any_characters()
    {
        var list = Sample();

        Assert.Equal(["theme.wav", "theme_v2.WAV"], Matching(list, Where(C(FilterField.Name, FilterOperator.Is, "THEME*.wav"))));
        Assert.Equal(["theme_v2.WAV"], Matching(list, Where(C(FilterField.Name, FilterOperator.Contains, "e_*2"))));
        Assert.Equal(["Intro clip.mp4", "final_001.mov"], Matching(list, Where(C(FilterField.Name, FilterOperator.StartsWith, "*i*l"))));
        Assert.Equal(["final_001.mov", "theme.wav", "theme_v2.WAV"], Matching(list, Where(C(FilterField.Name, FilterOperator.EndsWith, "*.*v"))));
        Assert.Equal(["Intro clip.mp4", "logo.png", "theme.wav", "theme_v2.WAV"], Matching(list, Where(C(FilterField.Name, FilterOperator.DoesNotContain, "_*0"))));
        Assert.Equal(["final_001.mov"], Matching(list, Where(C(FilterField.Folder, FilterOperator.StartsWith, @"D:\*ers"))));
        Assert.Equal(["Intro clip.mp4", "logo.png"], Matching(list, Where(C(FilterField.Folder, FilterOperator.DoesNotContain, @"\M*\"))));
        Assert.Equal(["final_001.mov", "logo.png"], Matching(list, Where(C(FilterField.Extension, FilterOperator.Is, "m*v, png"))));
        Assert.Equal(["Intro clip.mp4", "logo.png", "theme.wav", "theme_v2.WAV"], Matching(list, Where(C(FilterField.Extension, FilterOperator.IsNot, "*.m*v"))));

        // Without a star the value is plain text: a dot or a bracket means itself.
        Assert.Empty(Matching(list, Where(C(FilterField.Name, FilterOperator.Contains, "theme.."))));
    }

    [Fact]
    public void A_bad_regular_expression_is_reported_and_skipped()
    {
        var compiled = CompiledFilter.Compile(Where(C(FilterField.Name, FilterOperator.MatchesRegex, "([a")), null);

        Assert.False(compiled.IsActive);
        Assert.StartsWith("Condition 1: the regular expression is not valid", Assert.Single(compiled.Errors), StringComparison.Ordinal);
    }

    [Fact]
    public void Extension_list_type_and_folder()
    {
        var list = Sample();

        Assert.Equal(["final_001.mov", "theme.wav", "theme_v2.WAV"], Matching(list, Where(C(FilterField.Extension, FilterOperator.Is, ".wav, mov"))));
        Assert.Equal(["Intro clip.mp4", "logo.png"], Matching(list, Where(C(FilterField.Extension, FilterOperator.IsNot, "wav;mov"))));
        Assert.Equal(["logo.png"], Matching(list, Where(C(FilterField.Type, FilterOperator.Is, "image"))));
        Assert.Equal(3, Matching(list, Where(C(FilterField.Type, FilterOperator.IsNot, "Audio"))).Length);
        Assert.Equal(["final_001.mov"], Matching(list, Where(C(FilterField.Folder, FilterOperator.Contains, "render"))));
        Assert.Equal(3, Matching(list, Where(C(FilterField.Folder, FilterOperator.DoesNotContain, "music"))).Length);
        Assert.Single(CompiledFilter.Compile(Where(C(FilterField.Type, FilterOperator.Is, "movie")), null).Errors);
    }

    [Theory]
    [InlineData("700 MB", 700 * Mb)]
    [InlineData("1.5GB", 1536 * Mb)]
    [InlineData("1,5 gb", 1536 * Mb)]
    [InlineData("500 kb", 500 * 1024)]
    [InlineData("12345", 12345)]
    [InlineData("3 bytes", 3)]
    public void Sizes_are_read_with_units_base_1024(string text, long expected)
    {
        Assert.True(CompiledFilter.TryParseSize(text, out var bytes));
        Assert.Equal(expected, bytes);
    }

    [Theory]
    [InlineData("")]
    [InlineData("MB")]
    [InlineData("5 parsecs")]
    [InlineData("-5")]
    public void Bad_sizes_are_refused(string text) => Assert.False(CompiledFilter.TryParseSize(text, out _));

    [Fact]
    public void Size_at_least_at_most_and_between_in_any_order()
    {
        var list = Sample();

        Assert.Equal(["Intro clip.mp4", "final_001.mov"], Matching(list, Where(C(FilterField.Size, FilterOperator.AtLeast, "700 MB"))));
        Assert.Equal(["logo.png"], Matching(list, Where(C(FilterField.Size, FilterOperator.AtMost, "2 MB"))));
        Assert.Equal(["theme.wav", "theme_v2.WAV"], Matching(list, Where(C(FilterField.Size, FilterOperator.Between, "100 MB", "10 MB"))));
        Assert.Single(CompiledFilter.Compile(Where(C(FilterField.Size, FilterOperator.AtLeast, "big")), null).Errors);
    }

    [Fact]
    public void Name_alerts_and_checked_conditions()
    {
        var list = Sample();
        list.SetChecked(list.FindFile(@"D:\M\logo.png")!, true);

        Assert.Equal(["Intro clip.mp4"], Matching(list, Where(C(FilterField.NameAlerts, FilterOperator.Yes))));
        Assert.Equal(["logo.png"], Matching(list, Where(C(FilterField.Checked, FilterOperator.Yes))));
        Assert.Equal(4, Matching(list, Where(C(FilterField.Checked, FilterOperator.No))).Length);
    }

    [Fact]
    public void All_any_invert_and_quick_search_combine()
    {
        var list = Sample();
        var video = C(FilterField.Type, FilterOperator.Is, "video");
        var big = C(FilterField.Size, FilterOperator.AtLeast, "1 GB");

        Assert.Equal(["final_001.mov"], Matching(list, Where(video, big)));
        Assert.Equal(["Intro clip.mp4", "final_001.mov"], Matching(list, Where(video, big) with { Match = FilterMatch.Any }));
        Assert.Equal(["Intro clip.mp4", "logo.png", "theme.wav", "theme_v2.WAV"], Matching(list, Where(video, big) with { Invert = true }));

        // The quick search always narrows, also an inverted filter
        Assert.Equal(["theme.wav", "theme_v2.WAV"], Matching(list, Where(video) with { Invert = true }, "theme"));
    }

    [Fact]
    public void Conditions_without_a_value_hide_nothing()
    {
        var compiled = CompiledFilter.Compile(Where(C(FilterField.Name, FilterOperator.Contains, " "), C(FilterField.Size, FilterOperator.Between, "1 MB")), null);

        Assert.False(compiled.IsActive);
        Assert.Empty(compiled.Errors);
    }

    [Fact]
    public void Filtered_list_shows_only_folders_with_matching_files_and_commands_reach_only_them()
    {
        var list = Sample();
        var compiled = CompiledFilter.Compile(null, "theme");
        list.Filter = compiled.Matches;

        Assert.Equal([@"D:\M", "Music", "theme.wav", "theme_v2.WAV"], list.Flatten().Select(r => r.Node.Name));
        Assert.Equal(2, list.ScopeFileCount);

        list.SetAllChecked(true);
        Assert.Equal(2, list.CheckedCount);
        Assert.Equal(CheckState.Checked, list.AllCheckState);

        // A folder check box checks only its matching files
        list.SetAllChecked(false);
        list.SetChecked(list.Roots[0], true);
        Assert.Equal(2, list.CheckedCount);

        list.InvertChecked();
        Assert.Equal(0, list.CheckedCount);

        // Remove checked leaves hidden checked files alone
        list.Filter = null;
        list.SetChecked(list.FindFile(@"D:\M\logo.png")!, true);
        list.SetChecked(list.FindFile(@"D:\M\Music\theme.wav")!, true);
        list.Filter = compiled.Matches;
        Assert.Equal(1, list.ScopeCheckedCount);
        Assert.Equal(1, list.RemoveChecked());
        Assert.NotNull(list.FindFile(@"D:\M\logo.png"));
        Assert.Null(list.FindFile(@"D:\M\Music\theme.wav"));
    }

    [Fact]
    public void Collapsed_folders_with_matches_stay_visible()
    {
        var list = Sample();
        MediaList.SetExpanded(list.Roots[0].Folders.Single(f => f.Name == "Music"), false);
        list.Filter = CompiledFilter.Compile(null, "theme").Matches;

        Assert.Equal([@"D:\M", "Music"], list.Flatten().Select(r => r.Node.Name));
    }

    [Fact]
    public void Only_alerts_also_limits_the_commands()
    {
        var list = Sample();
        list.OnlyAlerts = true;

        list.SetAllChecked(true);

        Assert.Equal(1, list.CheckedCount); // "Intro clip.mp4" has a space
    }

    [Fact]
    public void Saved_filters_are_normalised_and_survive_a_round_trip()
    {
        var good = new SavedFilter(" Big video ", Where(C(FilterField.Type, FilterOperator.Is, "video"), C(FilterField.Size, FilterOperator.Yes, "x")));
        var settings = AppSettings.Defaults with
        {
            Filters = new FilterSettings
            {
                Saved = new([good, new SavedFilter("big VIDEO", ListFilter.Empty), new SavedFilter("  ", ListFilter.Empty)]),
            },
        };

        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!;

        var saved = Assert.Single(decoded.Filters.Saved);
        Assert.Equal("Big video", saved.Name);
        Assert.Equal([C(FilterField.Type, FilterOperator.Is, "video")], saved.Filter.Conditions); // Size + Yes is not a valid pair
        Assert.Contains("\"field\": \"Type\"", SettingsCodec.Encode(settings), StringComparison.Ordinal); // readable enums
    }

    [Fact]
    public void Every_field_offers_operators_and_the_default_comes_first()
    {
        foreach (var field in Enum.GetValues<FilterField>())
        {
            Assert.NotEmpty(ListFilter.OperatorsFor(field));
        }

        Assert.Equal(FilterOperator.Contains, ListFilter.OperatorsFor(FilterField.Name)[0]);
    }
}
