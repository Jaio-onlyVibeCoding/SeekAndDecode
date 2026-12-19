using SeekAndDecode.Core.FileNames;

namespace SeekAndDecode.Core.Tests.FileNames;

public class FilenameCheckerTests
{
    private static readonly FilenameAlertRules Defaults = FilenameAlertRules.Defaults;

    private static FilenameIssueKind[] Kinds(string name, FilenameAlertRules? rules = null, string? fullPath = null) =>
        [.. FilenameChecker.Check(name, rules ?? Defaults, fullPath).Issues.Select(i => i.Kind)];

    [Theory]
    [InlineData("clip.mp4")]
    [InlineData("Clip_01-final.v2.MOV")]
    [InlineData("A")]
    [InlineData("0123456789.wav")]
    public void Plain_valid_names_have_no_issues(string name)
    {
        Assert.Empty(Kinds(name));
    }

    [Fact]
    public void Empty_name_has_no_issues()
    {
        Assert.False(FilenameChecker.Check("", Defaults).HasIssues);
    }

    [Theory]
    [InlineData("my clip.mp4", 2)]
    [InlineData(" clip.mp4", 0)]
    [InlineData("clip.mp4 ", 8)]
    [InlineData("clip\u00A0.mp4", 4)]
    [InlineData("clip\t.mp4", 4)]
    public void Spaces_are_flagged_at_their_position(string name, int index)
    {
        var issue = Assert.Single(FilenameChecker.Check(name, Defaults).Issues);

        Assert.Equal(FilenameIssueKind.Space, issue.Kind);
        Assert.Equal(index, issue.Index);
        Assert.Equal(index + 1, issue.Position);
    }

    [Fact]
    public void Accent_in_nfc_is_one_flagged_character()
    {
        var issue = Assert.Single(FilenameChecker.Check("caf\u00E9.mp4", Defaults).Issues);

        Assert.Equal(FilenameIssueKind.NonAscii, issue.Kind);
        Assert.Equal((3, 1, 4), (issue.Index, issue.Length, issue.Position));
        Assert.Equal("\u00E9", issue.Text);
    }

    [Fact]
    public void Accent_in_nfd_is_flagged_as_one_character_without_normalising_the_name()
    {
        const string name = "cafe\u0301.mp4";

        var issue = Assert.Single(FilenameChecker.Check(name, Defaults).Issues);

        Assert.Equal(FilenameIssueKind.NonAscii, issue.Kind);
        Assert.Equal((3, 2, 4), (issue.Index, issue.Length, issue.Position));
        Assert.Equal("e\u0301", issue.Text);
    }

    [Theory]
    [InlineData("clip\U0001F3AC.mp4")]
    [InlineData("\u89C6\u9891.mp4")]
    [InlineData("\u0432\u0438\u0434\u0435\u043E.mp4")]
    [InlineData("ma\u00F1ana.mp4")]
    public void Emoji_cjk_cyrillic_and_tilde_are_non_ascii(string name)
    {
        Assert.All(Kinds(name), k => Assert.Equal(FilenameIssueKind.NonAscii, k));
        Assert.NotEmpty(Kinds(name));
    }

    [Fact]
    public void Emoji_counts_as_one_position()
    {
        var issues = FilenameChecker.Check("a\U0001F3ACb c.mp4", Defaults).Issues;

        Assert.Equal(2, issues[0].Length);
        Assert.Equal(2, issues[0].Position);
        Assert.Equal(FilenameIssueKind.Space, issues[1].Kind);
        Assert.Equal(4, issues[1].Position);
    }

