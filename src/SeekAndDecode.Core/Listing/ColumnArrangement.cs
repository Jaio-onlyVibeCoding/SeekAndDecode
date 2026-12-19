using SeekAndDecode.Core.Collections;

namespace SeekAndDecode.Core.Listing;

/// <summary>
/// The order of the columns and the lock of the file list (decision M5-12). Pure. The check box column is not one of them: it never moves and
/// is always locked. The lock is "up to" one column: that column and every column shown at its left do not scroll sideways.
/// </summary>
public static class ColumnArrangement
{
    /// <summary>
    /// Moves a shown column so that it stands before the shown column at <paramref name="visibleIndex"/> (the count of shown columns: after the
    /// last one). Hidden columns keep their place among the others. A hidden or unknown column, or a move to where it already is, changes nothing.
    /// </summary>
    public static EquatableArray<ColumnSetting> Move(IReadOnlyList<ColumnSetting> columns, ListColumn column, int visibleIndex)
    {
        ArgumentNullException.ThrowIfNull(columns);
        var visible = columns.Where(c => c.Visible).Select(c => c.Column).ToList();
        var from = visible.IndexOf(column);
        visibleIndex = Math.Clamp(visibleIndex, 0, visible.Count);
        if (from < 0 || visibleIndex == from || visibleIndex == from + 1)
        {
            return new EquatableArray<ColumnSetting>(columns);
        }

        var result = columns.ToList();
        var moving = result.First(c => c.Column == column);
        result.Remove(moving);
        if (visibleIndex < visible.Count)
        {
            var anchor = visible[visibleIndex];
            result.Insert(result.FindIndex(c => c.Column == anchor), moving);
        }
        else
        {
            result.Insert(result.FindLastIndex(c => c.Visible) + 1, moving);
        }

        return new EquatableArray<ColumnSetting>(result);
    }

    /// <summary>
    /// The lock after a move (user, decision M5-12): another column keeps the lock where it is ("up to" the same column), so a column dropped at
    /// the left of the line joins the locked ones; moving the locked column itself leaves the line after the same number of columns.
    /// </summary>
    public static ListColumn? LockAfterMove(IReadOnlyList<ListColumn> visibleBefore, IReadOnlyList<ListColumn> visibleAfter, ListColumn? locked, ListColumn moved)
    {
        ArgumentNullException.ThrowIfNull(visibleBefore);
        ArgumentNullException.ThrowIfNull(visibleAfter);
        if (locked is not { } lockedColumn || lockedColumn != moved || visibleAfter.Count == 0)
        {
            return locked;
        }

        var count = visibleBefore.ToList().IndexOf(lockedColumn) + 1;
        return count <= 0 ? locked : visibleAfter[Math.Min(count, visibleAfter.Count) - 1];
    }

    /// <summary>Hiding the locked column passes the lock to the shown column at its left; with none, only the check boxes stay locked.</summary>
    public static ListColumn? LockAfterHide(IReadOnlyList<ListColumn> visibleBefore, ListColumn hidden, ListColumn? locked)
    {
        ArgumentNullException.ThrowIfNull(visibleBefore);
        if (locked != hidden)
        {
            return locked;
        }

        var index = visibleBefore.ToList().IndexOf(hidden);
        return index > 0 ? visibleBefore[index - 1] : null;
    }

    /// <summary>A saved lock counts only on a known column that is shown.</summary>
    public static ListColumn? NormalizeLock(IReadOnlyList<ColumnSetting> columns, ListColumn? locked)
    {
        ArgumentNullException.ThrowIfNull(columns);
        return locked is { } column && columns.Any(c => c.Column == column && c.Visible) ? locked : null;
    }

    /// <summary>The shown columns that do not scroll: the locked column and the ones at its left (none without a lock).</summary>
    public static int LockedCount(IReadOnlyList<ListColumn> visible, ListColumn? locked)
    {
        ArgumentNullException.ThrowIfNull(visible);
        return locked is { } column ? visible.ToList().IndexOf(column) + 1 : 0;
    }

    // ---------- Lock Right (decision R5-2): the mirror of the lock above, at the right end of the list ----------

    /// <summary>The shown columns locked at the right: the column of Lock Right and the ones at its right (none without that lock).</summary>
    public static int LockedRightCount(IReadOnlyList<ListColumn> visible, ListColumn? lockedRight)
    {
        ArgumentNullException.ThrowIfNull(visible);
        var index = lockedRight is { } column ? visible.ToList().IndexOf(column) : -1;
        return index < 0 ? 0 : visible.Count - index;
    }

