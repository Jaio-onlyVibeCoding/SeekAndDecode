using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>Rules change on a large list (spec/45): names are checked off the list thread, then the results are stored in one step.</summary>
public class BackgroundRulesCheckTests
{
    private static MediaList Sample()
    {
        var list = new MediaList();
        list.Add(@"D:\M",
        [
            new FoundFile(@"D:\M\ok.mov", 10, MediaKind.Video),
            new FoundFile(@"D:\M\my clip.mov", 20, MediaKind.Video),
            new FoundFile(@"D:\M\sub folder\also bad.mov", 30, MediaKind.Video),
        ]);
        return list;
    }

    [Fact]
    public void Same_outcome_as_the_direct_recheck()
    {
        var rules = FilenameAlertRules.Defaults with { CheckSpaces = false, CheckFolderNames = true, ExtraForbiddenCharacters = "k" };
        var direct = Sample();
        direct.UpdateRules(rules);

        var list = Sample();
        var (nodes, checker) = list.BeginRulesUpdate(rules);
        list.ApplyChecked(MediaList.CheckNames(nodes, checker, rules, TestContext.Current.CancellationToken));

        Assert.Equal(direct.AlertFileCount, list.AlertFileCount);
        foreach (var file in direct.Files)
        {
            Assert.Equal(file.Alerts.HasIssues, list.FindFile(file.Path)!.Alerts.HasIssues);
        }
    }

    [Fact]
    public void Nothing_changes_until_the_results_are_applied()
    {
        var list = Sample();
        var before = list.AlertFileCount;
        Assert.Equal(2, before);

        var rules = FilenameAlertRules.Defaults with { CheckSpaces = false };
        var (nodes, checker) = list.BeginRulesUpdate(rules);
        var results = MediaList.CheckNames(nodes, checker, rules, TestContext.Current.CancellationToken);
        Assert.Equal(before, list.AlertFileCount);

        list.ApplyChecked(results);
        Assert.Equal(0, list.AlertFileCount);
    }

    [Fact]
    public void A_file_added_during_the_check_uses_the_new_rules()
    {
        var list = Sample();
        var rules = FilenameAlertRules.Defaults with { CheckSpaces = false, ExtraForbiddenCharacters = "z" };
        var (nodes, checker) = list.BeginRulesUpdate(rules);
        var results = MediaList.CheckNames(nodes, checker, rules, TestContext.Current.CancellationToken);

        list.Add(@"D:\M", [new FoundFile(@"D:\M\late_z.mov", 5, MediaKind.Video)]);
        list.ApplyChecked(results);

        Assert.True(list.FindFile(@"D:\M\late_z.mov")!.Alerts.HasIssues);
        Assert.Equal(1, list.AlertFileCount);
    }

    [Fact]
    public void Folder_names_are_checked_only_when_asked()
    {
        var off = FilenameAlertRules.Defaults with { CheckFolderNames = false };
        var on = FilenameAlertRules.Defaults with { CheckFolderNames = true };
        var list = Sample();

        var (nodes, checker) = list.BeginRulesUpdate(off);
        var results = MediaList.CheckNames(nodes, checker, off, TestContext.Current.CancellationToken);
        Assert.All(nodes.OfType<FolderNode>(), f => Assert.False(results[f].HasIssues));

        (nodes, checker) = list.BeginRulesUpdate(on);
        results = MediaList.CheckNames(nodes, checker, on, TestContext.Current.CancellationToken);
        Assert.Contains(nodes.OfType<FolderNode>(), f => f.Name == "sub folder" && results[f].HasIssues);
    }
}
