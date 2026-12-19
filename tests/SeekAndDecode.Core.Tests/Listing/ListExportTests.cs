using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>Export selected and Export group of the Export list button (requests 7): the order of the list and what gets written.</summary>
public class ListExportTests
{
    private static AcceptedGroup Group(string name, string codec) =>
        new(name, true, "#66E04C", new([new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, codec, "")]));

    private static MediaParseResult Video(string codec) => new(new MediaInfo { Kind = MediaKind.Video, VideoCodec = codec }, null);

    /// <summary>Sub\a and b are HAP, c is H.264, d is ProRes, e is still waiting.</summary>
    private static MediaList Sample(ListViewMode view = ListViewMode.Tree)
    {
        var list = new MediaList
        {
            View = view,
            Groups = AcceptedMatcher.Create([Group("Hap", "HAP"), Group("Avc", "H.264")]),
        };
        _ = list.Add(@"D:\M", new FoundFile[]
        {
            new(@"D:\M\Sub\a.mov", 10, MediaKind.Video),
            new(@"D:\M\b.mov", 20, MediaKind.Video),
            new(@"D:\M\c.mp4", 40, MediaKind.Video),
            new(@"D:\M\d.mov", 80, MediaKind.Video),
            new(@"D:\M\e.mov", 160, MediaKind.Video),
        });
        list.SetProbeResult(@"D:\M\Sub\a.mov", Video("HAP"));
        list.SetProbeResult(@"D:\M\b.mov", Video("HAP"));
        list.SetProbeResult(@"D:\M\c.mp4", Video("H.264"));
        list.SetProbeResult(@"D:\M\d.mov", Video("ProRes"));
        return list;
    }

    private static List<string> Names(IEnumerable<FileNode> files) => [.. files.Select(f => f.Name)];

    [Fact]
    public void The_order_of_the_list_counts_closed_folders_as_open_and_keeps_them_closed()
    {
        var list = Sample();
        MediaList.SetExpanded(list.Roots[0].Folders[0], false);
        MediaList.SetExpanded(list.Roots[0], false);

        // Folders first, then the files, as the tree draws them
        Assert.Equal(["a.mov", "b.mov", "c.mp4", "d.mov", "e.mov"], Names(list.FilesInListOrder()));
        Assert.False(list.Roots[0].IsExpanded);
        Assert.Single(list.Flatten());
    }

    [Fact]
    public void The_order_of_the_list_follows_the_sort_and_the_filter()
    {
        var list = Sample(ListViewMode.FilesOnly);
        list.Sort = new ListSort(ListColumn.Size, Descending: true);
        list.Filter = f => f.Name != "c.mp4";

        Assert.Equal(["e.mov", "d.mov", "b.mov", "a.mov"], Names(list.FilesInListOrder()));
    }

    [Fact]
    public void Files_by_group_follow_the_groups_and_leave_the_rejected_and_Not_decided_out()
    {
        var list = Sample(ListViewMode.FilesOnly);
        list.Sort = new ListSort(ListColumn.Size, Descending: true);

        var groups = list.FilesByGroupInListOrder();

        Assert.Equal([("Hap", "b.mov"), ("Hap", "a.mov"), ("Avc", "c.mp4")], groups.Select(g => (g.Group, g.File.Name)));
    }

    [Fact]
    public void Files_by_group_are_empty_without_an_active_group()
    {
        var list = Sample();
        list.Groups = AcceptedMatcher.Empty;

        Assert.Empty(list.FilesByGroupInListOrder());
    }

    [Fact]
    public void The_table_has_the_titles_and_the_cells_of_the_list_and_the_group_table_puts_the_group_first()
    {
        var list = Sample();
        var c = list.FindFile(@"D:\M\c.mp4")!;
        ListColumn[] columns = [ListColumn.Size, ListColumn.Name, ListColumn.VideoCodec, ListColumn.Extension];

        var table = ListExport.Table(columns, [c]);
        var grouped = ListExport.GroupTable(columns, [("Avc", c)]);

        Assert.Equal(["Size", "Name", "Video codec", "Extension"], table.Titles);
        Assert.Equal(["40 bytes", "c.mp4", "H.264", "mp4"], Assert.Single(table.Rows));
        Assert.Equal(["Group", "Size", "Name", "Video codec", "Extension"], grouped.Titles);
        Assert.Equal(["Avc", "40 bytes", "c.mp4", "H.264", "mp4"], Assert.Single(grouped.Rows));
    }

    [Fact]
    public void The_text_has_one_line_per_file_with_the_cells_divided_and_no_line_break_inside()
    {
        var table = new ListTable(["Name", "Frame rate"], [["two\nlines.mov", "25"], ["b.mov", ""]]);

        Assert.Equal("Name // Frame rate\r\ntwo lines.mov // 25\r\nb.mov // \r\n".ReplaceLineEndings(), ListExport.ToText(table));
    }

    [Fact]
    public void The_csv_quotes_where_needed_guards_formulas_and_leaves_a_lone_dash()
    {
        var table = new ListTable(["Name", "Codec", "Note"], [["=cmd.mov", "-", "a;b"], ["say \"hi\".mov", "-5", ""]]);

        var csv = ListExport.ToCsv(table, ";");

        Assert.Equal("Name;Codec;Note\r\n'=cmd.mov;-;\"a;b\"\r\n\"say \"\"hi\"\".mov\";'-5;\r\n", csv);
    }
}
