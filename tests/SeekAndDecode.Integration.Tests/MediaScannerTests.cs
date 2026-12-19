using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Import;

namespace SeekAndDecode.Integration.Tests;

/// <summary>Scanner behaviour on a fake tree: network failures, logins, links, batches, cancel (spec/30 "Network folders", spec/70).</summary>
public class MediaScannerTests
{
    private static readonly MediaTypeClassifier Classifier = new(new ImportSettings());

    private static (ImportSummary Summary, List<ScanBatch> Batches) Scan(FakeDirectoryLister fake, params string[] inputs)
    {
        var batches = new List<ScanBatch>();
        var summary = new MediaScanner(fake).Scan(inputs, Classifier, batches.Add, CancellationToken.None);
        return (summary, batches);
    }

    private static string[] FoundPaths(List<ScanBatch> batches) => [.. batches.SelectMany(b => b.Files).Select(f => f.Path).Order()];

    [Fact]
    public void Folder_on_an_ip_share_is_scanned_recursively_with_sizes()
    {
        var fake = new FakeDirectoryLister()
            .File(@"\\10.0.10.100\share\Video\a.mov", 1_500_000_000)
            .File(@"\\10.0.10.100\share\Video\Sub\b.mp4", 42)
            .File(@"\\10.0.10.100\share\Video\notes.txt");

        var (summary, batches) = Scan(fake, @"\\10.0.10.100\share\Video");

        Assert.Equal([@"\\10.0.10.100\share\Video\a.mov", @"\\10.0.10.100\share\Video\Sub\b.mp4"], FoundPaths(batches));
        Assert.All(batches, b => Assert.Equal(@"\\10.0.10.100\share\Video", b.RootPath));
        Assert.Equal(1_500_000_042, batches.SelectMany(b => b.Files).Sum(f => f.Size));
        Assert.Equal(2, summary.Found);
        Assert.Equal(1, summary.SkippedFiles);
        Assert.Equal(SkipReason.Unsupported, Assert.Single(summary.Skipped).Reason);
    }

    [Fact]
    public void Mixed_drop_of_files_and_folders_uses_the_right_roots()
    {
        var fake = new FakeDirectoryLister()
            .File(@"D:\Clips\one.mp4")
            .File(@"D:\Clips\two.wav")
            .File(@"E:\Folder\Sub\x.png");

        var (_, batches) = Scan(fake, @"D:\Clips\one.mp4", @"E:\Folder", @"D:\Clips\two.wav");

        Assert.Equal(@"D:\Clips", batches.Single(b => b.Files.Any(f => f.Path.EndsWith("one.mp4", StringComparison.Ordinal))).RootPath);
        Assert.Equal(@"E:\Folder", batches.Single(b => b.Files.Any(f => f.Path.EndsWith("x.png", StringComparison.Ordinal))).RootPath);
        Assert.Equal(3, batches.Sum(b => b.Files.Count));
    }

    [Fact]
    public void Hidden_files_are_imported_and_protected_system_items_skipped()
    {
        var fake = new FakeDirectoryLister()
            .File(@"D:\M\hidden.mp4", attributes: FileAttributes.Hidden)
            .File(@"D:\M\Thumbs.db", attributes: FileAttributes.Hidden | FileAttributes.System)
            .File(@"D:\M\sys.mp4", attributes: FileAttributes.Hidden | FileAttributes.System)
            .Dir(@"D:\M\$RECYCLE.BIN", FileAttributes.Directory | FileAttributes.Hidden | FileAttributes.System)
            .File(@"D:\M\$RECYCLE.BIN\deleted.mp4")
            .Dir(@"D:\M\Custom icon folder", FileAttributes.Directory | FileAttributes.ReadOnly | FileAttributes.System)
            .File(@"D:\M\Custom icon folder\kept.mp4");

        var (summary, batches) = Scan(fake, @"D:\M");

        Assert.Equal([@"D:\M\Custom icon folder\kept.mp4", @"D:\M\hidden.mp4"], FoundPaths(batches));
        Assert.Equal(3, summary.Skipped.Count(s => s.Reason == SkipReason.SystemItem));
    }

