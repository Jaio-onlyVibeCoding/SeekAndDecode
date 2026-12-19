using SeekAndDecode.Core.Help;

namespace SeekAndDecode.Core.Tests.Help;

public class AppCreditsTests
{
    [Fact]
    public void Credits_name_the_author_the_links_and_claude_code()
    {
        Assert.Equal("Jacopo Tavianucci", AppCredits.Author);
        Assert.Equal("https://www.linkedin.com/in/jacopo-tavianucci-767b16179/", AppCredits.LinkedInUrl);
        Assert.Equal("jacopotavianucci@gmail.com", AppCredits.Email);
        Assert.Contains("Claude Code", AppCredits.BuiltWith, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("0.1.0-preview.1", true, "Seek and Decode - preview")]
    [InlineData("0.1.0-PREVIEW", true, "Seek and Decode - preview")]
    [InlineData("1.0.0", false, "Seek and Decode")]
    [InlineData("1.0.0-beta", false, "Seek and Decode")]
    public void A_preview_version_says_so_in_the_title(string version, bool preview, string title)
    {
        Assert.Equal(preview, AppCredits.IsPreview(version));
        Assert.Equal(title, AppCredits.WindowTitle(version));
    }

    [Fact]
    public void About_lists_what_a_preview_does_not_have_yet()
    {
        var preview = AppCredits.AboutText("0.1.0-preview.1");
        Assert.StartsWith("Seek and Decode 0.1.0-preview.1\n", preview, StringComparison.Ordinal);
        foreach (var missing in new[] { "Slideshow Builder", "Cutter" })
        {
            Assert.Contains(missing, preview, StringComparison.Ordinal);
        }

        Assert.DoesNotContain("Convert", preview, StringComparison.Ordinal); // ready since M5
        Assert.DoesNotContain("Timecoder", preview, StringComparison.Ordinal); // ready since M5d
        Assert.DoesNotContain("not ready", AppCredits.AboutText("0.5.0"), StringComparison.Ordinal);
    }

    [Fact]
    public void The_license_notice_names_the_gpl_and_no_warranty_and_says_where_the_source_is()
    {
        Assert.Contains("GNU General Public License, version 3", AppCredits.LicenseNotice, StringComparison.Ordinal);
        Assert.Contains("NO WARRANTY", AppCredits.LicenseNotice, StringComparison.Ordinal);
        Assert.True(AppCredits.SourceUrl.Length == 0 || AppCredits.SourceUrl.StartsWith("https://", StringComparison.Ordinal));
        Assert.Contains(AppCredits.SourceUrl.Length == 0 ? AppCredits.Email : AppCredits.SourceUrl, AppCredits.SourceText, StringComparison.Ordinal);
    }
}
