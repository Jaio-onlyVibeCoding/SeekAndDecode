using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Theme;

namespace SeekAndDecode.Core.Tests.Listing;

public class AcceptedFilesTests
{
    private const string Green = "#66E04C";
    private const string Orange = "#FF9933";

    private static readonly MediaInfo HapQ = new() { Kind = MediaKind.Video, VideoCodec = "HAP Q", Width = 1920, Height = 1080, FrameRate = 25 };

    private static AcceptedRule Rule(MediaField field, FilterOperator op, string value, string value2 = "") => new(field, op, value, value2);

    private static AcceptedGroup Group(string name, params AcceptedRule[] rules) => new(name, true, Green, new(rules));

    private static AcceptedMatcher Matcher(params AcceptedRule[] rules) => AcceptedMatcher.Create([Group("Main", rules)]);

    [Fact]
    public void No_rules_no_values_and_empty_rules_leave_the_file_neutral()
    {
        Assert.Equal(AcceptedVerdict.Neutral, AcceptedMatcher.Empty.Evaluate(HapQ).Verdict);
        var matcher = Matcher(Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q"));

        // Waiting, timeout, passed over and unreadable files have no values
        Assert.Equal(AcceptedResult.None, matcher.Evaluate(null));

        // A rule still being written does nothing
        Assert.Equal(AcceptedResult.None, Matcher(Rule(MediaField.VideoCodec, FilterOperator.Is, "")).Evaluate(HapQ));
        Assert.Equal(AcceptedResult.None, Matcher(Rule(MediaField.Width, FilterOperator.AtLeast, "abc")).Evaluate(HapQ));
    }

    [Fact]
    public void Accepted_when_every_rule_of_the_group_matches_and_the_row_takes_the_colour_of_the_group()
    {
        var group = new AcceptedGroup("Final", true, Orange, new(
        [
            Rule(MediaField.VideoCodec, FilterOperator.Is, "hap q"),
            Rule(MediaField.Width, FilterOperator.Between, "1000", "2000"),
            Rule(MediaField.FrameRate, FilterOperator.Is, "25"),
        ]));

        var result = AcceptedMatcher.Create([group]).Evaluate(HapQ);

        Assert.Equal(AcceptedVerdict.Accepted, result.Verdict);
        Assert.Equal(Orange, result.Group!.Color);
        Assert.Contains("In the group \"Final\"", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void Rules_on_the_same_column_are_alternatives_and_the_failure_reads_as_one_line()
    {
        var matcher = Matcher(
            Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP"),
            Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Alpha"),
            Rule(MediaField.Width, FilterOperator.AtLeast, "1000"));

        Assert.Equal(AcceptedVerdict.Accepted, matcher.Evaluate(HapQ with { VideoCodec = "HAP" }).Verdict);
        Assert.Equal(AcceptedVerdict.Accepted, matcher.Evaluate(HapQ with { VideoCodec = "HAP Alpha" }).Verdict);

        // Another column still must match
        Assert.Equal(AcceptedVerdict.Rejected, matcher.Evaluate(HapQ with { VideoCodec = "HAP", Width = 640 }).Verdict);

        var rejected = matcher.Evaluate(HapQ with { VideoCodec = "H.264" });
        Assert.Equal(AcceptedVerdict.Rejected, rejected.Verdict);
        Assert.Contains("Video codec is HAP or is HAP Alpha: this file has H.264", rejected.Reason, StringComparison.Ordinal);
        var failure = Assert.Single(Assert.Single(matcher.FailuresOf(HapQ with { VideoCodec = "H.264" })).Rules);
        Assert.Equal("Video codec is HAP or is HAP Alpha: this file has H.264", failure.ExportReason);
    }

    [Fact]
    public void Is_not_rules_on_the_same_column_must_all_match()
    {
        var matcher = Matcher(
            Rule(MediaField.VideoCodec, FilterOperator.IsNot, "H.264"),
            Rule(MediaField.VideoCodec, FilterOperator.IsNot, "AV1"));

        Assert.Equal(AcceptedVerdict.Accepted, matcher.Evaluate(HapQ).Verdict);
        Assert.Equal(AcceptedVerdict.Rejected, matcher.Evaluate(HapQ with { VideoCodec = "H.264" }).Verdict);
        Assert.Equal(AcceptedVerdict.Rejected, matcher.Evaluate(HapQ with { VideoCodec = "AV1" }).Verdict);

        // Mixed: one of the alternatives, and none of the excluded values
        var mixed = Matcher(
            Rule(MediaField.Width, FilterOperator.AtLeast, "1900"),
            Rule(MediaField.Width, FilterOperator.Is, "1280"),
            Rule(MediaField.Width, FilterOperator.IsNot, "1920"));
        Assert.Equal(AcceptedVerdict.Accepted, mixed.Evaluate(HapQ with { Width = 3840 }).Verdict);
        Assert.Equal(AcceptedVerdict.Accepted, mixed.Evaluate(HapQ with { Width = 1280 }).Verdict);
        Assert.Equal(AcceptedVerdict.Rejected, mixed.Evaluate(HapQ).Verdict);
        Assert.Equal(AcceptedVerdict.Rejected, mixed.Evaluate(HapQ with { Width = 640 }).Verdict);
    }

    [Fact]
    public void One_rule_not_matching_rejects_and_the_reason_names_every_failed_rule()
    {
        var result = Matcher(
            Rule(MediaField.VideoCodec, FilterOperator.Is, "H.264"),
            Rule(MediaField.Width, FilterOperator.AtLeast, "1000"),
            Rule(MediaField.FrameRate, FilterOperator.Between, "29", "31")).Evaluate(HapQ);

        Assert.Equal(AcceptedVerdict.Rejected, result.Verdict);
        Assert.Contains("Video codec is H.264: this file has HAP Q", result.Reason, StringComparison.Ordinal);
        Assert.Contains("is between 29 and 31: this file has 25", result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("Width", result.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FilterOperator.Is)]
    [InlineData(FilterOperator.IsNot)]
    public void A_value_the_file_does_not_have_is_left_out_of_the_rules(FilterOperator op)
    {
        var absent = Rule(MediaField.AudioCodec, op, "AAC");

        var alone = Matcher(absent).Evaluate(HapQ);
        Assert.Equal(AcceptedVerdict.Neutral, alone.Verdict);
        Assert.StartsWith("Not decided", alone.Reason, StringComparison.Ordinal);

        Assert.Equal(AcceptedVerdict.Accepted, Matcher(absent, Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q")).Evaluate(HapQ).Verdict);

        var failing = Matcher(absent, Rule(MediaField.VideoCodec, FilterOperator.Is, "H.264")).Evaluate(HapQ);
        Assert.Equal(AcceptedVerdict.Rejected, failing.Verdict);
        Assert.DoesNotContain("Audio codec", failing.Reason, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(FilterOperator.Yes)]
    [InlineData(FilterOperator.No)]
    public void A_value_the_metadata_cannot_tell_is_left_out_of_the_rules(FilterOperator op)
    {
        var decoderOnly = HapQ with { PixelFormatFromDecoderOnly = true };
        var alpha = Rule(MediaField.AlphaChannel, op, "");

        var result = Matcher(alpha).Evaluate(decoderOnly);
        Assert.Equal(AcceptedVerdict.Neutral, result.Verdict);
        Assert.StartsWith("Not decided", result.Reason, StringComparison.Ordinal);

        Assert.Equal(AcceptedVerdict.Accepted, Matcher(alpha, Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q")).Evaluate(decoderOnly).Verdict);
    }

    [Fact]
    public void A_failed_rule_wins_over_a_value_the_metadata_cannot_tell()
    {
        var decoderOnly = HapQ with { PixelFormatFromDecoderOnly = true };
        var result = Matcher(
            Rule(MediaField.AlphaChannel, FilterOperator.Yes, ""),
            Rule(MediaField.VideoCodec, FilterOperator.Is, "H.264")).Evaluate(decoderOnly);

        Assert.Equal(AcceptedVerdict.Rejected, result.Verdict);
    }

    [Fact]
    public void The_first_group_that_matches_wins_and_the_reason_names_the_others()
    {
        var first = Group("First", Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q"));
        var second = Group("Second", Rule(MediaField.Width, FilterOperator.AtLeast, "1000"));
        var other = Group("Other", Rule(MediaField.Width, FilterOperator.AtMost, "10"));

        var result = AcceptedMatcher.Create([other, first, second]).Evaluate(HapQ);

        Assert.Equal(first, result.Group);
        Assert.Contains("It also matches \"Second\"", result.Reason, StringComparison.Ordinal);
        Assert.DoesNotContain("Other", result.Reason, StringComparison.Ordinal);
        Assert.Equal(second, AcceptedMatcher.Create([second, first]).Evaluate(HapQ).Group);
    }

    [Fact]
    public void A_file_in_no_group_is_rejected_and_the_reason_goes_through_the_groups()
    {
        var result = AcceptedMatcher.Create(
        [
            Group("One", Rule(MediaField.VideoCodec, FilterOperator.Is, "H.264")),
            Group("Two", Rule(MediaField.Width, FilterOperator.AtLeast, "3840")),
        ]).Evaluate(HapQ);

        Assert.Equal(AcceptedVerdict.Rejected, result.Verdict);
        Assert.Null(result.Group);
        Assert.Contains("\"One\"", result.Reason, StringComparison.Ordinal);
        Assert.Contains("\"Two\"", result.Reason, StringComparison.Ordinal);
        Assert.Contains("this file has HAP Q", result.Reason, StringComparison.Ordinal);
    }

    [Fact]
    public void The_reason_of_a_file_in_no_group_stays_short_with_many_groups()
    {
        var groups = Enumerable.Range(1, 8).Select(i => Group($"G{i}", Rule(MediaField.VideoCodec, FilterOperator.Is, "H.264")));

        var reason = AcceptedMatcher.Create(groups).Evaluate(HapQ).Reason;

        Assert.Contains("\"G5\"", reason, StringComparison.Ordinal);
        Assert.DoesNotContain("\"G6\"", reason, StringComparison.Ordinal);
        Assert.Contains("and 3 more groups", reason, StringComparison.Ordinal);
    }

    [Fact]
    public void A_group_that_matches_wins_over_a_group_that_cannot_tell_and_a_group_that_fails_wins_over_one_that_cannot_tell()
    {
        var decoderOnly = HapQ with { PixelFormatFromDecoderOnly = true };
        var notKnown = Group("Alpha", Rule(MediaField.AlphaChannel, FilterOperator.Yes, ""));
        var matches = Group("Codec", Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q"));
        var fails = Group("Other", Rule(MediaField.VideoCodec, FilterOperator.Is, "H.264"));

        Assert.Equal(matches, AcceptedMatcher.Create([notKnown, matches]).Evaluate(decoderOnly).Group);

        var failed = AcceptedMatcher.Create([fails, notKnown]);
        Assert.Equal(AcceptedVerdict.Rejected, failed.Evaluate(decoderOnly).Verdict);
        Assert.Equal(AcceptedMatcher.Rejected, failed.SectionOf(decoderOnly));

        var undecided = AcceptedMatcher.Create([notKnown]);
        Assert.Equal(AcceptedVerdict.Neutral, undecided.Evaluate(decoderOnly).Verdict);
        Assert.Equal(AcceptedMatcher.NotDecided, undecided.SectionOf(decoderOnly));
    }

    [Fact]
    public void A_group_switched_off_or_without_a_usable_rule_is_not_active_and_turns_nothing_red()
    {
        var off = new AcceptedGroup("Off", false, Green, new([Rule(MediaField.VideoCodec, FilterOperator.Is, "H.264")]));
        var empty = Group("Empty");
        var unfinished = Group("Unfinished", Rule(MediaField.VideoCodec, FilterOperator.Is, ""));

        var matcher = AcceptedMatcher.Create([off, empty, unfinished]);

        Assert.False(matcher.HasActiveGroups);
        Assert.Equal(AcceptedResult.None, matcher.Evaluate(HapQ));

        var one = Group("One", Rule(MediaField.VideoCodec, FilterOperator.Is, "H.264"));
        Assert.Equal([one], AcceptedMatcher.Create([off, one, empty]).ActiveGroups);
        Assert.Equal(AcceptedVerdict.Rejected, AcceptedMatcher.Create([off, one]).Evaluate(HapQ).Verdict);
    }

    [Fact]
    public void A_group_without_a_name_still_reads_well()
    {
        Assert.Equal("Unnamed group", Group("  ").DisplayName);
    }

    [Theory]
    [InlineData(FilterOperator.IsNot, "AAC")]
    [InlineData(FilterOperator.DoesNotContain, "AAC")]
    public void A_field_rule_never_colours_a_cell_without_a_value(FilterOperator op, string value)
    {
        var matcher = HighlightMatcher.Create([new HighlightRule(MediaField.AudioCodec, op, value, "", Green)]);

        Assert.Null(matcher.RuleFor(HapQ, MediaField.AudioCodec));
    }

    [Theory]
    [InlineData(FilterOperator.Yes)]
    [InlineData(FilterOperator.No)]
    public void A_field_rule_never_colours_a_value_the_metadata_cannot_tell(FilterOperator op)
    {
        var matcher = HighlightMatcher.Create([new HighlightRule(MediaField.AlphaChannel, op, "", "", Green)]);

        Assert.Null(matcher.RuleFor(HapQ with { PixelFormatFromDecoderOnly = true }, MediaField.AlphaChannel));
    }

    [Fact]
    public void Rules_read_well_in_a_tooltip()
    {
        Assert.Equal("Video codec is HAP Q", new HighlightRule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "", Green).Describe());
        Assert.Equal("Frame rate is between 24 and 30", Rule(MediaField.FrameRate, FilterOperator.Between, "24", "30").Describe());
        Assert.Equal("Alpha channel: yes", Rule(MediaField.AlphaChannel, FilterOperator.Yes, "").Describe());
    }

    [Fact]
    public void There_are_ten_colours_without_red_with_the_default_among_them()
    {
        Assert.Equal(10, HighlightSettings.Colors.Count);
        Assert.Equal(10, HighlightSettings.Colors.Select(c => c.Hex).Distinct().Count());
        Assert.Equal(10, HighlightSettings.Colors.Select(c => c.Name).Distinct().Count());
        Assert.Contains(HighlightSettings.Colors, c => c.Hex == HighlightSettings.DefaultColor);
        Assert.DoesNotContain(HighlightSettings.Colors, c => c.Name.Contains("Red", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void The_colours_are_far_from_each_other_and_from_the_red_of_a_file_in_no_group()
    {
        var colours = HighlightSettings.Colors.Append(new RuleColor("Rejected", HighlightSettings.RejectedColor)).ToList();
        foreach (var a in colours)
        {
            foreach (var b in colours.Where(c => c.Name != a.Name))
            {
                Assert.True(Distance(a.Hex, b.Hex) >= 70, $"{a.Name} and {b.Name}: {Distance(a.Hex, b.Hex):0}");
            }
        }
    }

    [Theory]
    [InlineData("#1E1F22")] // the list
    [InlineData("#562224")] // a row in no group: #55C62828 over the list
    public void Every_colour_is_readable_on_the_list_and_on_a_red_row(string background)
    {
        Assert.True(Rgb.TryParseHex(background, out var back));
        foreach (var color in HighlightSettings.Colors)
        {
            Assert.True(Rgb.TryParseHex(color.Hex, out var fore));
            Assert.True(ColorMath.ContrastRatio(fore, back) >= 3, $"{color.Name} on {background}: {ColorMath.ContrastRatio(fore, back):0.00}");
        }
    }

    [Fact]
    public void Every_colour_is_readable_on_the_row_of_a_group_of_any_colour()
    {
        Assert.True(Rgb.TryParseHex("#1E1F22", out var list));
        foreach (var row in HighlightSettings.Colors)
        {
            Assert.True(Rgb.TryParseHex(row.Hex, out var tint));
            var back = Over(tint, list);
            foreach (var color in HighlightSettings.Colors)
            {
                Assert.True(Rgb.TryParseHex(color.Hex, out var fore));
                Assert.True(ColorMath.ContrastRatio(fore, back) >= 3, $"{color.Name} on a {row.Name} row: {ColorMath.ContrastRatio(fore, back):0.00}");
            }
        }
    }

    [Fact]
    public void A_new_group_takes_the_first_colour_no_group_uses()
    {
        Assert.Equal(HighlightSettings.Colors[0].Hex, HighlightSettings.NextGroupColor([]));
        Assert.Equal(HighlightSettings.Colors[1].Hex, HighlightSettings.NextGroupColor([HighlightSettings.Colors[0].Hex]));
        Assert.Equal(HighlightSettings.DefaultColor, HighlightSettings.NextGroupColor(HighlightSettings.Colors.Select(c => c.Hex)));
    }

    [Theory]
    [InlineData("#FF0000", Orange)]
    [InlineData("#4DD8FF", "#4DD8FF")]
    [InlineData("#fefefe", "#C084FF")] // White, gone from the presets: Purple is the nearest
    [InlineData("#B3F101", "#B4F000")]
    [InlineData("#81C784", Green)] // a colour of the earlier presets
    [InlineData("not a colour", HighlightSettings.DefaultColor)]
    [InlineData(null, HighlightSettings.DefaultColor)]
    public void A_colour_from_before_the_presets_becomes_the_nearest_preset(string? saved, string expected)
    {
        Assert.Equal(expected, HighlightSettings.NearestColor(saved));
    }

    [Fact]
    public void Groups_and_field_rules_survive_the_settings_file_and_saved_colours_become_presets()
    {
        var group = new AcceptedGroup("Final", false, "#81C784", new([Rule(MediaField.FrameRate, FilterOperator.Between, "24", "30")]));
        var settings = new AppSettings
        {
            Highlight = new HighlightSettings
            {
                Rules = new([new HighlightRule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q", "", "#FFFFFE")]),
                Groups = new([group]),
            },
        };

        var loaded = SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!;

        Assert.Equal("#C084FF", loaded.Highlight.Rules[0].Color);
        Assert.Equal(group with { Color = Green }, Assert.Single(loaded.Highlight.Groups));
    }

    [Fact]
    public void Rules_saved_before_the_groups_become_one_green_group_and_are_not_written_again()
    {
        const string Json = """
            { "version": 1, "highlight": { "acceptedRules": [ { "field": "VideoCodec", "operator": "Is", "value": "HAP Q", "value2": "" } ] } }
            """;

        var loaded = SettingsCodec.Decode(Json).Settings!;

        var group = Assert.Single(loaded.Highlight.Groups);
        Assert.Equal("Accepted", group.Name);
        Assert.True(group.IsEnabled);
        Assert.Equal(Green, group.Color);
        Assert.Equal(Rule(MediaField.VideoCodec, FilterOperator.Is, "HAP Q"), Assert.Single(group.Rules));
        Assert.Empty(loaded.Highlight.AcceptedRules);
        Assert.DoesNotContain("acceptedRules", SettingsCodec.Encode(loaded), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Removing_every_group_does_not_bring_the_old_rules_back()
    {
        var loaded = SettingsCodec.Decode(SettingsCodec.Encode(new AppSettings())).Settings!;

        Assert.Empty(loaded.Highlight.Groups);
    }

    [Fact]
    public void A_settings_file_from_before_Accepted_files_has_no_groups()
    {
        var loaded = SettingsCodec.Decode("""{ "version": 1, "highlight": { "rules": [] } }""").Settings!;

        Assert.Empty(loaded.Highlight.Groups);
    }

    [Fact]
    public void Broken_accepted_rules_are_dropped_and_a_wrong_comparison_becomes_the_default()
    {
        var rules = HighlightSettings.NormalizeAccepted(
        [
            null,
            Rule(MediaField.HasAudio, FilterOperator.Yes, ""),
            Rule(MediaField.Width, FilterOperator.Contains, "1"),
        ]);

        Assert.Equal(FilterOperator.AtLeast, Assert.Single(rules).Operator);
    }

    [Fact]
    public void Broken_groups_are_dropped_names_are_cut_and_there_is_a_limit()
    {
        var longName = new string('n', HighlightSettings.MaxGroupNameLength + 10);

        var groups = HighlightSettings.NormalizeGroups([null, new AcceptedGroup($"  {longName}  ", true, "bad", new([Rule(MediaField.HasAudio, FilterOperator.Yes, "")]))]);

        var group = Assert.Single(groups);
        Assert.Equal(HighlightSettings.MaxGroupNameLength, group.Name.Length);
        Assert.Equal(HighlightSettings.DefaultColor, group.Color);
        Assert.Empty(group.Rules);

        var many = Enumerable.Range(0, HighlightSettings.MaxGroups + 5).Select(i => Group($"G{i}"));
        Assert.Equal(HighlightSettings.MaxGroups, HighlightSettings.NormalizeGroups(many).Count);
    }

    private static double Distance(string a, string b)
    {
        Assert.True(Rgb.TryParseHex(a, out var x));
        Assert.True(Rgb.TryParseHex(b, out var y));
        int r = x.R - y.R, g = x.G - y.G, c = x.B - y.B;
        return Math.Sqrt((r * r) + (g * g) + (c * c));
    }

    private static Rgb Over(Rgb tint, Rgb back)
    {
        var a = HighlightSettings.RowOpacity / 255.0;
        return new Rgb(Blend(tint.R, back.R), Blend(tint.G, back.G), Blend(tint.B, back.B));

        byte Blend(byte top, byte under) => (byte)Math.Round((top * a) + (under * (1 - a)));
    }
}