    [Fact]
    public void Share_that_drops_mid_listing_keeps_the_files_already_found()
    {
        var fake = new FakeDirectoryLister()
            .File(@"\\10.0.10.100\share\A\1.mp4")
            .File(@"\\10.0.10.100\share\A\2.mp4")
            .File(@"\\10.0.10.100\share\A\3.mp4")
            .File(@"\\10.0.10.100\share\B\4.mp4")
            .Fail(@"\\10.0.10.100\share\A", SkipReason.NetworkUnavailable, afterEntries: 2);

        var (summary, batches) = Scan(fake, @"\\10.0.10.100\share");

        Assert.Equal(3, batches.Sum(b => b.Files.Count));
        var skipped = Assert.Single(summary.Skipped);
        Assert.Equal((@"\\10.0.10.100\share\A", SkipReason.NetworkUnavailable, true), (skipped.Path, skipped.Reason, skipped.IsFolder));
        Assert.Equal(1, summary.SkippedFolders);
        Assert.Empty(summary.LoginShares);
    }

    [Fact]
    public void Unreachable_server_is_reported_not_thrown()
    {
        var fake = new FakeDirectoryLister().Missing(@"\\10.0.10.100\share", SkipReason.NetworkUnavailable);

        var (summary, batches) = Scan(fake, @"\\10.0.10.100\share");

        Assert.Empty(batches);
        Assert.Equal(SkipReason.NetworkUnavailable, Assert.Single(summary.Skipped).Reason);
        Assert.Equal("0 files found - 1 folder not readable", summary.Describe(0));
    }

    [Theory]
    [InlineData(SkipReason.LoginRequired)]
    [InlineData(SkipReason.AccessDenied)]
    public void Share_root_needing_a_login_reports_its_share(SkipReason reason)
    {
        var fake = new FakeDirectoryLister().Missing(@"\\10.0.10.100\share", reason);

        var (summary, _) = Scan(fake, @"10.0.10.100\share".Insert(0, @"\\"));

        Assert.Equal([@"\\10.0.10.100\share"], summary.LoginShares);
    }

    [Fact]
    public void Denied_subfolder_does_not_ask_for_a_login_but_is_listed()
    {
        var fake = new FakeDirectoryLister()
            .File(@"\\nas\share\ok.mp4")
            .File(@"\\nas\share\Private\x.mp4")
            .Fail(@"\\nas\share\Private", SkipReason.AccessDenied);

        var (summary, batches) = Scan(fake, @"\\nas\share");

        Assert.Equal([@"\\nas\share\ok.mp4"], FoundPaths(batches));
        Assert.Equal(SkipReason.AccessDenied, Assert.Single(summary.Skipped).Reason);
        Assert.Empty(summary.LoginShares);
    }

    [Fact]
    public void Guest_access_blocked_explains_what_to_do()
    {
        var fake = new FakeDirectoryLister().Missing(@"\\nas\public", SkipReason.GuestAccessBlocked);

        var (summary, _) = Scan(fake, @"\\nas\public");

        Assert.Contains("Settings > Network shares", Assert.Single(summary.Skipped).Describe(), StringComparison.Ordinal);
    }

    [Fact]
    public void Junction_back_to_an_ancestor_is_not_followed()
    {
        var fake = new FakeDirectoryLister()
            .File(@"D:\Root\a.mp4")
            .File(@"D:\Root\Sub\b.mp4")
            .Link(@"D:\Root\Sub\LoopToRoot", @"D:\Root");

        var (summary, batches) = Scan(fake, @"D:\Root");

        Assert.Equal([@"D:\Root\a.mp4", @"D:\Root\Sub\b.mp4"], FoundPaths(batches));
        var skipped = Assert.Single(summary.Skipped);
        Assert.Equal((@"D:\Root\Sub\LoopToRoot", SkipReason.Loop), (skipped.Path, skipped.Reason));
    }

    [Fact]
    public void Two_links_to_the_same_outside_folder_are_scanned_once()
    {
        var fake = new FakeDirectoryLister()
            .File(@"E:\Shared\s.mp4")
            .Dir(@"D:\Root")
            .Link(@"D:\Root\L1", @"E:\Shared")
            .Link(@"D:\Root\L2", @"E:\Shared");

        var (summary, batches) = Scan(fake, @"D:\Root");

        Assert.Single(batches.SelectMany(b => b.Files));
        Assert.Equal(SkipReason.Loop, Assert.Single(summary.Skipped).Reason);
    }

    [Fact]
    public void Unresolvable_link_is_skipped_and_other_reparse_points_are_scanned()
    {
        var fake = new FakeDirectoryLister()
            .Link(@"D:\Root\Broken", null)
            .Dir(@"D:\Root\OneDrive", FileAttributes.Directory | FileAttributes.ReparsePoint)
            .File(@"D:\Root\OneDrive\cloud.mp4");

        var (summary, batches) = Scan(fake, @"D:\Root");

        Assert.Equal([@"D:\Root\OneDrive\cloud.mp4"], FoundPaths(batches));
        var broken = Assert.Single(summary.Skipped);
        Assert.Equal((@"D:\Root\Broken", SkipReason.Unreadable), (broken.Path, broken.Reason));
    }