    [Theory]
    [InlineData('&')]
    [InlineData('(')]
    [InlineData(')')]
    [InlineData('[')]
    [InlineData(']')]
    [InlineData('#')]
    [InlineData('%')]
    [InlineData('@')]
    [InlineData('!')]
    [InlineData(',')]
    [InlineData(';')]
    [InlineData('\'')]
    [InlineData('+')]
    [InlineData('=')]
    public void Symbols_outside_the_allowed_set_are_flagged(char symbol)
    {
        var issue = Assert.Single(FilenameChecker.Check($"clip{symbol}1.mp4", Defaults).Issues);

        Assert.Equal(FilenameIssueKind.DisallowedSymbol, issue.Kind);
        Assert.Equal(symbol.ToString(), issue.Text);
        Assert.Equal($"symbol not allowed: {symbol}", issue.Reason);
    }

    [Fact]
    public void Multiple_issues_in_one_name_are_all_reported_in_order()
    {
        var result = FilenameChecker.Check("Caf\u00E9 & Bar (1).mp4", Defaults);

        Assert.Equal(
            [
                FilenameIssueKind.NonAscii, FilenameIssueKind.Space, FilenameIssueKind.DisallowedSymbol, FilenameIssueKind.Space,
                FilenameIssueKind.Space, FilenameIssueKind.DisallowedSymbol, FilenameIssueKind.DisallowedSymbol,
            ],
            result.Issues.Select(i => i.Kind));
        Assert.Equal("space, accent, symbol", result.ShortSummary);
        Assert.Equal(
            string.Join(Environment.NewLine, "contains a space (position 5, 7, 11)", "accented or non-ASCII character: \u00E9 (position 4)",
                "symbol not allowed: & (position 6)", "symbol not allowed: ( (position 12)", "symbol not allowed: ) (position 14)"),
            result.Describe());
    }

    [Fact]
    public void Very_long_name_is_checked_without_length_issue_by_default()
    {
        var name = new string('a', 5000) + ".mp4";

        Assert.Empty(Kinds(name));
    }

    [Fact]
    public void Name_length_criterion_flags_the_part_beyond_the_limit()
    {
        var rules = Defaults with { CheckMaxNameLength = true, MaxNameLength = 8 };

        var issue = Assert.Single(FilenameChecker.Check("abcdefghij.mp4", rules).Issues);

        Assert.Equal(FilenameIssueKind.NameTooLong, issue.Kind);
        Assert.Equal((8, 6), (issue.Index, issue.Length));
        Assert.Empty(Kinds("abcd.mp4", rules));
    }

    [Fact]
    public void Path_length_criterion_uses_the_full_path()
    {
        var rules = Defaults with { CheckMaxPathLength = true, MaxPathLength = 20 };

        Assert.Equal([FilenameIssueKind.PathTooLong], Kinds("a.mp4", rules, @"C:\very\long\folder\a.mp4"));
        Assert.Empty(Kinds("a.mp4", rules, @"C:\a.mp4"));
        Assert.Empty(Kinds("a.mp4", Defaults, @"C:\very\long\folder\name\that\is\long\a.mp4"));
    }

    [Theory]
    [InlineData("CON.mp4")]
    [InlineData("NUL")]
    [InlineData("clip.")]
    public void Windows_reserved_names_and_a_trailing_dot_give_no_alert(string name) => Assert.Empty(Kinds(name, Defaults));

    [Fact]
    public void Custom_allowed_set_accepts_added_symbols_and_rejects_removed_ones()
    {
        var rules = Defaults with { AllowedSymbols = "&()" };

        Assert.Empty(Kinds("a&b(1).mp4".Replace(".", "", StringComparison.Ordinal), rules));
        Assert.Equal([FilenameIssueKind.DisallowedSymbol], Kinds("a&b.mp4", rules));
        Assert.Equal([FilenameIssueKind.DisallowedSymbol, FilenameIssueKind.DisallowedSymbol], Kinds("a_b-c", rules));
    }

    [Fact]
    public void Extra_forbidden_characters_are_flagged_even_when_allowed()
    {
        var rules = Defaults with { ExtraForbiddenCharacters = "x." };

        Assert.Equal([FilenameIssueKind.ExtraForbidden, FilenameIssueKind.ExtraForbidden], Kinds("box.mp4", rules));
    }

