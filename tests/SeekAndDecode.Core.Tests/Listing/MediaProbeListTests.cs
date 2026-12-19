using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>Analysis state of the listed files, filtering on analysed values (spec/30, spec/40), columns and settings.</summary>
public class MediaProbeListTests
{
    private static readonly MediaInfo HapQ = new() { Kind = MediaKind.Video, VideoCodec = "HAP Q", Width = 1920, Height = 1080, FrameRate = 25 };
    private static readonly MediaInfo H264 = new() { Kind = MediaKind.Video, VideoCodec = "H.264", Width = 1280, Height = 720, FrameRate = 30, HasAudio = true, AudioCodec = "AAC" };
    private static readonly MediaParseResult Failed = new(null, "damaged");

    private static MediaList Sample()
    {
        var list = new MediaList();
        list.Add(@"D:\M",
        [
            new FoundFile(@"D:\M\a.mov", 10, MediaKind.Video),
            new FoundFile(@"D:\M\b.mp4", 20, MediaKind.Video),
            new FoundFile(@"D:\M\c.mp4", 30, MediaKind.Video),
            new FoundFile(@"D:\M\d.mp4", 40, MediaKind.Video),
        ]);
        list.SetProbeResult(@"D:\M\a.mov", new MediaParseResult(HapQ, null));
        list.SetProbeResult(@"D:\M\b.mp4", new MediaParseResult(H264, null));
        list.SetProbeResult(@"D:\M\c.mp4", Failed);
        return list; // d.mp4 is still waiting
    }

    private static FilterCondition Codec(FilterOperator op, string value) => new(FilterField.VideoCodec, op, value);

    private static Dictionary<string, FilterOutcome> Outcomes(MediaList list, ListFilter filter)
    {
        var compiled = CompiledFilter.Compile(filter, null);
        return list.Files.ToDictionary(f => f.Name, compiled.Evaluate);
    }

    [Fact]
    public void Stop_marks_only_the_files_still_waiting_and_a_later_result_still_counts()
    {
        var list = Sample();

        Assert.Equal(1, list.StopWaitingFiles());

        Assert.Equal(0, list.PendingProbeCount);
        Assert.Equal(1, list.StoppedProbeCount);
        Assert.Equal(MediaProbeState.Done, list.Files.First(f => f.Name == "a.mov").ProbeState);

        list.SetProbeResult(@"D:\M\d.mp4", new MediaParseResult(HapQ, null));

        Assert.Equal(0, list.StoppedProbeCount);
        Assert.Equal(MediaProbeState.Done, list.Files.First(f => f.Name == "d.mp4").ProbeState);
        Assert.False(list.RecountProbeStates());
    }

    [Fact]
    public void Counts_follow_the_analysis_state()
    {
        var list = Sample();
        Assert.Equal(1, list.PendingProbeCount);
        Assert.Equal(1, list.FailedProbeCount);
        Assert.Equal("damaged", list.FindFile(@"D:\M\c.mp4")!.ProbeError);
        Assert.Equal(MediaProbeState.Failed, list.FindFile(@"D:\M\c.mp4")!.ProbeState);

        list.SetProbeResult(@"D:\M\c.mp4", new MediaParseResult(H264, null));
        Assert.Equal(0, list.FailedProbeCount);
        Assert.Null(list.FindFile(@"D:\M\c.mp4")!.ProbeError);

        list.Remove([list.FindFile(@"D:\M\d.mp4")!]);
        Assert.Equal(0, list.PendingProbeCount);
    }

    [Fact]
    public void A_timeout_is_counted_apart_from_an_unreadable_file_and_leaves_with_a_later_answer()
    {
        var list = Sample();
        var path = @"D:\M\d.mp4";

        list.SetProbeResult(path, new MediaParseResult(null, "No answer", TimedOut: true));

        Assert.Equal(MediaProbeState.TimedOut, list.FindFile(path)!.ProbeState);
        Assert.Equal("No answer", list.FindFile(path)!.ProbeError);
        Assert.Equal(1, list.TimedOutProbeCount);
        Assert.Equal(1, list.FailedProbeCount);
        Assert.Equal(0, list.PendingProbeCount);

        list.SetProbeResult(path, new MediaParseResult(H264, null));
        Assert.Equal(0, list.TimedOutProbeCount);

        list.SetProbeResult(path, new MediaParseResult(null, "No answer", TimedOut: true));
        list.Remove([list.FindFile(path)!]);
        Assert.Equal(0, list.TimedOutProbeCount);
    }

