using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Listing;

/// <summary>Column order and lock of the file list (decision M5-12).</summary>
public class ColumnArrangementTests
{
    private static ColumnSetting[] Columns(params (ListColumn Column, bool Visible)[] columns) =>
        [.. columns.Select(c => new ColumnSetting(c.Column, c.Visible, 100))];

    private static readonly ColumnSetting[] Sample = Columns(
        (ListColumn.Name, true), (ListColumn.Extension, true), (ListColumn.Type, false), (ListColumn.VideoCodec, true), (ListColumn.Size, true));

    private static ListColumn[] Order(IEnumerable<ColumnSetting> columns) => [.. columns.Select(c => c.Column)];

    [Fact]
    public void A_column_moves_before_the_shown_column_at_the_index()
    {
        var moved = ColumnArrangement.Move(Sample, ListColumn.Size, 1);
        Assert.Equal([ListColumn.Name, ListColumn.Size, ListColumn.Extension, ListColumn.Type, ListColumn.VideoCodec], Order(moved));

        // The hidden Type keeps its place after Extension
        var toEnd = ColumnArrangement.Move(Sample, ListColumn.Name, 4);
        Assert.Equal([ListColumn.Extension, ListColumn.Type, ListColumn.VideoCodec, ListColumn.Size, ListColumn.Name], Order(toEnd));

        var codecFirst = ColumnArrangement.Move(Sample, ListColumn.VideoCodec, 0);
        Assert.Equal([ListColumn.VideoCodec, ListColumn.Name, ListColumn.Extension, ListColumn.Type, ListColumn.Size], Order(codecFirst));
    }

    [Theory]
    [InlineData(ListColumn.Extension, 1)] // its own place
    [InlineData(ListColumn.Extension, 2)] // just after itself: the same place
    [InlineData(ListColumn.Type, 0)] // hidden
    public void A_move_to_the_same_place_or_of_a_hidden_column_changes_nothing(ListColumn column, int index) =>
        Assert.Equal(Order(Sample), Order(ColumnArrangement.Move(Sample, column, index)));

    [Fact]
    public void An_index_out_of_range_is_clamped()
    {
        Assert.Equal(ListColumn.Name, ColumnArrangement.Move(Sample, ListColumn.Name, 99)[^1].Column);
        Assert.Equal(ListColumn.Size, ColumnArrangement.Move(Sample, ListColumn.Size, -5)[0].Column);
    }

    [Fact]
    public void Moving_another_column_keeps_the_lock_on_its_column()
    {
        ListColumn[] before = [ListColumn.Name, ListColumn.Extension, ListColumn.VideoCodec, ListColumn.Size];
        ListColumn[] after = [ListColumn.Size, ListColumn.Name, ListColumn.Extension, ListColumn.VideoCodec];

        // Size dropped at the left of the line joins the locked area: the lock is still "up to Extension"
        Assert.Equal(ListColumn.Extension, ColumnArrangement.LockAfterMove(before, after, ListColumn.Extension, ListColumn.Size));
        Assert.Equal(3, ColumnArrangement.LockedCount(after, ListColumn.Extension));
        Assert.Null(ColumnArrangement.LockAfterMove(before, after, null, ListColumn.Size));
    }

    [Fact]
    public void Moving_the_locked_column_leaves_the_line_after_the_same_number_of_columns()
    {
        ListColumn[] before = [ListColumn.Name, ListColumn.Extension, ListColumn.VideoCodec, ListColumn.Size];

        // Extension (locked, 2 columns) goes to the end: VideoCodec is now the second column and takes the lock
        ListColumn[] toEnd = [ListColumn.Name, ListColumn.VideoCodec, ListColumn.Size, ListColumn.Extension];
        Assert.Equal(ListColumn.VideoCodec, ColumnArrangement.LockAfterMove(before, toEnd, ListColumn.Extension, ListColumn.Extension));

        // Extension goes first: Name is now the second column
        ListColumn[] toStart = [ListColumn.Extension, ListColumn.Name, ListColumn.VideoCodec, ListColumn.Size];
        Assert.Equal(ListColumn.Name, ColumnArrangement.LockAfterMove(before, toStart, ListColumn.Extension, ListColumn.Extension));
    }

