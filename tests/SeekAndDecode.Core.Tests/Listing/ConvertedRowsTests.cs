using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>Converted files shown under their source (spec/30).</summary>
public class ConvertedRowsTests
{
    private static FoundFile F(string path, long size = 100, MediaKind kind = MediaKind.Video) => new(path, size, kind);

    private static string[] Names(MediaList list) =>
        [.. list.Flatten().Select(r => new string(' ', r.Depth * 2) + r.Node.Name)];

    private static (MediaList List, FileNode Source) Sample()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [F(@"D:\M\a.mp4", 100), F(@"D:\M\b.mp4", 200), F(@"D:\M\Sub\c.mp4", 300)]);
        list.TakeNewFiles();
        return (list, list.FindFile(@"D:\M\a.mp4")!);
    }

    [Fact]
    public void An_output_becomes_a_row_under_its_source_even_in_another_folder_and_waits_for_its_analysis()
    {
        var (list, source) = Sample();

        var child = list.AddConverted(source, @"E:\Out\a.mov", 1000, MediaKind.Video, "HAP Q");

        Assert.NotNull(child);
        Assert.Same(source, child.Source);
        Assert.True(child.IsConverted);
        Assert.Equal("HAP Q", child.ConversionTag);
        Assert.Same(source.Parent, child.Parent);
        Assert.Equal(["D:\\M", "  Sub", "    c.mp4", "  a.mp4", "    a.mov", "  b.mp4"], Names(list));
        Assert.Equal([child], list.TakeNewFiles());
        Assert.Equal(MediaProbeState.Pending, child.ProbeState);
        Assert.Equal(4, list.FileCount);
        Assert.Equal(1600, list.TotalBytes);
        Assert.Equal(4, list.Roots[0].FileCount);
        Assert.Equal(1600, list.Roots[0].TotalBytes);
        Assert.True(list.Contains(@"E:\Out\a.mov"));
        Assert.Contains(child, list.Files);
    }

    [Fact]
    public void Converting_a_converted_file_nests_one_more_level_and_collapsing_hides_the_children()
    {
        var (list, source) = Sample();
        var child = list.AddConverted(source, @"D:\M\a.mov", 10, MediaKind.Video, "HAP")!;
        list.AddConverted(child, @"D:\M\a.wav", 10, MediaKind.Audio, "WAV");

        Assert.Equal(["D:\\M", "  Sub", "    c.mp4", "  a.mp4", "    a.mov", "      a.wav", "  b.mp4"], Names(list));

        MediaList.SetConvertedExpanded(source, false);

        Assert.Equal(["D:\\M", "  Sub", "    c.mp4", "  a.mp4", "  b.mp4"], Names(list));
        Assert.Equal(5, list.FileCount);
    }

    [Fact]
    public void An_output_already_listed_is_not_listed_twice_it_is_updated_and_analysed_again()
    {
        var (list, source) = Sample();
        var child = list.AddConverted(source, @"D:\M\a.mov", 10, MediaKind.Video, "HAP")!;
        list.TakeNewFiles();
        list.SetProbeResult(child.Path, new MediaParseResult(new MediaInfo { Kind = MediaKind.Video }, null));

        var again = list.AddConverted(source, @"d:\m\A.MOV", 50, MediaKind.Video, "HAP Q");

        Assert.Same(child, again);
        Assert.Equal("HAP Q", child.ConversionTag);
        Assert.Equal(50, child.Size);
        Assert.Equal(MediaProbeState.Pending, child.ProbeState);
        Assert.Equal([child], list.TakeNewFiles());
        Assert.Single(source.Converted);
        Assert.Equal(650, list.TotalBytes);

        // A normal row with that path stays where it is
        var b = list.FindFile(@"D:\M\b.mp4")!;
        Assert.Same(b, list.AddConverted(source, @"D:\M\b.mp4", 200, MediaKind.Video, "MP4 Standard"));
        Assert.False(b.IsConverted);
        Assert.Single(source.Converted);
    }

    [Fact]
    public void Removing_a_source_removes_its_converted_rows_and_removing_a_child_keeps_the_source()
    {
        var (list, source) = Sample();
        var child = list.AddConverted(source, @"E:\Out\a.mov", 1000, MediaKind.Video, "HAP")!;
        var nested = list.AddConverted(child, @"E:\Out\a.wav", 10, MediaKind.Audio, "WAV")!;
        list.SetChecked(nested, true);

        Assert.Equal(1, list.Remove([nested]));
        Assert.Equal(0, list.CheckedCount);
        Assert.Empty(child.Converted);
        Assert.Equal(4, list.FileCount);

        Assert.Equal(2, list.Remove([source]));
        Assert.False(list.Contains(@"E:\Out\a.mov"));
        Assert.Equal(2, list.FileCount);
        Assert.Equal(500, list.TotalBytes);
        Assert.Equal(["D:\\M", "  Sub", "    c.mp4", "  b.mp4"], Names(list));
    }

    [Fact]
    public void A_folder_check_box_and_remove_checked_include_the_converted_rows()
    {
        var (list, source) = Sample();
        var child = list.AddConverted(source, @"E:\Out\a.mov", 1000, MediaKind.Video, "HAP")!;

        list.SetChecked(list.Roots[0], true);

        Assert.True(child.IsChecked);
        Assert.Equal(CheckState.Checked, list.Roots[0].CheckState);
        list.SetChecked(source, false);
        list.SetChecked(list.FindFile(@"D:\M\b.mp4")!, false);
        list.SetChecked(list.FindFile(@"D:\M\Sub\c.mp4")!, false);

        Assert.Equal(1, list.RemoveChecked());
        Assert.Empty(source.Converted);
        Assert.True(list.Contains(source.Path));
    }

    [Fact]
    public void Renaming_the_source_keeps_its_children_and_a_child_can_be_renamed()
    {
        var (list, source) = Sample();
        var child = list.AddConverted(source, @"D:\M\a.mov", 10, MediaKind.Video, "HAP")!;

        var renamed = list.RenameFile(@"D:\M\a.mp4", @"D:\M\z.mp4")!;

        Assert.Same(renamed, child.Source);
        Assert.Equal([child], renamed.Converted);
        Assert.Equal(["D:\\M", "  Sub", "    c.mp4", "  b.mp4", "  z.mp4", "    a.mov"], Names(list));

        var childRenamed = list.RenameFile(@"D:\M\a.mov", @"D:\M\a_final.mov")!;

        Assert.Same(renamed, childRenamed.Source);
        Assert.Equal("HAP", childRenamed.ConversionTag);
        Assert.Equal([childRenamed], renamed.Converted);
        Assert.Equal(["D:\\M", "  Sub", "    c.mp4", "  b.mp4", "  z.mp4", "    a_final.mov"], Names(list));
    }

    [Fact]
    public void A_filter_shows_a_matching_child_under_its_source_and_hides_the_rest()
    {
        var (list, source) = Sample();
        list.AddConverted(source, @"D:\M\a.wav", 10, MediaKind.Audio, "WAV");

        list.Filter = f => f.Kind == MediaKind.Audio;

        Assert.Equal(["D:\\M", "  a.mp4", "    a.wav"], Names(list));
    }

    [Theory]
    [InlineData(ListViewMode.FilesOnly, new[] { "c.mp4", "a.mp4", "  a.mov", "b.mp4" })]
    [InlineData(ListViewMode.FileFolders, new[] { "D:\\M", "  a.mp4", "    a.mov", "  b.mp4", "Sub", "  c.mp4" })]
    public void The_other_views_keep_the_children_under_their_source(ListViewMode view, string[] expected)
    {
        var (list, source) = Sample();
        list.AddConverted(source, @"E:\Out\a.mov", 10, MediaKind.Video, "HAP");
        list.View = view;

        Assert.Equal(expected, Names(list));
        if (view == ListViewMode.FileFolders)
        {
            var row = list.Flatten()[0];
            Assert.Equal(3, list.FilesOf(row).Count);
            Assert.Equal(310, list.Roots[0].DirectBytes);
        }
    }

    [Fact]
    public void A_source_no_longer_listed_adds_nothing()
    {
        var (list, source) = Sample();
        list.Remove([source]);

        Assert.Null(list.AddConverted(source, @"D:\M\a.mov", 10, MediaKind.Video, "HAP"));
        Assert.False(list.Contains(@"D:\M\a.mov"));
    }

    [Fact]
    public void Importing_a_parent_folder_moves_the_children_with_their_source()
    {
        var (list, source) = Sample();
        var child = list.AddConverted(source, @"E:\Out\a.mov", 10, MediaKind.Video, "HAP")!;

        list.Add(@"D:\", [F(@"D:\x.mp4")]);

        Assert.Same(source.Parent, child.Parent);
        Assert.Equal(5, list.Roots[0].FileCount);
        Assert.Contains("      a.mov", Names(list));
    }

    [Theory]
    [InlineData("hap_q", "HAP Q", MediaKind.Video)]
    [InlineData("prores", "ProRes 422 HQ", MediaKind.Video)]
    [InlineData("mp4", "MP4 Standard", MediaKind.Video)]
    [InlineData("mp4_h265", "MP4 H.265 Standard", MediaKind.Video)]
    [InlineData("wav", "WAV", MediaKind.Audio)]
    [InlineData("tiff", "TIFF", MediaKind.Image)]
    public void The_tag_names_the_target_and_its_main_option(string function, string tag, MediaKind kind)
    {
        Assert.Equal(tag, ConversionCatalog.Tag(function, new ConversionOptions()));
        Assert.Equal(kind, ConversionCatalog.OutputKind(function));
    }
}