    /// <summary>Hiding the column of Lock Right passes the lock to the shown column at its right; with none, the right lock goes.</summary>
    public static ListColumn? LockRightAfterHide(IReadOnlyList<ListColumn> visibleBefore, ListColumn hidden, ListColumn? lockedRight)
    {
        ArgumentNullException.ThrowIfNull(visibleBefore);
        if (lockedRight != hidden)
        {
            return lockedRight;
        }

        var index = visibleBefore.ToList().IndexOf(hidden);
        return index >= 0 && index < visibleBefore.Count - 1 ? visibleBefore[index + 1] : null;
    }

    /// <summary>
    /// Lock Right after a move, mirrored: another column keeps the lock "from" the same column, so a column dropped at the right of the line
    /// joins the locked ones; moving the locked column itself leaves the line before the same number of columns from the right end.
    /// </summary>
    public static ListColumn? LockRightAfterMove(IReadOnlyList<ListColumn> visibleBefore, IReadOnlyList<ListColumn> visibleAfter, ListColumn? lockedRight, ListColumn moved)
    {
        ArgumentNullException.ThrowIfNull(visibleBefore);
        ArgumentNullException.ThrowIfNull(visibleAfter);
        if (lockedRight is not { } column || column != moved || visibleAfter.Count == 0)
        {
            return lockedRight;
        }

        var count = LockedRightCount(visibleBefore, column);
        return count <= 0 ? lockedRight : visibleAfter[Math.Max(0, visibleAfter.Count - count)];
    }

    /// <summary>
    /// After a column move no lock is chosen, so none is dropped (review of R5-2): a lock line that would reach into the other block stops just
    /// before it. Only when no column is left between them does the lock of the moved column go.
    /// </summary>
    public static (ListColumn? Left, ListColumn? Right) KeepLocksApart(IReadOnlyList<ListColumn> visible, ListColumn? left, ListColumn? right, ListColumn moved)
    {
        ArgumentNullException.ThrowIfNull(visible);
        var leftCount = LockedCount(visible, left);
        var rightCount = LockedRightCount(visible, right);
        if (leftCount == 0 || rightCount == 0 || leftCount + rightCount <= visible.Count)
        {
            return (left, right);
        }

        if (moved == right)
        {
            // The right block shrinks to the columns after the left block
            return leftCount < visible.Count ? (left, visible[leftCount]) : (left, null);
        }

        // The left block shrinks to the columns before the right block
        var room = visible.Count - rightCount;
        return room > 0 ? (visible[room - 1], right) : (null, right);
    }

    /// <summary>
    /// The two locks never share a column: when the left one reaches the right one, the lock just chosen stays and the other goes
    /// (<paramref name="leftWins"/>: Lock Left was chosen last).
    /// </summary>
    public static (ListColumn? Left, ListColumn? Right) SeparateLocks(IReadOnlyList<ListColumn> visible, ListColumn? left, ListColumn? right, bool leftWins)
    {
        ArgumentNullException.ThrowIfNull(visible);
        var leftCount = LockedCount(visible, left);
        var rightCount = LockedRightCount(visible, right);
        if (leftCount == 0 || rightCount == 0 || leftCount + rightCount <= visible.Count)
        {
            return (left, right);
        }

        return leftWins ? (left, null) : (null, right);
    }

    /// <summary>
    /// Right click on a title > Lock Right (requests 6): unlike Lock Left, the column moves to the far right and is locked there. With columns
    /// already locked at the right it joins them, at their right. A column already locked at the right changes nothing; a column taken out of
    /// the left lock leaves it (the left lock passes to the column at its left, as when it is hidden).
    /// </summary>
    public static (EquatableArray<ColumnSetting> Columns, ListColumn? Left, ListColumn? Right) LockRightMoving(
        IReadOnlyList<ColumnSetting> columns, ListColumn? left, ListColumn? right, ListColumn target)
    {
        ArgumentNullException.ThrowIfNull(columns);
        var visible = columns.Where(c => c.Visible).Select(c => c.Column).ToList();
        var index = visible.IndexOf(target);
        var rightCount = LockedRightCount(visible, right);
        if (index < 0 || (rightCount > 0 && index >= visible.Count - rightCount))
        {
            return (new(columns), left, right);
        }

        var moved = Move(columns, target, visible.Count);
        return (moved, LockAfterHide(visible, target, left), rightCount > 0 ? right : target);
    }
}