    [Fact]
    public void Custom_pattern_matches_are_flagged()
    {
        var rules = Defaults with { CustomPattern = "(?i)final" };

        var issue = Assert.Single(FilenameChecker.Check("clip_FINAL_v2.mp4", rules).Issues);

        Assert.Equal(FilenameIssueKind.CustomPattern, issue.Kind);
        Assert.Equal((5, 5, 6), (issue.Index, issue.Length, issue.Position));
    }

    [Fact]
    public void Invalid_custom_pattern_is_reported_and_not_applied()
    {
        Assert.False(FilenameChecker.IsValidPattern("([a-", out var error));
        Assert.False(string.IsNullOrWhiteSpace(error));
        Assert.True(FilenameChecker.IsValidPattern("", out _));
        Assert.True(FilenameChecker.IsValidPattern("[0-9]{3}", out _));

        Assert.Empty(Kinds("clip.mp4", Defaults with { CustomPattern = "([a-" }));
    }

    [Fact]
    public void Pattern_that_matches_empty_strings_adds_nothing()
    {
        Assert.Empty(Kinds("clip.mp4", Defaults with { CustomPattern = "x*" }));
    }

    [Fact]
    public void Each_default_criterion_can_be_switched_off()
    {
        const string name = "Caf\u00E9 & Bar.mp4";

        Assert.DoesNotContain(FilenameIssueKind.Space, Kinds(name, Defaults with { CheckSpaces = false }));
        Assert.DoesNotContain(FilenameIssueKind.NonAscii, Kinds(name, Defaults with { CheckNonAscii = false }));
        Assert.DoesNotContain(FilenameIssueKind.DisallowedSymbol, Kinds(name, Defaults with { CheckDisallowedSymbols = false }));
        Assert.Empty(Kinds(name, Defaults with { Enabled = false }));
    }

    [Fact]
    public void With_accents_off_non_ascii_letters_pass_but_emoji_are_symbols()
    {
        var rules = Defaults with { CheckNonAscii = false };

        Assert.Empty(Kinds("caf\u00E9_cafe\u0301_\u89C6\u9891.mp4", rules));
        Assert.Equal([FilenameIssueKind.DisallowedSymbol], Kinds("clip\U0001F3AC.mp4", rules));
    }

    [Fact]
    public void Spaces_are_never_counted_as_symbols()
    {
        Assert.Empty(Kinds("a b.mp4", Defaults with { CheckSpaces = false }));
    }

    [Fact]
    public void Control_characters_are_disallowed_symbols()
    {
        var issue = Assert.Single(FilenameChecker.Check("a\u0001b", Defaults).Issues);

        Assert.Equal(FilenameIssueKind.DisallowedSymbol, issue.Kind);
        Assert.Equal("control character not allowed (U+0001)", issue.Reason);
    }

    [Fact]
    public void Runs_split_the_name_into_plain_and_flagged_parts()
    {
        const string name = "my clip&.mp4";

        var runs = FilenameChecker.Check(name, Defaults).GetRuns(name);

        Assert.Equal(
            [new NameRun("my", false), new NameRun(" ", true), new NameRun("clip", false), new NameRun("&", true), new NameRun(".mp4", false)],
            runs);
    }

    [Fact]
    public void Runs_do_not_colour_whole_name_issues()
    {
        const string name = "clip.mp4";

        var runs = FilenameChecker.Check(name, Defaults with { CheckMaxPathLength = true, MaxPathLength = 5 }, @"D:\M\clip.mp4").GetRuns(name);

        Assert.Equal([new NameRun(name, false)], runs);
    }

    [Fact]
    public void Reused_checker_gives_the_same_results_as_the_static_call()
    {
        var checker = FilenameChecker.Create(Defaults);

        Assert.Equal(
            FilenameChecker.Check("a b&c.mp4", Defaults).Issues,
            checker.Check("a b&c.mp4").Issues);
    }
}
