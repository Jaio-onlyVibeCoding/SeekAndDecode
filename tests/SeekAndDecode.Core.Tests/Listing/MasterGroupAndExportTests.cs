using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>The Master group and "Export rejected" (spec/40).</summary>
public class MasterGroupAndExportTests
{
    private const string Green = "#66E04C";

    private static readonly MediaInfo HapQ = new() { Kind = MediaKind.Video, VideoCodec = "HAP Q", Width = 1920, Height = 1080, FrameRate = 25 };

    private static AcceptedRule Rule(MediaField field, FilterOperator op, string value) => new(field, op, value, "");

    private static AcceptedRule Codec(string value) => Rule(MediaField.VideoCodec, FilterOperator.Is, value);

    private static AcceptedRule Rate(FilterOperator op, string value) => Rule(MediaField.FrameRate, op, value);

    private static AcceptedGroup Group(string name, params AcceptedRule[] rules) => new(name, true, Green, new(rules));

    [Fact]
    public void A_master_rule_applies_to_every_group()
    {
        var master = new[] { Rate(FilterOperator.AtLeast, "50") };
        var matcher = AcceptedMatcher.Create([Group("A", Codec("HAP Q")), Group("B", Codec("HAP Q"))], master);

        var result = matcher.Evaluate(HapQ);

        Assert.Equal(AcceptedVerdict.Rejected, result.Verdict);
        Assert.Contains("Frame rate is at least 50 (Master group): this file has 25", result.Reason);
    }

    [Fact]
    public void A_file_passing_the_master_rule_and_the_group_rule_is_in_the_group()
    {
        var group = Group("A", Codec("HAP Q"));

        Assert.Equal(group, AcceptedMatcher.Create([group], [Rate(FilterOperator.AtLeast, "25")]).Evaluate(HapQ).Group);
    }

    [Fact]
    public void A_group_rule_on_the_same_column_wins_over_the_master_only_in_that_group()
    {
        var own = Group("Own", Rate(FilterOperator.Is, "25"));
        var other = Group("Other", Codec("HAP Q"));
        var master = new[] { Rate(FilterOperator.AtLeast, "50") };

        Assert.Equal(own, AcceptedMatcher.Create([own], master).Evaluate(HapQ).Group);
        Assert.Equal(AcceptedVerdict.Rejected, AcceptedMatcher.Create([other], master).Evaluate(HapQ).Verdict);
    }

    [Fact]
    public void A_master_rule_on_another_column_still_applies_to_a_group_that_replaces_one()
    {
        var group = Group("A", Rate(FilterOperator.Is, "25"));
        var master = new[] { Rate(FilterOperator.AtLeast, "50"), Codec("H.264") };

        var result = AcceptedMatcher.Create([group], master).Evaluate(HapQ);

        Assert.Equal(AcceptedVerdict.Rejected, result.Verdict);
        Assert.Contains("Video codec is H.264", result.Reason);
        Assert.DoesNotContain("at least 50", result.Reason);
    }

    [Fact]
    public void A_group_rule_without_a_value_does_not_replace_the_master_rule()
    {
        var group = Group("A", Codec("HAP Q"), Rate(FilterOperator.Is, ""));

        Assert.Equal(AcceptedVerdict.Rejected, AcceptedMatcher.Create([group], [Rate(FilterOperator.AtLeast, "50")]).Evaluate(HapQ).Verdict);
    }

    [Fact]
    public void Rules_only_in_the_master_group_activate_nothing()
    {
        var master = new[] { Codec("H.264") };

        foreach (var matcher in new[]
        {
            AcceptedMatcher.Create([], master),
            AcceptedMatcher.Create([Group("Empty")], master),
            AcceptedMatcher.Create([Group("No value", Codec(""))], master),
            AcceptedMatcher.Create([Group("Off", Codec("HAP Q")) with { IsEnabled = false }], master),
        })
        {
            Assert.False(matcher.HasActiveGroups);
            Assert.Equal(AcceptedVerdict.Neutral, matcher.Evaluate(HapQ).Verdict);
        }
    }

    [Fact]
    public void A_master_rule_on_a_value_the_metadata_cannot_tell_is_left_out()
    {
        var notch = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "NotchLC", HasAlpha = true, PixelFormatFromDecoderOnly = true };
        var master = new[] { Rule(MediaField.AlphaChannel, FilterOperator.Yes, "") };

