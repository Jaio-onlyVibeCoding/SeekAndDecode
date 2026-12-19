using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Listing;

public class ListSortTests
{
    private static FoundFile F(string path, long size = 100) => new(path, size, MediaKind.Video);

    private static MediaList Sample()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4", 300), F(@"D:\M\b.mp4", 100), F(@"D:\M\c10.mp4", 200), F(@"D:\M\c9.mp4", 200), F(@"D:\M\song.wav", 400), F(@"D:\M\wait.mp4", 500), F(@"D:\M\Sub\z.mp4", 50)]);
        Probe(list, @"D:\M\a.mp4", new MediaInfo { Kind = MediaKind.Video, VideoCodec = "HAP", Width = 1920, Height = 1080, FrameRate = 25 });
        Probe(list, @"D:\M\b.mp4", new MediaInfo { Kind = MediaKind.Video, VideoCodec = "H.264", Width = 3840, Height = 2160, FrameRate = 100 });
        Probe(list, @"D:\M\c10.mp4", new MediaInfo { Kind = MediaKind.Video, VideoCodec = "AV1", Width = 720, Height = 576, FrameRate = 9 });
        Probe(list, @"D:\M\c9.mp4", new MediaInfo { Kind = MediaKind.Video, VideoCodec = "AV1", Width = 720, Height = 576, FrameRate = 9 });
        Probe(list, @"D:\M\song.wav", new MediaInfo { Kind = MediaKind.Audio, HasAudio = true });
        return list;
    }

    private static void Probe(MediaList list, string path, MediaInfo info) => list.SetProbeResult(path, new MediaParseResult(info, null));

    private static string[] Files(MediaList list) => [.. list.Flatten().Where(r => r.Node is FileNode).Select(r => r.Node.Name)];

    private static MediaList In(ListViewMode view, ListColumn column, bool descending = false)
    {
        var list = Sample();
        list.View = view;
        list.Sort = new ListSort(column, descending);
        return list;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void A_value_the_metadata_cannot_tell_goes_last_in_both_directions(bool descending)
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\known.mp4"), F(@"D:\M\alpha.mp4"), F(@"D:\M\unknown.mp4")]);
        Probe(list, @"D:\M\known.mp4", new MediaInfo { Kind = MediaKind.Video, HasAlpha = false });
        Probe(list, @"D:\M\alpha.mp4", new MediaInfo { Kind = MediaKind.Video, HasAlpha = true });
        Probe(list, @"D:\M\unknown.mp4", new MediaInfo { Kind = MediaKind.Video, PixelFormatFromDecoderOnly = true });
        list.View = ListViewMode.FilesOnly;
        list.Sort = new ListSort(ListColumn.AlphaChannel, descending);

        Assert.Equal("unknown.mp4", Files(list)[^1]);
    }

    [Fact]
    public void A_click_goes_lowest_first_highest_first_then_back_and_another_column_starts_again()
    {
        var first = ListSort.Next(null, ListColumn.Size);
        Assert.Equal(new ListSort(ListColumn.Size), first);
        var second = ListSort.Next(first, ListColumn.Size);
        Assert.Equal(new ListSort(ListColumn.Size, Descending: true), second);
        Assert.Null(ListSort.Next(second, ListColumn.Size));
        Assert.Equal(new ListSort(ListColumn.Name), ListSort.Next(second, ListColumn.Name));
    }

    [Fact]
    public void Numbers_compare_as_numbers_not_as_text()
    {
        Assert.Equal(["c9.mp4", "c10.mp4", "a.mp4", "b.mp4", "song.wav", "wait.mp4", "z.mp4"], Files(In(ListViewMode.FilesOnly, ListColumn.FrameRate)));
    }

    [Fact]
    public void Files_without_a_value_go_last_also_highest_first_and_equal_values_keep_the_name_order()
    {
        Assert.Equal(["b.mp4", "a.mp4", "c9.mp4", "c10.mp4", "song.wav", "wait.mp4", "z.mp4"], Files(In(ListViewMode.FilesOnly, ListColumn.FrameRate, descending: true)));
    }

    [Fact]
    public void Resolution_sorts_by_total_pixels()
    {
        Assert.Equal(["c9.mp4", "c10.mp4", "a.mp4", "b.mp4"], Files(In(ListViewMode.FilesOnly, ListColumn.Resolution)).Take(4));
    }

    [Fact]
    public void Size_and_name_sort_all_the_files_in_files_only()
    {
        Assert.Equal(["z.mp4", "b.mp4", "c9.mp4", "c10.mp4", "a.mp4", "song.wav", "wait.mp4"], Files(In(ListViewMode.FilesOnly, ListColumn.Size)));
        Assert.Equal(["z.mp4", "wait.mp4", "song.wav", "c10.mp4", "c9.mp4", "b.mp4", "a.mp4"], Files(In(ListViewMode.FilesOnly, ListColumn.Name, descending: true)));
    }

    [Fact]
    public void In_the_tree_files_sort_inside_their_folder_and_folders_stay_first_by_name()
    {
        var list = In(ListViewMode.Tree, ListColumn.Size, descending: true);

        Assert.Equal([@"D:\M", "Sub", "z.mp4", "wait.mp4", "song.wav", "a.mp4", "c9.mp4", "c10.mp4", "b.mp4"], list.Flatten().Select(r => r.Node.Name));
    }

    [Fact]
    public void The_filter_still_applies_to_a_sorted_list_and_no_sort_is_the_natural_order()
    {
        var list = In(ListViewMode.FilesOnly, ListColumn.Size, descending: true);
        list.Filter = f => f.Name.StartsWith('c');
        Assert.Equal(["c9.mp4", "c10.mp4"], Files(list));

        list.Filter = null;
        list.Sort = null;
        Assert.Equal(["z.mp4", "a.mp4", "b.mp4", "c9.mp4", "c10.mp4", "song.wav", "wait.mp4"], Files(list));
    }

    [Theory]
    [InlineData(ListColumn.Resolution, false)]
    [InlineData(ListColumn.Resolution, true)]
    [InlineData(ListColumn.Size, true)]
    public void Selected_puts_the_checked_files_on_top_without_folders_each_part_in_the_column_order(ListColumn column, bool descending)
    {
        var order = Files(In(ListViewMode.FilesOnly, column, descending));
        string[] checkedNames = ["z.mp4", "b.mp4", "song.wav"];
        var list = In(ListViewMode.Selected, column, descending);
        foreach (var path in new[] { @"D:\M\Sub\z.mp4", @"D:\M\b.mp4", @"D:\M\song.wav" })
        {
            list.SetChecked(list.FindFile(path)!, true);
        }

        Assert.All(list.Flatten(), r => Assert.IsType<FileNode>(r.Node));
        Assert.Equal([.. order.Where(checkedNames.Contains), .. order.Where(n => !checkedNames.Contains(n))], Files(list));

        // A check changes the version the page watches, and the row moves at the next build
        var version = list.CheckVersion;
        list.SetChecked(list.FindFile(@"D:\M\b.mp4")!, false);
        Assert.True(list.CheckVersion > version);
        Assert.True(Array.IndexOf(Files(list), "b.mp4") >= 2);
        Assert.Equal(["song.wav", "z.mp4"], Files(list)[..2].Order());
    }
}
