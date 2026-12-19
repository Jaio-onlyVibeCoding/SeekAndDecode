using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Tests.Listing;

public class ImportSummaryTests
{
    [Fact]
    public void Combine_replaces_the_retried_entries_with_the_retry_result()
    {
        var locked = new SkippedEntry(@"\\nas\share\private", SkipReason.LoginRequired, IsFolder: true);
        var notes = new SkippedEntry(@"\\nas\share\open\notes.txt", SkipReason.Unsupported, IsFolder: false);
        var first = new ImportSummary();
        first.CountFound(1);
        first.Skip(notes);
        first.Skip(locked);
        first.AddLoginShare(@"\\nas\share");

        var retry = new ImportSummary();
        retry.CountFound(2);
        retry.Skip(new SkippedEntry(@"\\nas\share\private\Thumbs.db", SkipReason.SystemItem, IsFolder: false));

        var combined = ImportSummary.Combine(first, retry, [locked]);

        Assert.Equal(3, combined.Found);
        Assert.Equal(2, combined.SkippedFiles);
        Assert.Equal(0, combined.SkippedFolders);
        Assert.Equal([notes.Path, @"\\nas\share\private\Thumbs.db"], combined.Skipped.Select(s => s.Path));
        Assert.Empty(combined.LoginShares);
        Assert.False(combined.Cancelled);
        Assert.Equal("3 files found - 2 files skipped", combined.Describe(0));
    }

    [Fact]
    public void Combine_keeps_a_share_that_still_needs_a_login_and_the_cancelled_state()
    {
        var locked = new SkippedEntry(@"\\nas\a", SkipReason.AccessDenied, IsFolder: true);
        var first = new ImportSummary();
        first.Skip(locked);
        var retry = new ImportSummary { Cancelled = true };
        retry.Skip(locked);
        retry.AddLoginShare(@"\\nas\a");

        var combined = ImportSummary.Combine(first, retry, [locked]);

        Assert.Equal(1, combined.SkippedFolders);
        Assert.Single(combined.Skipped);
        Assert.Equal([@"\\nas\a"], combined.LoginShares);
        Assert.True(combined.Cancelled);
    }

    [Theory]
    [InlineData(SkipReason.LoginRequired, true)]
    [InlineData(SkipReason.AccessDenied, true)]
    [InlineData(SkipReason.NetworkUnavailable, false)]
    [InlineData(SkipReason.Unsupported, false)]
    public void Only_login_failures_are_retried(SkipReason reason, bool expected)
    {
        Assert.Equal(expected, ImportSummary.NeedsLogin(new SkippedEntry("x", reason, IsFolder: true)));
    }
}
