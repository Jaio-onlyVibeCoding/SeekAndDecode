using SeekAndDecode.Core.BugReports;
using SeekAndDecode.Core.Help;

namespace SeekAndDecode.Core.Tests.Help;

public class GuideAndBugReportTests
{
    [Fact]
    public void Guide_search_keeps_matching_topics_and_whole_sections_by_title()
    {
        var rename = GuideContent.Search("renaming");
        Assert.Contains(rename, s => s.Title == "Renaming files" && s.Topics.Count == GuideContent.Sections.Single(x => x.Title == "Renaming files").Topics.Count);
        Assert.DoesNotContain(rename, s => s.Title == "Importing files");

        var keys = GuideContent.Search("ctrl+a");
        Assert.Equal(["Check all"], keys.SelectMany(s => s.Topics).Select(t => t.Title));

        Assert.Single(GuideContent.Search("undo last old names").SelectMany(s => s.Topics)); // every word must match ("After renaming" lacks "last")
        Assert.Equal(2, GuideContent.Search("undo old names").SelectMany(s => s.Topics).Count());
        Assert.Empty(GuideContent.Search("xyzzy"));
        Assert.Equal(GuideContent.Sections.Count, GuideContent.Search("  ").Count);
    }

    [Fact]
    public void Guide_lists_the_shortcuts_and_every_section_has_topics()
    {
        Assert.All(GuideContent.Sections, s => Assert.NotEmpty(s.Topics));
        var keys = GuideContent.Shortcuts.Select(t => t.Keys).ToList();
        foreach (var expected in new[] { "Ctrl+O", "Ctrl+A", "Ctrl+Shift+A", "Delete", "Enter", "Ctrl+Z", "Ctrl+F", "Ctrl+B", "F1" })
        {
            Assert.Contains(keys, k => k.Split(" / ").Contains(expected));
        }
    }

    [Fact]
    public void Guide_has_getting_started_the_five_pages_settings_and_help_each_with_an_overview()
    {
        Assert.Equal(["Getting started", "Files and Conversion", "Pixelmap Builder", "Slideshow Builder", "Cutter", "Timecoder", "Settings", "Help"],
            GuideContent.Chapters.Select(c => c.Title));
        Assert.All(GuideContent.Chapters, c => Assert.False(string.IsNullOrWhiteSpace(c.Overview)));
        Assert.All(GuideContent.Chapters.Skip(1), c => Assert.NotEmpty(c.Parts));

        // Getting started: a few lines on each page of the sidebar, no submenu (decision M6-7)
        var start = GuideContent.Chapters[0];
        Assert.Empty(start.Parts);
        foreach (var page in new[] { "Files and Conversion", "Pixelmap Builder", "Slideshow Builder", "Cutter", "Timecoder", "Settings", "Help" })
        {
            Assert.Contains(start.Topics, t => t.Title == page);
        }

        Assert.True(start.Topics.Single(t => t.Title == "Files and Conversion").Text.Length > start.Topics.Single(t => t.Title == "Cutter").Text.Length * 3);

        var help = GuideContent.Chapters[^1];
        Assert.Equal(GuideContent.ShortcutsTitle, help.Parts[^1].Title);
        Assert.Equal(GuideContent.Shortcuts, help.Parts[^1].Topics);
        Assert.DoesNotContain(help.Parts, p => p.Title is "Guide" or "About"); // removed by the user (decision M6-7)

        // Your files are safe: highlighted right under Files and Conversion in Getting started, and repeated in the Files and Conversion chapter
        var safe = start.Topics.Single(t => t.IsHighlighted);
        Assert.Equal("Your files are safe", safe.Title);
        Assert.Equal("Files and Conversion", start.Topics[start.Topics.ToList().IndexOf(safe) - 1].Title);
        Assert.Contains(safe, GuideContent.Chapters[1].Topics);

        Assert.Equal(["Moving around", "Storage", "Highlight rules", "Filename alerts", "Filter fields", "Versioning", "Slideshow", "Network shares", "Players and MediaInfo", "Notifications", "Appearance", "Reset"],
            GuideContent.Chapters[6].Parts.Select(p => p.Title));
    }

    [Fact]
    public void Guide_entries_stay_short()
    {
        // Decision M6-7: concise entries; the Files and Conversion summary of Getting started is the one longer text
        var topics = GuideContent.Sections.SelectMany(s => s.Topics).Where(t => t.Title != "Files and Conversion").ToList();
        Assert.All(topics, t => Assert.True(t.Text.Length <= 330, $"{t.Title}: {t.Text.Length} characters"));
        Assert.All(GuideContent.Chapters, c => Assert.True(c.Overview.Length <= 500, $"{c.Title}: {c.Overview.Length} characters"));
    }

    private static BugReport Good => new()
    {
        Title = "Rename skips files on the NAS",
        Area = BugArea.Renaming,
        Frequency = BugFrequency.Sometimes,
        Steps = "1. Import \\\\nas\\media\n2. Check 3 files\n3. Rename...",
        Expected = "3 files renamed",
        Actual = "Only 1 renamed",
        ErrorText = "Access denied",
    };

    private static BugEnvironment Env => new("0.2.0", "Windows 11", "ready", "Files and Conversion", 120, 3, "alerts on, 2 saved servers",
        new DateTimeOffset(2026, 11, 3, 21, 30, 12, TimeSpan.FromHours(1)));

    [Fact]
    public void Validation_asks_for_title_steps_and_what_happened()
    {
        Assert.Empty(BugReportFormatter.Validate(Good));
        Assert.Equal(3, BugReportFormatter.Validate(new BugReport { Title = "bug" }).Count);
    }

    [Fact]
    public void Report_has_fixed_headings_the_environment_and_the_log()
    {
        var md = BugReportFormatter.ToMarkdown(Good, Env, ["line 1", "line 2"]);

        Assert.StartsWith(BugReportFormatter.Marker, md, StringComparison.Ordinal);
        foreach (var part in new[]
        {
            "# Rename skips files on the NAS", "- Where: Renaming", "- How often: Sometimes", "## Steps to reproduce", "2. Check 3 files",
            "## Expected", "## What happened", "## Error message", "Access denied", "## Other notes", "(not given)",
            "- App version: 0.2.0", "- Files in the list: 120 (3 checked)", "## Log (last lines)", "line 2",
        })
        {
            Assert.Contains(part, md, StringComparison.Ordinal);
        }

        Assert.Contains("Not included", BugReportFormatter.ToMarkdown(Good, Env, null), StringComparison.Ordinal);
    }

    [Fact]
    public void File_names_are_dated_and_safe()
    {
        Assert.Equal("bug-20261103-213012-rename-skips-files-on-the-nas.md", BugReportFormatter.FileName(Good, Env.Time));
        Assert.Equal("bug-20261103-213012.md", BugReportFormatter.FileName(new BugReport { Title = "?!:" }, Env.Time));
        Assert.True(BugReportFormatter.FileName(new BugReport { Title = new string('a', 100) }, Env.Time).Length < 70);
    }
}
