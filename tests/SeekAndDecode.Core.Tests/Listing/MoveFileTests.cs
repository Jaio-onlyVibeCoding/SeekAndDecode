using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>The list follows a moved file (Move, spec/35 "Copy and Move").</summary>
public class MoveFileTests
{
    private static readonly DateTime Modified = new(2026, 11, 15, 10, 0, 0, DateTimeKind.Utc);

    [Fact]
    public void A_file_moved_into_a_listed_folder_goes_there_with_its_check_mark_and_dates_and_is_analysed_again()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\A\clip.mov", 100, MediaKind.Video, Modified), new FoundFile(@"D:\M\B\other.mov", 5, MediaKind.Video)]);
        list.SetProbeResult(@"D:\M\A\clip.mov", new MediaParseResult(new MediaInfo { Kind = MediaKind.Video }, null));
        var file = list.FindFile(@"D:\M\A\clip.mov")!;
        list.SetChecked(file, true);

        var moved = list.MoveFile(@"D:\M\A\clip.mov", @"D:\M\B\clip.mov")!;

        Assert.Null(list.FindFile(@"D:\M\A\clip.mov"));
        Assert.Same(moved, list.FindFile(@"D:\M\B\clip.mov"));
        Assert.Equal(@"D:\M\B", moved.Parent!.Path);
        Assert.True(moved.IsChecked);
        Assert.Equal(1, list.CheckedCount);
        Assert.Equal(Modified, moved.ModifiedUtc);
        Assert.Equal(MediaProbeState.Pending, moved.ProbeState);
        Assert.Null(list.FindFolder(@"D:\M\A")); // left empty
        Assert.Equal(105, list.TotalBytes);
        Assert.Equal(2, list.FileCount);
    }

    [Fact]
    public void A_file_moved_outside_the_listed_folders_becomes_a_new_top_folder()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\clip.mov", 1, MediaKind.Video), new FoundFile(@"D:\M\keep.mov", 1, MediaKind.Video)]);

        list.MoveFile(@"D:\M\clip.mov", @"E:\Out\clip.mov");

        Assert.NotNull(list.FindFile(@"E:\Out\clip.mov"));
        Assert.Contains(list.Roots, r => r.Path == @"E:\Out");
    }

    [Fact]
    public void A_listed_file_replaced_by_the_move_leaves_the_list()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\A\clip.mov", 10, MediaKind.Video), new FoundFile(@"D:\M\B\clip.mov", 20, MediaKind.Video)]);

        list.MoveFile(@"D:\M\A\clip.mov", @"D:\M\B\clip.mov");

        Assert.Equal(1, list.FileCount);
        Assert.Equal(10, list.FindFile(@"D:\M\B\clip.mov")!.Size);
    }

    [Fact]
    public void Files_converted_from_a_moved_file_stay_listed_in_their_own_folder()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\clip.mov", 10, MediaKind.Video)]);
        list.AddConverted(list.FindFile(@"D:\M\clip.mov")!, @"D:\M\clip_hap.mov", 30, MediaKind.Video, "HAP");

        list.MoveFile(@"D:\M\clip.mov", @"E:\Out\clip.mov");

        var output = list.FindFile(@"D:\M\clip_hap.mov");
        Assert.NotNull(output);
        Assert.Null(output.Source);
        Assert.Equal(2, list.FileCount);
    }

    [Fact]
    public void A_move_in_the_same_folder_is_a_rename_and_an_unlisted_file_is_nothing()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\a.mov", 1, MediaKind.Video)]);

        Assert.Equal("b.mov", list.MoveFile(@"D:\M\a.mov", @"D:\M\b.mov")!.Name);
        Assert.Null(list.MoveFile(@"D:\M\none.mov", @"E:\none.mov"));
    }
}