        Assert.Equal(0, AcceptedMatcher.Create([Group("A", Codec("NotchLC"))], master).SectionOf(notch));
        Assert.Equal(AcceptedMatcher.NotDecided, AcceptedMatcher.Create([Group("A", Rule(MediaField.AudioCodec, FilterOperator.Is, "AAC"))], master).SectionOf(notch));
    }

    [Fact]
    public void Master_rules_are_saved_and_read_and_a_file_without_them_has_none()
    {
        var settings = new AppSettings { Highlight = new HighlightSettings { MasterRules = new([Codec("HAP Q")]) } };

        var loaded = SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!;

        Assert.Equal(Codec("HAP Q"), Assert.Single(loaded.Highlight.MasterRules));
        Assert.Empty(SettingsCodec.Normalize(new AppSettings()).Highlight.MasterRules);
    }

    [Fact]
    public void The_rules_of_a_group_in_its_section_tooltip_name_the_master_ones()
    {
        var matcher = AcceptedMatcher.Create([Group("A", Codec("HAP Q"))], [Rate(FilterOperator.AtLeast, "50")]);

        Assert.Equal(["Frame rate is at least 50 (Master group)", "Video codec is HAP Q"], matcher.RuleTexts(0));
    }

    [Fact]
    public void The_copied_list_has_one_line_per_file_with_its_fields_divided_by_slashes_no_group_named_and_no_limit_of_groups()
    {
        var groups = Enumerable.Range(1, 7).Select(i => Group($"G{i}", Codec($"C{i}"))).ToArray();
        var matcher = AcceptedMatcher.Create(groups);

        var text = RejectedExport.ToText(matcher, [new RejectedFile("a.mov", HapQ), new RejectedFile("b.mov", HapQ)]);

        var lines = text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.StartsWith("a.mov // Video codec is C1: this file has HAP Q // Video codec is C2: ", lines[0]);
        Assert.Contains(" // Video codec is C7: ", lines[0]);
        Assert.DoesNotContain("G1", lines[0]);
        Assert.StartsWith("b.mov // ", lines[1]);
    }

    [Fact]
    public void The_export_does_not_name_the_Master_group_while_the_tooltip_still_does()
    {
        var rate = Rate(FilterOperator.AtLeast, "50");
        var matcher = AcceptedMatcher.Create([Group("Final", Codec("H.264")), Group("Proxy", Codec("AV1"))], [rate]);
        var files = new[] { new RejectedFile("a.mov", HapQ) };

        Assert.DoesNotContain("Master", RejectedExport.ToText(matcher, files));
        Assert.DoesNotContain("Master", RejectedExport.ToCsv(matcher, files, ","));
        Assert.Contains("Frame rate is at least 50: this file has 25", RejectedExport.ToText(matcher, files));
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(RejectedExport.ToText(matcher, files), "Frame rate"));
        Assert.Contains("(Master group)", matcher.Evaluate(HapQ).Reason);
    }

    [Fact]
    public void A_rule_several_groups_failed_shows_once_in_the_copied_list_and_in_the_csv()
    {
        var matcher = AcceptedMatcher.Create([Group("Final", Codec("H.264")), Group("Proxy", Codec("H.264"), Rate(FilterOperator.AtLeast, "50"))]);
        var files = new[] { new RejectedFile("a.mov", HapQ) };

        Assert.Equal(
            $"a.mov // Video codec is H.264: this file has HAP Q // Frame rate is at least 50: this file has 25{Environment.NewLine}",
            RejectedExport.ToText(matcher, files));
        Assert.Contains(",Video codec is H.264; Frame rate is at least 50", RejectedExport.ToCsv(matcher, files, ","));
    }

    [Fact]
    public void A_group_name_with_a_line_break_does_not_split_the_line_of_its_file()
    {
        var matcher = AcceptedMatcher.Create([Group("Two\r\nlines", Codec("H.264"))]);

        var text = RejectedExport.ToText(matcher, [new RejectedFile("a.mov", HapQ)]);

        Assert.Single(text.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries));
    }

    [Fact]
    public void The_csv_has_one_row_per_file_and_a_column_tested_twice_shows_once_as_actual()
    {
        var matcher = AcceptedMatcher.Create([Group("Final", Codec("H.264"), Rate(FilterOperator.AtLeast, "50")), Group("Proxy", Codec("AV1"))]);

        var csv = RejectedExport.ToCsv(matcher, [new RejectedFile("a.mov", HapQ)], ",");

        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);
        Assert.Equal(2, lines.Length);
        Assert.Equal("Name,Actual value,Required value", lines[0]);
        Assert.Equal("a.mov,Video codec: HAP Q; Frame rate: 25,Video codec is H.264; Frame rate is at least 50; Video codec is AV1", lines[1]);
    }

    [Fact]
    public void The_csv_leaves_out_a_rule_on_a_value_the_file_does_not_have()
    {
        var audio = new MediaInfo { Kind = MediaKind.Audio, AudioCodec = "AAC" };
        var matcher = AcceptedMatcher.Create([Group("A", Codec("H.264"), Rule(MediaField.AudioCodec, FilterOperator.Is, "PCM"))]);

        Assert.Contains("a.wav,Audio codec: AAC,Audio codec is PCM", RejectedExport.ToCsv(matcher, [new RejectedFile("a.wav", audio)], ","));
    }

    [Fact]
    public void Type_is_a_rule_with_is_and_is_not()
    {
        Assert.Contains(MediaField.Type, HighlightSettings.RuleFields);
        Assert.Equal([FilterOperator.Is, FilterOperator.IsNot], MediaCondition.RuleOperatorsFor(MediaField.Type));
        Assert.Equal(0, AcceptedMatcher.Create([Group("A", Rule(MediaField.Type, FilterOperator.Is, "video"))]).SectionOf(HapQ));
        Assert.Equal(AcceptedMatcher.Rejected, AcceptedMatcher.Create([Group("A", Rule(MediaField.Type, FilterOperator.IsNot, "Video"))]).SectionOf(HapQ));
    }

    [Theory]
    [InlineData(MediaField.AspectRatio)]
    [InlineData(MediaField.Resolution)]
    [InlineData(MediaField.AudioCodec)]
    [InlineData(MediaField.VideoCodec)]
    public void Text_columns_offer_only_is_and_is_not_in_rules_and_filters_keep_contains(MediaField field)
    {
        Assert.Equal([FilterOperator.Is, FilterOperator.IsNot], MediaCondition.RuleOperatorsFor(field));
        Assert.Contains(FilterOperator.Contains, MediaCondition.OperatorsFor(field));
    }

    [Theory]
    [InlineData("25", false)]
    [InlineData("50", true)]
    public void Numbers_offer_is_not_in_rules_and_not_in_filters(string value, bool matches)
    {
        Assert.Equal(
            [FilterOperator.AtLeast, FilterOperator.AtMost, FilterOperator.Between, FilterOperator.Is, FilterOperator.IsNot],
            MediaCondition.RuleOperatorsFor(MediaField.FrameRate));
        Assert.DoesNotContain(FilterOperator.IsNot, MediaCondition.OperatorsFor(MediaField.FrameRate));
        Assert.Equal(matches, MediaCondition.CompileRule(MediaField.FrameRate, FilterOperator.IsNot, value, "", out _)!(HapQ));
    }

    [Fact]
    public void Is_not_on_a_frame_rate_keeps_the_tolerance()
    {
        Assert.False(MediaCondition.CompileRule(MediaField.FrameRate, FilterOperator.IsNot, "25.005", "", out _)!(HapQ));
    }

    [Theory]
    [InlineData(FilterOperator.Contains, FilterOperator.Is)]
    [InlineData(FilterOperator.DoesNotContain, FilterOperator.IsNot)]
    public void A_rule_saved_with_contains_keeps_its_value_with_is_or_is_not(FilterOperator saved, FilterOperator now)
    {
        var rule = Assert.Single(HighlightSettings.NormalizeAccepted([Rule(MediaField.VideoCodec, saved, "HAP")]));

        Assert.Equal(now, rule.Operator);
        Assert.Equal("HAP", rule.Value);
    }

    [Theory]
    [InlineData(";", "a;b.mov", "\"a;b.mov\"")]
    [InlineData(",", "a;b.mov", "a;b.mov")]
    [InlineData(";", "say \"hi\".mov", "\"say \"\"hi\"\".mov\"")]
    [InlineData(";", "=cmd.mov", "'=cmd.mov")]
    [InlineData(";", "+1.mov", "'+1.mov")]
    [InlineData(";", "-1.mov", "'-1.mov")]
    [InlineData(";", "@x.mov", "'@x.mov")]
    public void A_csv_cell_is_quoted_when_needed_and_never_starts_like_a_formula(string separator, string name, string cell)
    {
        var matcher = AcceptedMatcher.Create([Group("A", Codec("H.264"))]);

        var row = RejectedExport.ToCsv(matcher, [new RejectedFile(name, HapQ)], separator).Split("\r\n")[1];

        Assert.StartsWith(cell + separator, row);
    }

    [Theory]
    [InlineData(@"D:\out\list.csv", @"D:\out\list.csv")]
    [InlineData(@"D:\out\LIST.CSV", @"D:\out\LIST.CSV")]
    [InlineData(@"D:\out\list", @"D:\out\list.csv")]
    [InlineData(@"D:\out\clip.mov", @"D:\out\clip.mov.csv")]
    public void The_file_always_ends_in_csv_so_it_cannot_replace_a_media_file(string typed, string path) =>
        Assert.Equal(path, RejectedExport.CsvPath(typed));
}