    [Fact]
    public void Hiding_the_locked_column_passes_the_lock_to_its_left()
    {
        ListColumn[] visible = [ListColumn.Name, ListColumn.Extension, ListColumn.VideoCodec];
        Assert.Equal(ListColumn.Extension, ColumnArrangement.LockAfterHide(visible, ListColumn.VideoCodec, ListColumn.VideoCodec));
        Assert.Null(ColumnArrangement.LockAfterHide(visible, ListColumn.Name, ListColumn.Name));
        Assert.Equal(ListColumn.VideoCodec, ColumnArrangement.LockAfterHide(visible, ListColumn.Extension, ListColumn.VideoCodec));
    }

    [Fact]
    public void A_saved_lock_counts_only_on_a_shown_column()
    {
        Assert.Equal(ListColumn.Extension, ColumnArrangement.NormalizeLock(Sample, ListColumn.Extension));
        Assert.Null(ColumnArrangement.NormalizeLock(Sample, ListColumn.Type));
        Assert.Null(ColumnArrangement.NormalizeLock(Sample, (ListColumn)999));
        Assert.Equal(0, ColumnArrangement.LockedCount([ListColumn.Name], null));
    }

    [Fact]
    public void The_saved_order_and_lock_survive_the_settings_file()
    {
        var columns = ColumnArrangement.Move(ListColumns.Defaults, ListColumn.Size, 0);
        var settings = new AppSettings { Ui = new UiSettings { Columns = columns, LockedColumn = ListColumn.Name } };
        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!;
        Assert.Equal(ListColumn.Size, decoded.Ui.Columns[0].Column);
        Assert.Equal(ListColumn.Name, decoded.Ui.LockedColumn);

        // A lock on a hidden column is dropped
        var hidden = settings with { Ui = settings.Ui with { LockedColumn = ListColumn.AlphaChannel } };
        Assert.Null(SettingsCodec.Normalize(hidden).Ui.LockedColumn);
    }

    private static readonly ListColumn[] Shown = [ListColumn.Name, ListColumn.Extension, ListColumn.Size, ListColumn.VideoCodec, ListColumn.Resolution];

    [Fact]
    public void Lock_right_counts_its_column_and_the_ones_at_its_right()
    {
        Assert.Equal(2, ColumnArrangement.LockedRightCount(Shown, ListColumn.VideoCodec));
        Assert.Equal(1, ColumnArrangement.LockedRightCount(Shown, ListColumn.Resolution));
        Assert.Equal(0, ColumnArrangement.LockedRightCount(Shown, null));
        Assert.Equal(0, ColumnArrangement.LockedRightCount(Shown, ListColumn.AlphaChannel));
    }

    [Fact]
    public void Hiding_the_right_locked_column_passes_the_lock_to_its_right_and_the_last_one_drops_it()
    {
        Assert.Equal(ListColumn.Resolution, ColumnArrangement.LockRightAfterHide(Shown, ListColumn.VideoCodec, ListColumn.VideoCodec));
        Assert.Null(ColumnArrangement.LockRightAfterHide(Shown, ListColumn.Resolution, ListColumn.Resolution));
        Assert.Equal(ListColumn.VideoCodec, ColumnArrangement.LockRightAfterHide(Shown, ListColumn.Size, ListColumn.VideoCodec));
    }

    [Fact]
    public void Moving_the_right_locked_column_keeps_the_same_number_of_locked_columns_from_the_right()
    {
        ListColumn[] after = [ListColumn.VideoCodec, ListColumn.Name, ListColumn.Extension, ListColumn.Size, ListColumn.Resolution];
        Assert.Equal(ListColumn.Size, ColumnArrangement.LockRightAfterMove(Shown, after, ListColumn.VideoCodec, ListColumn.VideoCodec));

        // Another column keeps the lock where it is
        Assert.Equal(ListColumn.VideoCodec, ColumnArrangement.LockRightAfterMove(Shown, after, ListColumn.VideoCodec, ListColumn.Name));
    }

    [Fact]
    public void The_two_locks_never_share_a_column_and_the_one_chosen_last_stays()
    {
        Assert.Equal((ListColumn.Extension, ListColumn.VideoCodec), ColumnArrangement.SeparateLocks(Shown, ListColumn.Extension, ListColumn.VideoCodec, leftWins: true));
        Assert.Equal((ListColumn.VideoCodec, (ListColumn?)null), ColumnArrangement.SeparateLocks(Shown, ListColumn.VideoCodec, ListColumn.Size, leftWins: true));
        Assert.Equal(((ListColumn?)null, ListColumn.Size), ColumnArrangement.SeparateLocks(Shown, ListColumn.VideoCodec, ListColumn.Size, leftWins: false));
    }

