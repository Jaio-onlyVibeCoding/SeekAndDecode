using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Import;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Integration.Tests;

/// <summary>M2 acceptance on the generated assets (tests/make-assets.ps1): real tree with NFD accent, symbols, hidden/system files,
/// a path over 260 characters and a junction loop; the awkward-names folder.</summary>
public class AssetTreeImportTests
{
    private static (ImportSummary Summary, MediaList List) Import(string folder)
    {
        var list = new MediaList();
        var summary = new MediaScanner(new PhysicalDirectoryLister())
            .Scan([folder], new MediaTypeClassifier(new ImportSettings()), b => list.Add(b.RootPath, b.Files), CancellationToken.None);
        return (summary, list);
    }

    [Fact]
    public void Generated_tree_imports_with_the_loop_skipped_and_alerts_flagged()
    {
        var tree = Path.Combine(TestEnvironment.AssetsDir, "tree");
        Assert.True(Directory.Exists(Path.Combine(tree, "Show", "Day_2", "loop_to_tree")), "run tests/make-assets.ps1");

        var (summary, list) = Import(tree);

        var names = list.Files.Select(f => f.Name).Order(StringComparer.Ordinal).ToArray();
        Assert.Equal(
            ["Intro café (final).mp4", "backdrop.png", "clip_001.mp4", "deep_clip.mp4", "hidden_take.wav", "loop_A&B.mp4", "music_bed.wav"],
            names);
        Assert.True(list.Files.Single(f => f.Name == "deep_clip.mp4").Path.Length > 260);
        Assert.Contains(summary.Skipped, s => s.Reason == SkipReason.Loop && s.Path.EndsWith("loop_to_tree", StringComparison.Ordinal));
        Assert.Contains(summary.Skipped, s => s.Reason == SkipReason.SystemItem && s.Path.EndsWith("Thumbs.db", StringComparison.Ordinal));
        Assert.Contains(summary.Skipped, s => s.Reason == SkipReason.Unsupported && s.Path.EndsWith("readme.txt", StringComparison.Ordinal));
        Assert.Equal(3, summary.SkippedFiles + summary.SkippedFolders);
        Assert.Equal(list.Files.Sum(f => new FileInfo(f.Path).Length), list.TotalBytes);

        var intro = list.Files.Single(f => f.Name.StartsWith("Intro", StringComparison.Ordinal));
        Assert.Equal(
            [FilenameIssueKind.Space, FilenameIssueKind.NonAscii, FilenameIssueKind.Space, FilenameIssueKind.DisallowedSymbol, FilenameIssueKind.DisallowedSymbol],
            intro.Alerts.Issues.Select(i => i.Kind));
        Assert.Equal(2, list.AlertFileCount);
    }

    [Fact]
    public void Awkward_names_folder_is_flagged()
    {
        var (summary, list) = Import(Path.Combine(TestEnvironment.AssetsDir, "names"));

        Assert.Equal(4, list.FileCount);
        Assert.Empty(summary.Skipped);
        var longFile = Assert.Single(list.Files, f => f.Path.Length > 260);

        // Default criteria: the plain-ASCII long name is fine, the other three (spaces, accents, emoji) are flagged.
        Assert.Equal(3, list.AlertFileCount);
        Assert.False(longFile.Alerts.HasIssues);

        list.UpdateRules(FilenameAlertRules.Defaults with { CheckMaxNameLength = true });
        Assert.Equal(4, list.AlertFileCount);
    }
}
