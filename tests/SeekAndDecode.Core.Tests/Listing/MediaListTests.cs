using SeekAndDecode.Core.FileNames;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Tests.Listing;

public class MediaListTests
{
    private static FoundFile F(string path, long size = 100, MediaKind kind = MediaKind.Video) => new(path, size, kind);

    private static string[] Names(MediaList list, bool onlyAlerts = false) =>
        [.. list.Flatten(onlyAlerts).Select(r => new string(' ', r.Depth * 2) + r.Node.Name)];

    [Fact]
    public void Files_only_lists_every_file_without_folders_and_a_filter_applies()
    {
        var list = FileFoldersSample();
        list.View = ListViewMode.FilesOnly;

        Assert.Equal(["a.mp4", "b.mp4", "c.mp4", "d.mp4"], Names(list).Order(StringComparer.Ordinal));
        Assert.All(list.Flatten(), r => Assert.Equal(0, r.Depth));
        Assert.All(list.Flatten(), r => Assert.IsType<FileNode>(r.Node));

        list.Filter = f => f.Name == "c.mp4";
        Assert.Equal(["c.mp4"], Names(list));
    }

    [Fact]
    public void A_new_size_moves_the_totals_of_the_list_the_folders_and_the_checked_files()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\Sub\a.mp4", 100), F(@"D:\M\b.mp4", 50)]);
        var file = list.FindFile(@"D:\M\Sub\a.mp4")!;
        list.SetChecked(file, true);

        list.UpdateSize(file, 300);

