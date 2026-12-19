using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>The "By group" view of the list (spec/30): the files without any folder, divided by the groups of Accepted files.</summary>
public class ByGroupViewTests
{
    private static AcceptedGroup Group(string name, string codec) =>
        new(name, true, "#66E04C", new([new AcceptedRule(MediaField.VideoCodec, FilterOperator.Is, codec, "")]));

    private static MediaParseResult Video(string codec) => new(new MediaInfo { Kind = MediaKind.Video, VideoCodec = codec }, null);

    /// <summary>a and b are HAP, c is H.264, d is ProRes, e is still waiting.</summary>
    private static MediaList Sample()
    {
        var list = new MediaList
        {
            View = ListViewMode.ByGroup,
            Groups = AcceptedMatcher.Create([Group("Hap", "HAP"), Group("Avc", "H.264"), Group("Nothing", "AV1")]),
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

    private static List<string> Names(MediaList list) => [.. list.Flatten().Select(r => r.Node.Name)];

    private static GroupNode Section(MediaList list, string name) => list.Flatten().Select(r => r.Node).OfType<GroupNode>().First(n => n.Name == name);

    [Fact]
    public void Files_are_under_their_group_then_No_group_then_Not_decided_and_a_section_without_files_is_left_out()
    {
        var list = Sample();

        Assert.Equal(["Hap", "a.mov", "b.mov", "Avc", "c.mp4", "Rejected", "d.mov", "Not decided", "e.mov"], Names(list));
        Assert.All(list.Flatten().Where(r => r.Node is FileNode), r => Assert.Equal(1, r.Depth));
        Assert.All(list.Flatten().Where(r => r.Node is GroupNode), r => Assert.Equal(0, r.Depth));
        Assert.DoesNotContain(list.Flatten(), r => r.Node is FolderNode);
    }

    [Fact]
    public void A_file_matching_two_groups_shows_once_under_the_first()
    {
        var list = Sample();
        list.Groups = AcceptedMatcher.Create([Group("First", "HAP"), Group("Second", "HAP")]);

        Assert.Equal(["First", "a.mov", "b.mov", "Rejected", "c.mp4", "d.mov", "Not decided", "e.mov"], Names(list));
    }

    [Fact]
    public void Without_an_active_group_the_view_is_the_list_of_files()
    {
        var list = Sample();
        list.Groups = AcceptedMatcher.Empty;

        Assert.Equal(["a.mov", "b.mov", "c.mp4", "d.mov", "e.mov"], Names(list));
        Assert.All(list.Flatten(), r => Assert.Equal(0, r.Depth));
    }

    [Fact]
    public void A_file_analysed_later_moves_to_its_group()
    {
        var list = Sample();
        list.SetProbeResult(@"D:\M\e.mov", Video("HAP"));

        Assert.Equal(["Hap", "a.mov", "b.mov", "e.mov", "Avc", "c.mp4", "Rejected", "d.mov"], Names(list));
    }

    [Fact]
    public void Sections_can_be_closed_and_stay_closed_when_the_groups_change_under_the_same_name()
    {
        var list = Sample();
        MediaList.SetExpanded(Section(list, "Hap"), false);

        Assert.Equal(["Hap", "Avc", "c.mp4", "Rejected", "d.mov", "Not decided", "e.mov"], Names(list));

        list.Groups = AcceptedMatcher.Create([Group("Hap", "HAP")]);
        Assert.Equal(["Hap", "Rejected", "c.mp4", "d.mov", "Not decided", "e.mov"], Names(list));

        list.SetAllExpanded(true);
        Assert.Equal(["Hap", "a.mov", "b.mov", "Rejected", "c.mp4", "d.mov", "Not decided", "e.mov"], Names(list));
    }

    [Fact]
    public void Filters_apply_inside_the_sections_and_the_totals_count_only_what_is_shown()
    {
        var list = Sample();
        list.Filter = f => f.Name != "a.mov";

        Assert.Equal(["Hap", "b.mov", "Avc", "c.mp4", "Rejected", "d.mov", "Not decided", "e.mov"], Names(list));
        Assert.Equal(20, Section(list, "Hap").TotalBytes);
    }

    [Fact]
    public void Files_sort_inside_each_section()
    {
        var list = Sample();
        list.Sort = new ListSort(ListColumn.Size, true);

        Assert.Equal(["Hap", "b.mov", "a.mov", "Avc", "c.mp4", "Rejected", "d.mov", "Not decided", "e.mov"], Names(list));
    }

    [Fact]
    public void The_check_box_of_a_section_acts_on_its_files_shown_and_counts_them()
    {
        var list = Sample();
        list.Filter = f => f.Name != "a.mov";
        var section = Section(list, "Hap");

        list.SetChecked(section, true);

        Assert.Equal(["b.mov"], list.CheckedFiles.Select(f => f.Name));
        Assert.Equal(1, section.CheckedCount);

        list.Filter = null;
        section = Section(list, "Hap");
        Assert.Equal(1, section.CheckedCount);
        Assert.Equal(2, section.Files.Count);
    }

    [Fact]
    public void A_section_stands_for_its_files_in_the_commands_and_removing_it_touches_only_the_list()
    {
        var list = Sample();
        var row = list.Flatten().First(r => r.Node is GroupNode);

        Assert.Equal(["a.mov", "b.mov"], list.FilesOf(row).Select(f => f.Name));

        Assert.Equal(2, list.Remove([row.Node]));
        Assert.Equal(3, list.FileCount);
        Assert.Equal(["Avc", "c.mp4", "Rejected", "d.mov", "Not decided", "e.mov"], Names(list));
    }

    [Fact]
    public void The_tooltip_of_a_section_says_what_it_holds_and_only_the_rules_in_use()
    {
        var unfinished = new AcceptedRule(MediaField.Width, FilterOperator.AtLeast, "", "");
        var group = new AcceptedGroup("Hap", true, "#66E04C", new([new AcceptedRule(MediaField.VideoCodec, FilterOperator.Contains, "HAP", ""), unfinished]));
        var list = Sample();
        list.Groups = AcceptedMatcher.Create([group]);

        var tip = Section(list, "Hap").Tip;

        Assert.Contains("Video codec contains HAP", tip, StringComparison.Ordinal);
        Assert.DoesNotContain("Width", tip, StringComparison.Ordinal);
    }
}
