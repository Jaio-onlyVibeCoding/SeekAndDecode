using System.Diagnostics;
using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Media;

/// <summary>Cases found by the M3 review: odd names, hostile patterns and values the parsers used to misread.</summary>
public class ReviewFindingsTests
{
    [Fact]
    public void A_name_with_a_lone_surrogate_is_flagged_and_does_not_throw_with_the_accents_check_off()
    {
        var rules = FilenameAlertRules.Defaults with { CheckNonAscii = false };

        var result = FilenameChecker.Check("clip\uD83D.mp4", rules);

        Assert.True(result.HasIssues);
    }

    [Fact]
    public void A_catastrophic_pattern_costs_one_timeout_and_not_one_for_every_name()
    {
        const int Names = 30;
        const int TimeoutMilliseconds = 200;
        var rules = FilenameAlertRules.Defaults with { CustomPattern = "(a+)+$" };
        var checker = FilenameChecker.Create(rules);
        var name = new string('a', 60) + "!.mp4";

        var watch = Stopwatch.StartNew();
        for (var i = 0; i < Names; i++)
        {
            checker.Check(name);
        }

        // Far under the time of one timeout per name, with a wide margin for a busy machine
        Assert.True(watch.ElapsedMilliseconds < Names * TimeoutMilliseconds / 2, $"{watch.ElapsedMilliseconds} ms");
    }

    [Fact]
    public void A_catastrophic_pattern_leaves_the_other_checks_working()
    {
        var checker = FilenameChecker.Create(FilenameAlertRules.Defaults with { CustomPattern = "(a+)+$" });
        var bad = new string('a', 60) + "!.mp4";
        checker.Check(bad);

        Assert.True(checker.Check("my clip.mp4").HasIssues);
        Assert.False(checker.Check("clip.mp4").HasIssues);
    }

    [Theory]
    [InlineData("1,920", 1920)]
    [InlineData("1,920,000", 1920000)]
    [InlineData("1,920.5", 1920.5)]
    [InlineData("29.97", 29.97)]
    [InlineData("8 Mb/s", 8000000)]
    public void Numbers_with_real_thousands_groups_are_read(string text, double expected)
    {
        Assert.True(MediaCondition.TryParseNumber(text, out var number));
        Assert.Equal(expected, number, 3);
    }

    [Theory]
    [InlineData("29,97")]
    [InlineData("12,34,567")]
    [InlineData(",5")]
    [InlineData("1920,")]
    [InlineData("1,92")]
    public void A_comma_that_is_not_a_thousands_group_is_refused_instead_of_being_dropped(string text) =>
        Assert.False(MediaCondition.TryParseNumber(text, out _));

    [Fact]
    public void A_nominal_rate_above_the_plausible_limit_still_flags_variable_frame_rate()
    {
        const string Json = """
            { "format": { "format_name": "mov,mp4", "duration": "10.0" },
              "streams": [ { "codec_type": "video", "codec_name": "h264", "width": 1920, "height": 1080,
                             "avg_frame_rate": "25/1", "r_frame_rate": "90000/1" } ] }
            """;

        var info = FfprobeParser.Parse(Json).Info!;

        Assert.Equal(25, info.FrameRate);
        Assert.True(info.IsVariableFrameRate);
    }
}
