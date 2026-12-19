using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Renaming;

namespace SeekAndDecode.Core.Tests.Renaming;

public class RenamePlannerTests
{
    private static RenameOptions Replace(params (string Find, string With)[] pairs) =>
        new() { Replacements = new(pairs.Select(p => new RenameReplacement(p.Find, p.With))) };

    private static string[] NewNames(IReadOnlyList<string> paths, RenameOptions options) =>
        [.. RenamePlanner.Plan(paths, options, out _).Select(p => p.NewName)];

    [Fact]
    public void Replacements_change_the_name_but_never_the_extension()
    {
        var paths = new[] { @"D:\M\my clip.final.mp4" };

        Assert.Equal(["my_clip_final.mp4"], NewNames(paths, Replace((" ", "_"), (".", "_"))));
    }

    [Fact]
    public void Basic_new_name_keeps_the_extension_and_numbers_several_files()
    {
        Assert.Equal(["Interview.mov"], NewNames([@"D:\M\clip 7.mov"], new RenameOptions { BaseName = " Interview " }));
        Assert.Equal(["Day1_001.mov", "Day1_002.mp4"], NewNames([@"D:\M\a.mov", @"D:\M\b.mp4"], new RenameOptions { BaseName = "Day1" }));

        // Other rules apply after the new name; explicit numbering settings win
        Assert.Equal(["DAY1-01.mov", "DAY1-02.mp4"], NewNames([@"D:\M\a.mov", @"D:\M\b.mp4"],
            new RenameOptions { BaseName = "Day1", Case = RenameCase.Upper, Numbering = true, NumberDigits = 2, NumberSeparator = "-" }));
        Assert.Equal(["a.mov"], NewNames([@"D:\M\a.mov"], new RenameOptions { BaseName = "  " }));
    }

    [Fact]
    public void Replacements_ignore_case_unless_match_case_is_set()
    {
        var paths = new[] { @"D:\M\Take TAKE take.wav" };

        Assert.Equal(["shot shot shot.wav"], NewNames(paths, Replace(("take", "shot"))));
        Assert.Equal(["Take TAKE shot.wav"], NewNames(paths, Replace(("take", "shot")) with { MatchCase = true }));
    }

    [Fact]
    public void Regular_expressions_with_groups_and_bad_ones_are_reported()
    {
        var paths = new[] { @"D:\M\clip-12.mov" };

        Assert.Equal(["12_clip.mov"], NewNames(paths, Replace((@"(\w+)-(\d+)", "$2_$1")) with { UseRegex = true }));

        var plan = RenamePlanner.Plan(paths, Replace(("([", "x")) with { UseRegex = true }, out var error);
        Assert.StartsWith("The regular expression \"([\" is not valid", error, StringComparison.Ordinal);
        Assert.DoesNotContain(plan, p => p.WillRename);
    }

    [Fact]
    public void Trim_case_prefix_suffix_and_numbering_in_order()
    {
        var paths = new[] { @"D:\M\  my   CLIP .mp4", @"D:\M\other.mp4" };
        var options = new RenameOptions
        {
            TrimSpaces = true,
            Case = RenameCase.Lower,
            Prefix = "show_",
            Suffix = "_v",
            Numbering = true,
            NumberStart = 9,
            NumberStep = 2,
            NumberDigits = 2,
        };

        Assert.Equal(["show_my clip_v_09.mp4", "show_other_v_11.mp4"], NewNames(paths, options));
        Assert.Equal(["001-My Clip.mp4", "002-Other.mp4"],
            NewNames(paths, new RenameOptions { TrimSpaces = true, Case = RenameCase.Title, Numbering = true, NumberPosition = NumberPosition.Start, NumberSeparator = "-" }));
        Assert.Equal(["  MY   CLIP .mp4", "OTHER.mp4"], NewNames(paths, new RenameOptions { Case = RenameCase.Upper }));
    }

    [Theory]
    [InlineData("a:b.mp4", "\":\" is not allowed in file names")]
    [InlineData("what?.mp4", "\"?\" is not allowed in file names")]
    [InlineData("name.", "A name cannot end with a dot or a space")]
    [InlineData("CON.mp4", "\"CON\" is a reserved Windows name")]
    [InlineData("  ", "The name is empty")]
    [InlineData("tab\there.mp4", "Control characters are not allowed")]
    public void Names_windows_refuses_are_invalid(string name, string message) => Assert.Equal(message, RenamePlanner.ValidateName(name));