    [Fact]
    public void Link_listed_before_its_sibling_target_does_not_replace_the_real_folder()
    {
        var fake = new FakeDirectoryLister()
            .File(@"D:\Root\Z\clip.mp4")
            .Link(@"D:\Root\A_link", @"D:\Root\Z");

        var (summary, batches) = Scan(fake, @"D:\Root");

        Assert.Equal([@"D:\Root\Z\clip.mp4"], FoundPaths(batches));
        var skipped = Assert.Single(summary.Skipped);
        Assert.Equal((@"D:\Root\A_link", SkipReason.Loop), (skipped.Path, skipped.Reason));
    }

    [Fact]
    public void Link_to_a_descendant_does_not_replace_the_real_folder()
    {
        var fake = new FakeDirectoryLister()
            .File(@"D:\Root\B\Deep\clip.mp4")
            .Link(@"D:\Root\A_link", @"D:\Root\B\Deep");

        var (summary, batches) = Scan(fake, @"D:\Root");

        Assert.Equal([@"D:\Root\B\Deep\clip.mp4"], FoundPaths(batches));
        Assert.Equal(@"D:\Root\A_link", Assert.Single(summary.Skipped).Path);
    }

    [Fact]
    public void Files_arrive_in_batches()
    {
        var fake = new FakeDirectoryLister();
        for (var i = 0; i < 1000; i++)
        {
            fake.File($@"\\10.0.10.100\share\Big\clip{i}.mp4", i);
        }

        var (summary, batches) = Scan(fake, @"\\10.0.10.100\share\Big");

        Assert.True(batches.Count >= 4, $"{batches.Count} batches");
        Assert.All(batches, b => Assert.InRange(b.Files.Count, 1, MediaScanner.BatchSize));
        Assert.Equal(1000, batches[^1].FoundSoFar);
        Assert.Equal(1000, summary.Found);
    }

    [Fact]
    public void Cancel_stops_the_scan_and_marks_the_summary()
    {
        var fake = new FakeDirectoryLister();
        for (var d = 0; d < 50; d++)
        {
            fake.File($@"D:\Many\D{d}\x.mp4");
        }

        using var cts = new CancellationTokenSource();
        fake.OnList = _ =>
        {
            if (fake.Listed.Count == 5)
            {
                cts.Cancel();
            }
        };
        var summary = new MediaScanner(fake).Scan([@"D:\Many"], Classifier, _ => { }, cts.Token);

        Assert.True(summary.Cancelled);
        Assert.StartsWith("Import cancelled", summary.Describe(0), StringComparison.Ordinal);
        Assert.True(fake.Listed.Count < 51, $"{fake.Listed.Count} folders listed after cancel");
    }

    [Fact]
    public async Task Cancel_returns_at_once_even_when_the_server_does_not_answer()
    {
        using var gate = new ManualResetEventSlim(false);
        var fake = new FakeDirectoryLister().File(@"\\10.0.10.100\share\Slow\a.mp4");
        fake.Blocking = (@"\\10.0.10.100\share\Slow", gate);
        using var cts = new CancellationTokenSource();

        var scan = Task.Run(() => new MediaScanner(fake).Scan([@"\\10.0.10.100\share\Slow"], Classifier, _ => { }, cts.Token));
        await Task.Delay(100, TestContext.Current.CancellationToken);
        cts.Cancel();

        // The scanner is stuck inside the listing call: the caller must not wait for it (the view model uses WaitAsync).
        var finished = await Task.WhenAny(scan, Task.Delay(300, TestContext.Current.CancellationToken));
        Assert.NotSame(scan, finished);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => scan.WaitAsync(cts.Token));

        gate.Set();
        var summary = await scan;
        Assert.True(summary.Cancelled);
    }

    [Fact]
    public void Skipped_details_are_capped_but_counts_are_exact()
    {
        var fake = new FakeDirectoryLister();
        for (var i = 0; i < ImportSummary.MaxStoredDetails + 500; i++)
        {
            fake.File($@"D:\Docs\f{i}.txt");
        }

        var (summary, _) = Scan(fake, @"D:\Docs");

        Assert.Equal(ImportSummary.MaxStoredDetails, summary.Skipped.Count);
        Assert.Equal(ImportSummary.MaxStoredDetails + 500, summary.SkippedFiles);
        Assert.Equal("0 files found - 1,500 files skipped", summary.Describe(0));
    }
}