    [Fact]
    public void A_saved_right_lock_on_a_hidden_column_is_dropped()
    {
        var columns = ListColumns.Defaults;
        var shown = columns.First(c => c.Visible && c.Column != ListColumn.Name).Column;
        var hiddenColumn = columns.First(c => !c.Visible).Column;
        var settings = new AppSettings { Ui = new UiSettings { Columns = columns, LockedRightColumn = shown } };
        Assert.Equal(shown, SettingsCodec.Normalize(settings).Ui.LockedRightColumn);
        Assert.Null(SettingsCodec.Normalize(settings with { Ui = settings.Ui with { LockedRightColumn = hiddenColumn } }).Ui.LockedRightColumn);
    }

    [Fact]
    public void A_drag_that_brings_one_lock_into_the_other_stops_it_before_the_other_block_and_drops_none()
    {
        // Review of R5-2: Lock Left on Size (3 columns), Lock Right on VideoCodec (2 columns); Size dragged to the end keeps 3 at the left
        ListColumn[] after = [ListColumn.Name, ListColumn.Extension, ListColumn.VideoCodec, ListColumn.Resolution, ListColumn.Size];
        var left = ColumnArrangement.LockAfterMove(Shown, after, ListColumn.Size, ListColumn.Size);
        Assert.Equal(ListColumn.VideoCodec, left);
        Assert.Equal((ListColumn.Extension, ListColumn.VideoCodec), ColumnArrangement.KeepLocksApart(after, left, ListColumn.VideoCodec, ListColumn.Size));

        // The right lock dragged into the left block stops after it
        Assert.Equal((ListColumn.Size, ListColumn.VideoCodec), ColumnArrangement.KeepLocksApart(Shown, ListColumn.Size, ListColumn.Extension, ListColumn.Extension));

        // Apart already: nothing changes
        Assert.Equal((ListColumn.Name, ListColumn.Resolution), ColumnArrangement.KeepLocksApart(Shown, ListColumn.Name, ListColumn.Resolution, ListColumn.Size));
    }

    [Fact]
    public void Lock_right_moves_the_column_to_the_far_right_and_a_second_one_joins_at_the_right_of_the_locked_ones()
    {
        // Requests 6: unlike Lock Left, Lock Right first moves the column to the far right
        var (columns, left, right) = ColumnArrangement.LockRightMoving(Sample, null, null, ListColumn.Extension);
        Assert.Equal([ListColumn.Name, ListColumn.Type, ListColumn.VideoCodec, ListColumn.Size, ListColumn.Extension], Order(columns));
        Assert.Null(left);
        Assert.Equal(ListColumn.Extension, right);

        var (two, _, twoRight) = ColumnArrangement.LockRightMoving(columns, null, right, ListColumn.Name);
        Assert.Equal([ListColumn.Type, ListColumn.VideoCodec, ListColumn.Size, ListColumn.Extension, ListColumn.Name], Order(two));
        Assert.Equal(ListColumn.Extension, twoRight);
        Assert.Equal(2, ColumnArrangement.LockedRightCount([.. two.Where(c => c.Visible).Select(c => c.Column)], twoRight));

        // Already locked at the right, hidden or unknown: nothing changes
        Assert.Equal(Order(two), Order(ColumnArrangement.LockRightMoving(two, null, twoRight, ListColumn.Name).Columns));
        Assert.Equal(Order(Sample), Order(ColumnArrangement.LockRightMoving(Sample, null, null, ListColumn.Type).Columns));
        Assert.Null(ColumnArrangement.LockRightMoving(Sample, null, null, ListColumn.Type).Right);
    }

    [Fact]
    public void Lock_right_on_a_column_of_the_left_lock_takes_it_out_of_the_left_lock()
    {
        // The left lock was up to VideoCodec: it passes to Extension, the column at its left
        var (columns, left, right) = ColumnArrangement.LockRightMoving(Sample, ListColumn.VideoCodec, null, ListColumn.VideoCodec);
        Assert.Equal([ListColumn.Name, ListColumn.Extension, ListColumn.Type, ListColumn.Size, ListColumn.VideoCodec], Order(columns));
        Assert.Equal(ListColumn.Extension, left);
        Assert.Equal(ListColumn.VideoCodec, right);

        // A column inside the left lock: the lock keeps its last column and one column fewer
        var (_, inside, _) = ColumnArrangement.LockRightMoving(Sample, ListColumn.VideoCodec, null, ListColumn.Extension);
        Assert.Equal(ListColumn.VideoCodec, inside);
    }
}