    [Fact]
    public void Statuses_unchanged_invalid_too_long_and_duplicates()
    {
        var paths = new[] { @"D:\M\a 1.mp4", @"D:\M\a_1.mp4", @"D:\M\b.mp4", @"D:\M\c 2.mp4", @"E:\N\a 1.mp4" };

        var plan = RenamePlanner.Plan(paths, Replace((" ", "_")), out _);

        // "a 1" -> "a_1" collides with the existing a_1.mp4 that keeps its name; E:\N is another folder
        Assert.Equal(
            [RenameStatus.Duplicate, RenameStatus.Unchanged, RenameStatus.Unchanged, RenameStatus.Ready, RenameStatus.Ready],
            plan.Select(p => p.Status));
        Assert.Equal(@"D:\M\c_2.mp4", plan[3].NewPath);

        var twins = RenamePlanner.Plan([@"D:\M\x 1.mp4", @"D:\M\x_1.mp4"], Replace((" ", "_"), ("x_1", "y")), out _);
        Assert.Equal([RenameStatus.Duplicate, RenameStatus.Duplicate], twins.Select(p => p.Status));

        var invalid = RenamePlanner.Plan([@"D:\M\x.mp4"], Replace(("x", "a|b")), out _);
        Assert.Equal(RenameStatus.Invalid, invalid[0].Status);

        var longName = RenamePlanner.PlanSingle(@"D:\M\x.mp4", new string('n', 260) + ".mp4");
        Assert.Equal(RenameStatus.Invalid, longName.Status);
        Assert.Contains("longer than 259", longName.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void A_change_of_case_only_is_a_rename()
    {
        var proposal = RenamePlanner.PlanSingle(@"D:\M\clip.MP4", "Clip.mp4");

        Assert.Equal(RenameStatus.Ready, proposal.Status);
        Assert.Equal(@"D:\M\Clip.mp4", proposal.NewPath);
    }

    [Fact]
    public void Fix_suggestions_cover_the_flagged_characters_of_names_with_alerts()
    {
        var checker = FilenameChecker.Create(FilenameAlertRules.Defaults);
        string[] names = ["voice over #2.wav", "Intro caf\u00E9 (final).mp4", "loop_A&B.mov", "ok.mp4"];
        var alerts = names.Select(n => checker.Check(n, @"D:\" + n));

        var fixes = RenamePlanner.SuggestFixes(alerts);

        Assert.Contains(new RenameReplacement(" ", "_"), fixes);
        Assert.Contains(new RenameReplacement("\u00E9", "e"), fixes);
        Assert.Contains(new RenameReplacement("&", "_"), fixes);
        Assert.Equal(fixes.Count, fixes.Select(f => f.Find).Distinct().Count());
        Assert.Equal(" ", fixes[0].Find); // spaces first
    }

    [Fact]
    public void Renamed_file_keeps_its_check_size_and_type_and_alerts_are_checked_again()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\b clip.mp4", 500, MediaKind.Video), new FoundFile(@"D:\M\c.mp4", 100, MediaKind.Video)]);
        list.SetChecked(list.FindFile(@"D:\M\b clip.mp4")!, true);
        Assert.Equal(1, list.AlertFileCount);

        var renamed = list.RenameFile(@"D:\M\b clip.mp4", @"D:\M\d_clip.mp4");

        Assert.NotNull(renamed);
        Assert.True(renamed.IsChecked);
        Assert.Equal(500, renamed.Size);
        Assert.Equal(0, list.AlertFileCount);
        Assert.Equal(0, list.Roots[0].AlertCount);
        Assert.Equal(1, list.CheckedCount);
        Assert.Null(list.FindFile(@"D:\M\b clip.mp4"));
        Assert.Equal(["c.mp4", "d_clip.mp4"], list.Flatten().Skip(1).Select(r => r.Node.Name)); // sorted again
        Assert.Null(list.RenameFile(@"D:\M\c.mp4", @"D:\M\d_clip.mp4")); // already listed
        Assert.NotNull(list.RenameFile(@"D:\M\c.mp4", @"D:\M\C.mp4")); // case only
    }

    /// <summary>The examples of the Guide's "Regular expressions" section do what the guide says.</summary>
    [Theory]
    [InlineData(@"(\w+)_(\d+)", "$2_$1", "clip_01.mov", "01_clip.mov")]
    [InlineData(@"\d+", "", "take12 v3.mov", "take v.mov")]
    [InlineData(@"\s+", "_", "my  clip a.mov", "my_clip_a.mov")]
    [InlineData("^IMG_", "Photo_", "IMG_IMG_1.png", "Photo_IMG_1.png")]
    [InlineData("[^A-Za-z0-9_.-]", "_", "caf\u00E9 #1.mov", "caf___1.mov")]
    [InlineData(@"_?\d{4}-\d{2}-\d{2}", "", "show_2026-11-03.mov", "show.mov")]
    [InlineData(@"\.", "-", "a.b.c.mov", "a-b-c.mov")]
    public void Guide_regex_examples_work(string find, string replaceWith, string oldName, string expected)
    {
        var options = Replace((find, replaceWith)) with { UseRegex = true };
        Assert.Equal([expected], NewNames([@"D:\M\" + oldName], options));
    }

    [Fact]
    public void Guide_regex_claims_case_and_invalid_pattern()
    {
        var options = Replace(("clip", "shot")) with { UseRegex = true };
        Assert.Equal(["shot_A.mov"], NewNames([@"D:\M\CLIP_A.mov"], options)); // case-insensitive unless Match case
        Assert.Equal(["CLIP_A.mov"], NewNames([@"D:\M\CLIP_A.mov"], options with { MatchCase = true }));

        var bad = RenamePlanner.Plan([@"D:\M\a.mov"], Replace(("(", "x")) with { UseRegex = true }, out var error);
        Assert.NotNull(error);
        Assert.All(bad, p => Assert.False(p.WillRename)); // nothing is renamed
    }
}
