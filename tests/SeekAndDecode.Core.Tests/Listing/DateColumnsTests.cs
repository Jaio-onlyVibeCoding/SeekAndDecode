using System.Globalization;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>Columns Date modified and Date created (spec/40, decision R2-8).</summary>
public class DateColumnsTests
{
    private static readonly DateTime Modified = new(2026, 11, 15, 13, 30, 12, DateTimeKind.Utc);
    private static readonly DateTime Created = new(2025, 6, 7, 8, 9, 10, DateTimeKind.Utc);

    private static string Local(DateTime utc, string format) => utc.ToLocalTime().ToString(format, CultureInfo.InvariantCulture);

    [Fact]
    public void Both_columns_exist_off_by_default_before_Size_and_are_not_rule_or_media_columns()
    {
        var all = ListColumns.All;
        Assert.Equal(ListColumn.Size, all[^1]);
        Assert.True(all.ToList().IndexOf(ListColumn.DateModified) < all.Count - 1);
        Assert.Equal("Date modified", ListColumns.Title(ListColumn.DateModified));
        Assert.Equal("Date created", ListColumns.Title(ListColumn.DateCreated));
        Assert.False(ListColumns.IsVisibleByDefault(ListColumn.DateModified));
        Assert.False(ListColumns.IsVisibleByDefault(ListColumn.DateCreated));
        Assert.Null(ListColumns.MediaFieldOf(ListColumn.DateModified));
        Assert.Null(ListColumns.MediaFieldOf(ListColumn.DateCreated));
    }

    [Fact]
    public void A_listed_file_shows_its_local_dates_to_the_minute_with_seconds_in_the_tooltip()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\a.mp4", 1, MediaKind.Video, Modified, Created)]);
        var file = list.FindFile(@"D:\M\a.mp4")!;

        var modified = ListColumns.ReadFile(file, ListColumn.DateModified);
        Assert.Equal(Local(Modified, "yyyy-MM-dd HH:mm"), modified.Text);
        Assert.Equal(Local(Modified, "yyyy-MM-dd HH:mm:ss"), modified.Tip);
        Assert.Equal(Local(Created, "yyyy-MM-dd HH:mm"), ListColumns.ReadFile(file, ListColumn.DateCreated).Text);
        Assert.Matches(@"^\d{4}-\d{2}-\d{2} \d{2}:\d{2}$", modified.Text);
    }

    [Fact]
    public void A_file_without_dates_has_empty_cells()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\a.mp4", 1, MediaKind.Video)]);
        var file = list.FindFile(@"D:\M\a.mp4")!;

        Assert.True(ListColumns.ReadFile(file, ListColumn.DateModified).IsEmpty);
        Assert.True(ListColumns.ReadFile(file, ListColumn.DateCreated).IsEmpty);
    }

    [Fact]
    public void Renaming_keeps_the_dates_and_a_new_listing_updates_them_without_losing_known_ones()
    {
        var list = new MediaList();
        list.Add(@"D:\M", [new FoundFile(@"D:\M\a.mp4", 1, MediaKind.Video, Modified, Created)]);
        var renamed = list.RenameFile(@"D:\M\a.mp4", @"D:\M\b.mp4")!;
        Assert.Equal(Modified, renamed.ModifiedUtc);
        Assert.Equal(Created, renamed.CreatedUtc);

        var later = Modified.AddHours(2);
        MediaList.SetDates(renamed, later);
        Assert.Equal(later, renamed.ModifiedUtc);
        Assert.Equal(Created, renamed.CreatedUtc);

        MediaList.SetDates(renamed, default, default);
        Assert.Equal(later, renamed.ModifiedUtc);
    }

    [Theory]
    [InlineData(false, new[] { "old.mp4", "mid.mp4", "new.mp4", "none.mp4" })]
    [InlineData(true, new[] { "new.mp4", "mid.mp4", "old.mp4", "none.mp4" })]
    public void Sorting_by_date_follows_the_time_and_files_without_a_date_go_last(bool descending, string[] expected)
    {
        var list = new MediaList();
        list.Add(@"D:\M",
        [
            new FoundFile(@"D:\M\mid.mp4", 1, MediaKind.Video, Modified),
            new FoundFile(@"D:\M\none.mp4", 1, MediaKind.Video),
            new FoundFile(@"D:\M\new.mp4", 1, MediaKind.Video, Modified.AddMinutes(1)),
            new FoundFile(@"D:\M\old.mp4", 1, MediaKind.Video, Modified.AddYears(-1)),
        ]);
        list.View = ListViewMode.FilesOnly;
        list.Sort = new ListSort(ListColumn.DateModified, descending);

        Assert.Equal(expected, list.Flatten().Where(r => r.Node is FileNode).Select(r => r.Node.Name));
    }
}