    [Fact]
    public void A_filter_leaves_a_timeout_open()
    {
        var list = Sample();
        list.SetProbeResult(@"D:\M\d.mp4", new MediaParseResult(null, "No answer", TimedOut: true));

        Assert.Equal(FilterOutcome.Unknown, Outcomes(list, new ListFilter { Conditions = new([Codec(FilterOperator.Is, "HAP Q")]) })["d.mp4"]);
    }

    [Fact]
    public void A_file_passed_over_is_counted_apart_is_no_error_and_can_go_back_to_waiting()
    {
        var list = Sample();
        var path = @"D:\M\d.mp4";

        list.SetProbeResult(path, new MediaParseResult(null, null, NotAnalysed: true));

        Assert.Equal(MediaProbeState.NotAnalysed, list.FindFile(path)!.ProbeState);
        Assert.Null(list.FindFile(path)!.ProbeError);
        Assert.Equal(1, list.NotAnalysedProbeCount);
        Assert.Equal(0, list.PendingProbeCount);
        Assert.Equal(1, list.FailedProbeCount);

        Assert.Equal([list.FindFile(path)!], list.ReopenNotAnalysed());

        Assert.Equal(MediaProbeState.Pending, list.FindFile(path)!.ProbeState);
        Assert.Equal(0, list.NotAnalysedProbeCount);
        Assert.Equal(1, list.PendingProbeCount);
        Assert.Empty(list.ReopenNotAnalysed());
    }

    [Fact]
    public void A_result_for_a_file_no_longer_listed_is_ignored()
    {
        var list = Sample();
        Assert.Null(list.SetProbeResult(@"D:\M\gone.mp4", Failed));
        Assert.Equal(1, list.FailedProbeCount);
    }

    [Fact]
    public void Clear_resets_the_counts()
    {
        var list = Sample();
        list.Clear();
        Assert.Equal(0, list.PendingProbeCount);
        Assert.Equal(0, list.FailedProbeCount);
        Assert.Empty(list.TakeNewFiles());
    }