        Assert.Equal(350, list.TotalBytes);
        Assert.Equal(300, list.CheckedBytes);
        Assert.Equal(300, file.Parent!.TotalBytes);
        Assert.Equal(350, list.Roots[0].TotalBytes);
    }

    [Fact]
    public void Analysing_again_empties_the_values_and_counts_the_file_as_waiting()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4")]);
        var file = list.FindFile(@"D:\M\a.mp4")!;
        list.SetProbeResult(file.Path, new SeekAndDecode.Core.Media.MediaParseResult(null, "damaged"));
        Assert.Equal(1, list.FailedProbeCount);

        list.BeginAnalysisAgain(file);

        Assert.Equal(0, list.FailedProbeCount);
        Assert.Equal(1, list.PendingProbeCount);
        Assert.Null(file.ProbeError);
        Assert.Null(file.Media);
    }

    private static MediaList FileFoldersSample()
    {
        var list = new MediaList { View = ListViewMode.FileFolders };
        list.Add(@"D:\Media", [F(@"D:\Media\Show\Day 1\a.mp4"), F(@"D:\Media\Show\Day 1\b.mp4", 300), F(@"D:\Media\Show\Day_2\c.mp4"), F(@"D:\Media\d.mp4", 50)]);
        return list;
    }

    [Fact]
    public void File_folders_only_lists_just_the_folders_with_own_files_in_tree_order()
    {
        var list = FileFoldersSample();

        Assert.Equal([@"D:\Media", "  d.mp4", "Day 1", "  a.mp4", "  b.mp4", "Day_2", "  c.mp4"], Names(list)); // "Show" has no files of its own
        Assert.All(list.Flatten().Where(r => r.Node is FolderNode), r => Assert.True(r.DirectFilesOnly));
    }

    [Fact]
    public void File_folders_only_folder_check_box_reaches_only_its_own_files()
    {
        var list = FileFoldersSample();
        var root = list.Roots[0];

        list.SetChecked(root, true);

        Assert.Equal(1, list.CheckedCount);
        Assert.Equal(1, root.DirectCheckedCount);
        Assert.Equal(50, root.DirectBytes);
        Assert.True(list.FindFile(@"D:\Media\d.mp4")!.IsChecked);
        Assert.False(list.FindFile(@"D:\Media\Show\Day 1\a.mp4")!.IsChecked);
    }

    [Fact]
    public void File_folders_only_collapsing_a_folder_hides_only_its_files_and_filters_still_apply()
    {
        var list = FileFoldersSample();
        MediaList.SetExpanded(list.Roots[0], false);

        Assert.Equal([@"D:\Media", "Day 1", "  a.mp4", "  b.mp4", "Day_2", "  c.mp4"], Names(list));

        MediaList.SetExpanded(list.Roots[0], true);
        list.Filter = f => f.Name.StartsWith('c');
        Assert.Equal(["Day_2", "  c.mp4"], Names(list));

        list.Filter = null;
        list.OnlyAlerts = true;
        Assert.Empty(list.Flatten());
    }

    [Theory]
    [InlineData(@"D:\Media\Clips", "Clips")]
    [InlineData(@"D:\", @"D:\")]
    [InlineData(@"\\nas\share", @"\\nas\share")]
    [InlineData(@"\\nas\share\Clips", "Clips")]
    public void Root_short_name_is_the_folder_name_or_the_path_when_it_has_none(string root, string expected)
    {
        var list = new MediaList();
        list.Add(root, [F(root.TrimEnd('\\') + @"\a.mp4")]);

        Assert.Equal(expected, list.Roots[0].ShortName);
    }

    [Fact]
    public void Imported_folder_becomes_a_root_with_subfolders_and_files_sorted_folders_first()
    {
        var list = new MediaList();

        list.Add(@"D:\Media", [F(@"D:\Media\b.mp4"), F(@"D:\Media\Sub\clip10.mp4"), F(@"D:\Media\Sub\clip2.mp4"), F(@"D:\Media\a.mp4")]);

        Assert.Equal([@"D:\Media", "  Sub", "    clip2.mp4", "    clip10.mp4", "  a.mp4", "  b.mp4"], Names(list));
    }

    [Fact]
    public void Loose_files_sit_under_their_parent_folder_and_share_it()
    {
        var list = new MediaList();

        list.Add(@"C:\Clips", [F(@"C:\Clips\one.mp4")]);
        list.Add(@"C:\Clips", [F(@"C:\Clips\two.mp4")]);
        list.Add(@"E:\Other", [F(@"E:\Other\x.wav", kind: MediaKind.Audio)]);

        Assert.Equal([@"C:\Clips", "  one.mp4", "  two.mp4", @"E:\Other", "  x.wav"], Names(list));
    }

    [Fact]
    public void Same_full_path_is_never_listed_twice_case_insensitive()
    {
        var list = new MediaList();
        list.Add(@"D:\Media", [F(@"D:\Media\a.mp4")]);

        var result = list.Add(@"d:\media", [F(@"d:\MEDIA\A.MP4"), F(@"D:/Media/a.mp4"), F(@"D:\Media\b.mp4")]);

        Assert.Equal(new AddResult(1, 2), result);
        Assert.Equal(2, list.FileCount);
        Assert.True(list.Contains(@"d:\media\a.MP4"));
    }

    [Fact]
    public void Subfolder_imported_after_its_parent_merges_into_the_existing_root()
    {
        var list = new MediaList();
        list.Add(@"D:\Media", [F(@"D:\Media\a.mp4")]);

        list.Add(@"D:\Media\Sub\Deep", [F(@"D:\Media\Sub\Deep\x.mp4")]);

        Assert.Equal([@"D:\Media", "  Sub", "    Deep", "      x.mp4", "  a.mp4"], Names(list));
    }

    [Fact]
    public void Parent_imported_after_a_subfolder_takes_the_old_root_under_it_keeping_check_and_collapse()
    {
        var list = new MediaList();
        list.Add(@"D:\Media\Sub", [F(@"D:\Media\Sub\x.mp4", 10), F(@"D:\Media\Sub\Inner\y.mp4", 20)]);
        list.SetChecked(list.FindFile(@"D:\Media\Sub\x.mp4")!, true);
        MediaList.SetExpanded(list.Roots[0].Folders[0], false);

        list.Add(@"D:\Media", [F(@"D:\Media\a.mp4", 1)]);

        Assert.Equal([@"D:\Media", "  Sub", "    Inner", "    x.mp4", "  a.mp4"], Names(list));
        var root = Assert.Single(list.Roots);
        Assert.Equal((3, 31L, 1), (root.FileCount, root.TotalBytes, root.CheckedCount));
        Assert.True(list.FindFile(@"D:\Media\Sub\x.mp4")!.IsChecked);
        Assert.False(root.Folders[0].Folders[0].IsExpanded);
        Assert.Same(root.Folders[0], list.FindFile(@"D:\Media\Sub\x.mp4")!.Parent);
    }

    [Fact]
    public void Network_paths_by_ip_build_the_same_tree()
    {
        var list = new MediaList();

        list.Add(@"\\10.0.10.100\share", [F(@"\\10.0.10.100\share\Video\a.mov"), F(@"\\10.0.10.100\share\b.mov")]);
        list.Add(@"\\10.0.10.100\SHARE\Video", [F(@"\\10.0.10.100\SHARE\Video\A.MOV")]);

        Assert.Equal([@"\\10.0.10.100\share", "  Video", "    a.mov", "  b.mov"], Names(list));
    }

    [Fact]
    public void Long_paths_are_listed()
    {
        var deep = @"C:\" + string.Join('\\', Enumerable.Repeat("folder_with_a_long_name", 15));
        var list = new MediaList();

        list.Add(deep, [F(deep + @"\clip.mp4")]);

        Assert.True(deep.Length > 260);
        Assert.Equal(1, list.FileCount);
        Assert.Equal("clip.mp4", list.Files.Single().Name);
    }

    [Fact]
    public void Sizes_add_up_per_folder_and_in_total()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4", 1000), F(@"D:\M\S\b.mp4", 2000), F(@"D:\M\S\c.mp4", 3000)]);
        list.Add(@"E:\N", [F(@"E:\N\d.wav", 5)]);

        Assert.Equal(6005, list.TotalBytes);
        Assert.Equal(4, list.FileCount);
        Assert.Equal(6000, list.Roots[0].TotalBytes);
        Assert.Equal(5000, list.Roots[0].Folders[0].TotalBytes);
        Assert.Equal(2, list.Roots[0].Folders[0].FileCount);
    }

    [Fact]
    public void Checking_a_folder_checks_all_its_files_and_folder_state_is_three_way()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4", 1), F(@"D:\M\S\b.mp4", 2), F(@"D:\M\S\c.mp4", 4)]);
        var root = list.Roots[0];
        var sub = root.Folders[0];

        list.SetChecked(sub, true);

        Assert.Equal(CheckState.Checked, sub.CheckState);
        Assert.Equal(CheckState.Mixed, root.CheckState);
        Assert.Equal(CheckState.Mixed, list.AllCheckState);
        Assert.Equal((2, 6L), (list.CheckedCount, list.CheckedBytes));
        Assert.Equal([@"D:\M\S\b.mp4", @"D:\M\S\c.mp4"], list.CheckedFiles.Select(f => f.Path));

        list.SetChecked(list.FindFile(@"D:\M\a.mp4")!, true);
        Assert.Equal(CheckState.Checked, root.CheckState);
        Assert.Equal(CheckState.Checked, list.AllCheckState);

        list.SetChecked(root, false);
        Assert.Equal((0, 0L), (list.CheckedCount, list.CheckedBytes));
        Assert.Equal(CheckState.Unchecked, list.AllCheckState);
    }

    [Fact]
    public void Select_all_and_deselect_all()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4", 1), F(@"D:\M\b.mp4", 2)]);

        list.SetAllChecked(true);
        Assert.Equal((2, 3L), (list.CheckedCount, list.CheckedBytes));

        list.SetAllChecked(false);
        Assert.Equal(0, list.CheckedCount);
    }

    [Fact]
    public void Removing_files_updates_totals_and_prunes_empty_folders()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4", 1), F(@"D:\M\S\b.mp4", 2)]);
        list.SetAllChecked(true);

        var removed = list.Remove([list.FindFile(@"D:\M\S\b.mp4")!]);

        Assert.Equal(1, removed);
        Assert.Equal([@"D:\M", "  a.mp4"], Names(list));
        Assert.Equal((1, 1L, 1, 1L), (list.FileCount, list.TotalBytes, list.CheckedCount, list.CheckedBytes));
        Assert.False(list.Contains(@"D:\M\S\b.mp4"));

        list.Remove([list.Roots[0]]);
        Assert.Empty(list.Roots);
        Assert.Equal((0, 0L, 0), (list.FileCount, list.TotalBytes, list.CheckedCount));
    }

    [Fact]
    public void Removed_file_can_be_imported_again()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4")]);
        list.Remove([list.FindFile(@"D:\M\a.mp4")!]);

        Assert.Equal(new AddResult(1, 0), list.Add(@"D:\M", [F(@"D:\M\a.mp4")]));
    }

    [Fact]
    public void Clear_empties_everything()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a b.mp4", 7)]);
        list.SetAllChecked(true);

        list.Clear();

        Assert.Empty(list.Flatten());
        Assert.Equal((0, 0L, 0, 0L, 0), (list.FileCount, list.TotalBytes, list.CheckedCount, list.CheckedBytes, list.AlertFileCount));
    }

    [Fact]
    public void Collapsed_folder_hides_its_content()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4"), F(@"D:\M\S\b.mp4")]);

        MediaList.SetExpanded(list.Roots[0].Folders[0], false);
        Assert.Equal([@"D:\M", "  S", "  a.mp4"], Names(list));

        MediaList.SetExpanded(list.Roots[0], false);
        Assert.Equal([@"D:\M"], Names(list));
    }

    [Fact]
    public void Alerts_are_computed_counted_and_filtered()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\ok.mp4"), F(@"D:\M\my clip.mp4"), F(@"D:\M\S\caf" + "\u00E9.mp4"), F(@"D:\M\T\fine.mp4")]);

        Assert.Equal(2, list.AlertFileCount);
        Assert.True(list.FindFile(@"D:\M\my clip.mp4")!.Alerts.HasIssues);
        Assert.Equal([@"D:\M", "  S", "    caf\u00E9.mp4", "  my clip.mp4"], Names(list, onlyAlerts: true));
    }

    [Fact]
    public void Changing_the_rules_updates_all_rows()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\my clip.mp4"), F(@"D:\M\a&b.mp4")]);
        Assert.Equal(2, list.AlertFileCount);

        list.UpdateRules(FilenameAlertRules.Defaults with { CheckSpaces = false });
        Assert.Equal(1, list.AlertFileCount);
        Assert.False(list.FindFile(@"D:\M\my clip.mp4")!.Alerts.HasIssues);

        list.UpdateRules(FilenameAlertRules.Defaults with { Enabled = false });
        Assert.Equal(0, list.AlertFileCount);
        Assert.Empty(list.Flatten(onlyAlerts: true));
    }

    [Fact]
    public void Folder_names_are_checked_only_with_the_folder_option()
    {
        var list = new MediaList();
        list.Add(@"D:\My Media", [F(@"D:\My Media\Sub dir\ok.mp4")]);

        Assert.False(list.Roots[0].Alerts.HasIssues);
        Assert.Empty(list.Flatten(onlyAlerts: true));

        list.UpdateRules(FilenameAlertRules.Defaults with { CheckFolderNames = true });

        Assert.True(list.Roots[0].Alerts.HasIssues);
        Assert.True(list.Roots[0].Folders[0].Alerts.HasIssues);
        Assert.Equal(0, list.AlertFileCount);
        Assert.Equal([@"D:\My Media", "  Sub dir"], Names(list, onlyAlerts: true));
    }

    [Fact]
    public void Folder_option_does_not_flag_a_share_or_drive_root_itself()
    {
        var list = new MediaList(FilenameAlertRules.Defaults with { CheckFolderNames = true });
        list.Add(@"\\10.0.10.100\my share", [F(@"\\10.0.10.100\my share\ok.mp4")]);
        list.Add(@"E:\", [F(@"E:\ok.mp4")]);

        Assert.All(list.Roots, r => Assert.False(r.Alerts.HasIssues));
    }

    [Fact]
    public void Removing_a_flagged_file_updates_the_counter()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a b.mp4"), F(@"D:\M\ok.mp4")]);

        list.Remove([list.FindFile(@"D:\M\a b.mp4")!]);

        Assert.Equal(0, list.AlertFileCount);
        Assert.Equal(0, list.Roots[0].AlertCount);
    }

    [Fact]
    public void Five_thousand_files_are_added_quickly()
    {
        var files = Enumerable.Range(0, 5000).Select(i => F($@"D:\Big\Folder{i % 50}\clip {i}.mp4", i)).ToList();
        var list = new MediaList();
        var watch = System.Diagnostics.Stopwatch.StartNew();

        foreach (var batch in files.Chunk(250))
        {
            list.Add(@"D:\Big", batch);
            _ = list.Flatten();
        }

        Assert.Equal(5000, list.FileCount);
        Assert.Equal(5000, list.AlertFileCount);
        Assert.True(watch.Elapsed < TimeSpan.FromSeconds(5), $"took {watch.Elapsed}");
    }

    [Fact]
    public void Invert_checked_swaps_checked_and_unchecked_files_and_keeps_the_totals_right()
    {
        var list = new MediaList();
        list.Add("D:/M", [F("D:/M/a.mp4", 10), F("D:/M/b.mp4", 20), F("D:/M/c.mp4", 40)]);
        list.SetChecked(list.FindFile("D:/M/a.mp4")!, true);

        list.InvertChecked();

        Assert.Equal(["b.mp4", "c.mp4"], list.CheckedFiles.Select(f => f.Name));
        Assert.Equal(2, list.CheckedCount);
        Assert.Equal(60, list.CheckedBytes);
    }

    [Fact]
    public void Remove_checked_drops_only_checked_files_and_the_folders_left_empty()
    {
        var list = new MediaList();
        list.Add("D:/M", [F("D:/M/a.mp4", 10), F("D:/M/Sub/b.mp4", 20), F("D:/M/c.mp4", 40)]);
        list.SetChecked(list.FindFile("D:/M/Sub/b.mp4")!, true);
        list.SetChecked(list.FindFile("D:/M/c.mp4")!, true);

        var removed = list.RemoveChecked();

        Assert.Equal(2, removed);
        Assert.Equal([@"D:\M", "  a.mp4"], Names(list));
        Assert.Equal(0, list.CheckedCount);
        Assert.Equal(10, list.TotalBytes);
    }

    [Fact]
    public void Expand_all_and_collapse_all_reach_every_folder()
    {
        var list = new MediaList();
        list.Add("D:/M", [F("D:/M/A/a.mp4"), F("D:/M/A/Deep/d.mp4"), F("D:/M/B/b.mp4")]);

        Assert.True(list.AllExpanded);
        list.SetAllExpanded(false);
        Assert.False(list.AllExpanded);
        Assert.Equal([@"D:\M"], Names(list));

        list.SetAllExpanded(true);
        Assert.Equal([@"D:\M", "  A", "    Deep", "      d.mp4", "    a.mp4", "  B", "    b.mp4"], Names(list));
        Assert.True(list.AllExpanded);

        MediaList.SetExpanded(list.Roots[0].Folders[0], false);
        Assert.False(list.AllExpanded);
    }
}