    [Fact]
    public void New_files_are_handed_out_once_and_removed_ones_are_left_out()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\a.mp4", 1, MediaKind.Video), new FoundFile(@"D:\M\b.mp4", 1, MediaKind.Video)]);
        list.Remove([list.FindFile(@"D:\M\a.mp4")!]);
        Assert.Equal(["b.mp4"], list.TakeNewFiles().Select(f => f.Name));
        Assert.Empty(list.TakeNewFiles());
        list.Add(@"D:\M", [new FoundFile(@"D:\M\b.mp4", 1, MediaKind.Video)]); // duplicate
        Assert.Empty(list.TakeNewFiles());
    }

    [Fact]
    public void Rename_keeps_the_analysis()
    {
        var list = Sample();
        var renamed = list.RenameFile(@"D:\M\a.mov", @"D:\M\z.mov")!;
        Assert.Same(HapQ, renamed.Media);
        Assert.Equal(MediaProbeState.Done, renamed.ProbeState);

        var failed = list.RenameFile(@"D:\M\c.mp4", @"D:\M\y.mp4")!;
        Assert.Equal("damaged", failed.ProbeError);
        Assert.Equal(1, list.FailedProbeCount);

        var pending = list.RenameFile(@"D:\M\d.mp4", @"D:\M\x.mp4")!;
        Assert.Equal(MediaProbeState.Pending, pending.ProbeState);
        Assert.Equal(1, list.PendingProbeCount);
    }

    [Fact]
    public void Rename_of_a_file_not_yet_handed_out_hands_out_the_new_name()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\a.mp4", 1, MediaKind.Video)]);
        list.RenameFile(@"D:\M\a.mp4", @"D:\M\b.mp4");
        Assert.Equal(["b.mp4"], list.TakeNewFiles().Select(f => f.Name));
    }

    [Fact]
    public void Analysed_kind_wins_over_the_extension()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\voice.mp4", 1, MediaKind.Video)]);
        var file = list.FindFile(@"D:\M\voice.mp4")!;
        Assert.Equal(MediaKind.Video, file.EffectiveKind);

        list.SetProbeResult(file.Path, new MediaParseResult(new MediaInfo { Kind = MediaKind.Audio, HasAudio = true }, null));
        Assert.Equal(MediaKind.Audio, file.EffectiveKind);
        Assert.Equal("Audio", ListColumns.ReadFile(file, ListColumn.Type).Text);
        var audioOnly = new ListFilter { Conditions = new([new FilterCondition(FilterField.Type, FilterOperator.Is, "audio")]) };
        Assert.Equal(FilterOutcome.Match, Outcomes(list, audioOnly)["voice.mp4"]);
    }

    [Fact]
    public void Media_condition_leaves_unknown_files_open()
    {
        var outcomes = Outcomes(Sample(), new ListFilter { Conditions = new([Codec(FilterOperator.Is, "HAP Q")]) });
        Assert.Equal(FilterOutcome.Match, outcomes["a.mov"]);
        Assert.Equal(FilterOutcome.NoMatch, outcomes["b.mp4"]);
        Assert.Equal(FilterOutcome.Unknown, outcomes["c.mp4"]);
        Assert.Equal(FilterOutcome.Unknown, outcomes["d.mp4"]);
    }

    [Fact]
    public void Negative_condition_does_not_include_files_not_analysed()
    {
        var outcomes = Outcomes(Sample(), new ListFilter { Conditions = new([Codec(FilterOperator.IsNot, "HAP Q")]) });
        Assert.Equal(FilterOutcome.NoMatch, outcomes["a.mov"]);
        Assert.Equal(FilterOutcome.Match, outcomes["b.mp4"]);
        Assert.Equal(FilterOutcome.Unknown, outcomes["d.mp4"]);
    }

    [Fact]
    public void Inverting_does_not_include_files_not_analysed()
    {
        var outcomes = Outcomes(Sample(), new ListFilter { Conditions = new([Codec(FilterOperator.Is, "HAP Q")]), Invert = true });
        Assert.Equal(FilterOutcome.NoMatch, outcomes["a.mov"]);
        Assert.Equal(FilterOutcome.Match, outcomes["b.mp4"]);
        Assert.Equal(FilterOutcome.Unknown, outcomes["c.mp4"]);
        Assert.Equal(FilterOutcome.Unknown, outcomes["d.mp4"]);
    }

    [Fact]
    public void A_condition_that_settles_the_answer_needs_no_analysis()
    {
        var name = new FilterCondition(FilterField.Name, FilterOperator.Contains, "d.mp4");
        var other = new FilterCondition(FilterField.Name, FilterOperator.Contains, "nothing");

        // Any: the name passes, the unknown codec does not matter
        Assert.Equal(FilterOutcome.Match, Outcomes(Sample(), new ListFilter { Conditions = new([name, Codec(FilterOperator.Is, "X")]), Match = FilterMatch.Any })["d.mp4"]);

        // All: the name fails, the unknown codec does not matter
        Assert.Equal(FilterOutcome.NoMatch, Outcomes(Sample(), new ListFilter { Conditions = new([other, Codec(FilterOperator.Is, "X")]) })["d.mp4"]);

        // Any with nothing passing: still open because of the unknown value
        Assert.Equal(FilterOutcome.Unknown, Outcomes(Sample(), new ListFilter { Conditions = new([other, Codec(FilterOperator.Is, "X")]), Match = FilterMatch.Any })["d.mp4"]);
    }

    [Fact]
    public void Quick_search_rejects_before_the_analysis_matters()
    {
        var compiled = CompiledFilter.Compile(new ListFilter { Conditions = new([Codec(FilterOperator.Is, "HAP Q")]) }, "a.mov");
        var list = Sample();
        Assert.Equal(FilterOutcome.NoMatch, compiled.Evaluate(list.FindFile(@"D:\M\d.mp4")!));
        Assert.True(compiled.UsesMedia);
        Assert.False(CompiledFilter.Compile(ListFilter.Empty, "a").UsesMedia);
    }

    [Fact]
    public void Every_media_filter_field_offers_operators_and_reads_a_value()
    {
        foreach (var field in Enum.GetValues<FilterField>())
        {
            Assert.NotEmpty(ListFilter.OperatorsFor(field));
        }

        var compiled = CompiledFilter.Compile(new ListFilter { Conditions = new([new FilterCondition(FilterField.Width, FilterOperator.AtLeast, "1920")]) }, null);
        var list = Sample();
        Assert.True(compiled.Matches(list.FindFile(@"D:\M\a.mov")!));
        Assert.False(compiled.Matches(list.FindFile(@"D:\M\b.mp4")!));
    }

    [Fact]
    public void A_number_that_cannot_be_read_is_reported_and_skipped()
    {
        var compiled = CompiledFilter.Compile(new ListFilter { Conditions = new([new FilterCondition(FilterField.Width, FilterOperator.AtLeast, "wide")]) }, null);
        Assert.Single(compiled.Errors);
        Assert.False(compiled.IsActive);
    }

    [Fact]
    public void Saved_filter_with_media_conditions_survives_the_settings()
    {
        var saved = new SavedFilter("HAP big", new ListFilter
        {
            Conditions = new([Codec(FilterOperator.Contains, "HAP"), new FilterCondition(FilterField.Width, FilterOperator.Between, "1920", "3840"), new FilterCondition(FilterField.AlphaChannel, FilterOperator.Yes)]),
        });
        var settings = AppSettings.Defaults with { Filters = new FilterSettings { Saved = new([saved]) } };
        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(settings));
        Assert.Equal(saved, decoded.Settings!.Filters.Saved[0]);
    }

    // Columns

    [Fact]
    public void Default_columns_are_the_ones_in_the_spec_with_size_last()
    {
        var shown = ListColumns.Defaults.Where(c => c.Visible).Select(c => c.Column);
        Assert.Equal([ListColumn.Name, ListColumn.Extension, ListColumn.VideoCodec, ListColumn.Resolution, ListColumn.FrameRate, ListColumn.Size], shown);
        Assert.Equal(ListColumn.Size, ListColumns.All[^1]);
        Assert.Equal(ListColumn.Name, ListColumns.All[0]);
        Assert.False(ListColumns.IsVisibleByDefault(ListColumn.AlphaChannel));
        Assert.False(ListColumns.IsVisibleByDefault(ListColumn.BitDepth));
        Assert.False(ListColumns.IsVisibleByDefault(ListColumn.Interlaced));
        Assert.False(ListColumns.IsVisibleByDefault(ListColumn.NameAlerts));
        Assert.Equal(360, ListColumns.DefaultWidth(ListColumn.Name));
    }

    [Fact]
    public void Normalize_repairs_what_was_saved()
    {
        var saved = new ColumnSetting?[]
        {
            new(ListColumn.Size, false, 200),
            new(ListColumn.Name, false, 1), // Name cannot be hidden; too narrow
            new(ListColumn.Size, true, 300), // duplicate: the first one counts
            new((ListColumn)999, true, 100), // unknown column from a newer version
            new(ListColumn.Bitrate, true, double.NaN),
            null,
        };
        var result = ListColumns.Normalize(saved);

        // The saved order is kept (decision M5-12); the columns it lacks follow in the starting order
        Assert.Equal(
            new[] { ListColumn.Size, ListColumn.Name, ListColumn.Bitrate }.Concat(ListColumns.All.Where(c => c is not (ListColumn.Size or ListColumn.Name or ListColumn.Bitrate))),
            result.Select(c => c.Column));
        var name = result.First(c => c.Column == ListColumn.Name);
        Assert.True(name.Visible);
        Assert.Equal(ListColumns.MinWidth, name.Width);
        var size = result.First(c => c.Column == ListColumn.Size);
        Assert.False(size.Visible);
        Assert.Equal(200, size.Width);
        var bitrate = result.First(c => c.Column == ListColumn.Bitrate);
        Assert.True(bitrate.Visible);
        Assert.Equal(ListColumns.DefaultWidth(ListColumn.Bitrate), bitrate.Width);
        Assert.True(result.First(c => c.Column == ListColumn.Extension).Visible);
    }

    [Fact]
    public void Columns_survive_the_settings_file_and_an_old_file_gets_the_defaults()
    {
        var columns = ListColumns.Normalize([new ColumnSetting(ListColumn.BitDepth, true, 123), new ColumnSetting(ListColumn.Size, false, 88)]);
        var settings = AppSettings.Defaults with { Ui = new UiSettings { Columns = columns } };
        Assert.Equal(columns, SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!.Ui.Columns);
        Assert.Equal(ListColumns.Defaults, SettingsCodec.Decode("{\"version\":1}").Settings!.Ui.Columns);
    }

    [Fact]
    public void File_cells()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\my clip.MP4", 2048, MediaKind.Video)]);
        var file = list.FindFile(@"D:\M\my clip.MP4")!;
        Assert.Equal("mp4", ListColumns.ReadFile(file, ListColumn.Extension).Text);
        Assert.Equal("Video", ListColumns.ReadFile(file, ListColumn.Type).Text);
        Assert.Equal("2.00 KB", ListColumns.ReadFile(file, ListColumn.Size).Text);
        Assert.Equal("space", ListColumns.ReadFile(file, ListColumn.NameAlerts).Text);
        Assert.Equal("", ListColumns.ReadFile(file, ListColumn.VideoCodec).Text); // not analysed yet

        list.SetProbeResult(file.Path, new MediaParseResult(H264, null));
        Assert.Equal("H.264", ListColumns.ReadFile(file, ListColumn.VideoCodec).Text);
        Assert.Equal("1280x720", ListColumns.ReadFile(file, ListColumn.Resolution).Text);
        Assert.Equal("921,600", ListColumns.ReadFile(file, ListColumn.TotalPixels).Text);
    }

    // Highlight rules

    private static HighlightRule Rule(MediaField field, FilterOperator op, string value, string color, string value2 = "") => new(field, op, value, value2, color);

    [Fact]
    public void First_matching_rule_wins_and_each_rule_colours_only_its_own_field()
    {
        var matcher = HighlightMatcher.Create(
        [
            Rule(MediaField.VideoCodec, FilterOperator.IsNot, "H.264", "#111111"),
            Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "#222222"),
            Rule(MediaField.Resolution, FilterOperator.Is, "1920x1080", "#333333"),
            Rule(MediaField.FrameRate, FilterOperator.Is, "25", "#444444"),
        ]);
        Assert.Equal("#111111", matcher.ColorFor(HapQ, MediaField.VideoCodec));
        Assert.Equal("#333333", matcher.ColorFor(HapQ, MediaField.Resolution));
        Assert.Equal("#444444", matcher.ColorFor(HapQ, MediaField.FrameRate));
        Assert.Null(matcher.ColorFor(HapQ, MediaField.Width));
        Assert.Null(matcher.ColorFor(H264, MediaField.VideoCodec));
    }

    [Fact]
    public void An_empty_cell_is_never_coloured_even_by_a_negative_rule()
    {
        var matcher = HighlightMatcher.Create([Rule(MediaField.AudioCodec, FilterOperator.IsNot, "AAC", "#111111")]);
        Assert.Null(matcher.ColorFor(HapQ, MediaField.AudioCodec));
    }

    [Fact]
    public void Number_and_yes_no_rules()
    {
        var matcher = HighlightMatcher.Create(
        [
            Rule(MediaField.Width, FilterOperator.AtLeast, "3840", "#111111"),
            Rule(MediaField.Width, FilterOperator.Between, "1000", "#222222", "2000"),
            Rule(MediaField.AlphaChannel, FilterOperator.Yes, "", "#333333"),
        ]);
        Assert.Equal("#222222", matcher.ColorFor(HapQ, MediaField.Width));
        Assert.Equal("#333333", matcher.ColorFor(HapQ with { HasAlpha = true }, MediaField.AlphaChannel));
        Assert.Null(matcher.ColorFor(HapQ with { HasAlpha = false }, MediaField.AlphaChannel));
    }

    [Fact]
    public void Rules_with_an_empty_or_unreadable_value_do_nothing()
    {
        var matcher = HighlightMatcher.Create(
        [
            Rule(MediaField.VideoCodec, FilterOperator.Is, "", "#111111"),
            Rule(MediaField.Width, FilterOperator.AtLeast, "wide", "#222222"),
        ]);
        Assert.Null(matcher.ColorFor(HapQ, MediaField.VideoCodec));
        Assert.Null(matcher.ColorFor(HapQ, MediaField.Width));
    }

    [Fact]
    public void Rules_survive_the_settings_file_in_order_and_broken_ones_are_repaired()
    {
        var rules = new HighlightRule[]
        {
            Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "#FF9933"),
            Rule(MediaField.FrameRate, FilterOperator.Between, "24", "#66E04C", "30"),
        };
        var settings = AppSettings.Defaults with { Highlight = new HighlightSettings { Rules = new(rules) } };
        Assert.Equal(rules, SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!.Highlight.Rules);

        var repaired = HighlightSettings.Normalize(
        [
            null,
            Rule(MediaField.HasAudio, FilterOperator.Yes, "", "#FF0000"), // filter only
            Rule(MediaField.Width, FilterOperator.Contains, "1", "not a colour"),
        ]);
        var only = Assert.Single(repaired);
        Assert.Equal(FilterOperator.AtLeast, only.Operator);
        Assert.Equal(HighlightSettings.DefaultColor, only.Color);
    }

    [Fact]
    public void Number_of_rules_is_limited()
    {
        var many = Enumerable.Range(0, HighlightSettings.MaxRules + 20).Select(i => Rule(MediaField.Width, FilterOperator.AtLeast, "1", "#FFFFFF"));
        Assert.Equal(HighlightSettings.MaxRules, HighlightSettings.Normalize(many).Count);
    }
}
