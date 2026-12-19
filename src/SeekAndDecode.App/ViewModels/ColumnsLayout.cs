using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Which columns the file list shows, in which order, how wide they are and which ones are locked at the left and at the right (spec/40,
/// decisions M5-12, R5-2). One instance per page, shared by the header and every row; <see cref="Changed"/> tells them to lay out again.
/// UI thread only.
/// </summary>
public sealed class ColumnsLayout
{
    /// <summary>
    /// The locked area at the left (decision M5-12): the check box, then room for the expand/collapse-all icon of the header (decision R1-3).
    /// Never moved nor resized; the columns start after it.
    /// </summary>
    public const double CheckWidth = CheckBoxWidth + ExpandAllWidth;

    /// <summary>The check box itself, at the left of the locked area.</summary>
    public const double CheckBoxWidth = 36;

    /// <summary>The expand/collapse-all icon of the header, at the right of the check-all box.</summary>
    public const double ExpandAllWidth = 28;

    private List<ColumnSetting> _all = [];
    private List<ColumnSetting> _visible = [];

    public ColumnsLayout(IEnumerable<ColumnSetting> settings, ListColumn? locked = null, ListColumn? lockedRight = null) => Load(settings, locked, lockedRight);

    public event EventHandler? Changed;

    /// <summary>The columns shown, in order.</summary>
    public IReadOnlyList<ColumnSetting> Visible => _visible;

    /// <summary>The columns shown except Name, in order.</summary>
    public IEnumerable<ColumnSetting> CellColumns => _visible.Where(c => c.Column != ListColumn.Name);

    public double NameWidth => _all.First(c => c.Column == ListColumn.Name).Width;

    /// <summary>Width of all the columns except the check box.</summary>
    public double TotalWidth => _visible.Sum(c => c.Width);

    /// <summary>Lock Left ("Lock here" before R5-2): this column and the ones at its left do not scroll sideways; null = only the check boxes.</summary>
    public ListColumn? Locked { get; private set; }

    /// <summary>How many shown columns are locked at the left.</summary>
    public int LockedCount { get; private set; }

    /// <summary>Width of the columns locked at the left, check box excluded.</summary>
    public double LockedWidth => _visible.Take(LockedCount).Sum(c => c.Width);

    public bool IsLocked(int visibleIndex) => visibleIndex < LockedCount;

    /// <summary>Lock Right (decision R5-2): this column and the ones at its right stay at the right edge of the list; null = none.</summary>
    public ListColumn? LockedRight { get; private set; }

    /// <summary>How many shown columns are locked at the right (the last ones).</summary>
    public int LockedRightCount { get; private set; }

    /// <summary>Width of the columns locked at the right.</summary>
    public double LockedRightWidth => _visible.Skip(_visible.Count - LockedRightCount).Sum(c => c.Width);

    /// <summary>Where the right lock starts, from the first column (check box excluded).</summary>
    public double LockedRightStart => TotalWidth - LockedRightWidth;

    public bool IsLockedRight(int visibleIndex) => LockedRightCount > 0 && visibleIndex >= _visible.Count - LockedRightCount;

    public EquatableArray<ColumnSetting> ToSettings() => new(_all);

    public bool IsVisible(ListColumn column) => _all.Any(c => c.Column == column && c.Visible);

    public void SetVisible(ListColumn column, bool visible)
    {
        var index = _all.FindIndex(c => c.Column == column);
        if (column != ListColumn.Name && index >= 0 && _all[index].Visible != visible)
        {
            var before = VisibleColumns();
            _all[index] = _all[index] with { Visible = visible };
            if (!visible)
            {
                Locked = ColumnArrangement.LockAfterHide(before, column, Locked);
                LockedRight = ColumnArrangement.LockRightAfterHide(before, column, LockedRight);
            }

            Update();
        }
    }

    public void SetWidth(ListColumn column, double width)
    {
        var clamped = Math.Clamp(width, ListColumns.MinWidth, ListColumns.MaxWidth);
        var index = _all.FindIndex(c => c.Column == column);
        if (index >= 0 && Math.Abs(_all[index].Width - clamped) > 0.01)
        {
            _all[index] = _all[index] with { Width = clamped };
            Update();
        }
    }

    /// <summary>A title dragged before the shown column at <paramref name="visibleIndex"/> (the count of shown columns: at the end).</summary>
    public bool Move(ListColumn column, int visibleIndex)
    {
        var before = VisibleColumns();
        var moved = ColumnArrangement.Move(_all, column, visibleIndex);
        if (moved.Select(c => c.Column).SequenceEqual(_all.Select(c => c.Column)))
        {
            return false;
        }

        _all = [.. moved];
        var after = VisibleColumns();
        var left = ColumnArrangement.LockAfterMove(before, after, Locked, column);
        var right = ColumnArrangement.LockRightAfterMove(before, after, LockedRight, column);
        (Locked, LockedRight) = ColumnArrangement.KeepLocksApart(after, left, right, column);
        Update();
        return true;
    }

    /// <summary>Right click on a title > Lock Left; null unlocks the left. A right lock it would reach goes.</summary>
    public void Lock(ListColumn? column)
    {
        var normalized = ColumnArrangement.NormalizeLock(_all, column);
        var (left, right) = ColumnArrangement.SeparateLocks(VisibleColumns(), normalized, LockedRight, leftWins: true);
        SetLocks(left, right);
    }

    /// <summary>
    /// Right click on a title > Lock Right (requests 6): the column moves to the far right, at the right of the columns already locked there,
    /// and is locked; null unlocks the right.
    /// </summary>
    public void LockRight(ListColumn? column)
    {
        if (column is not { } target)
        {
            SetLocks(Locked, null);
            return;
        }

        var (columns, left, right) = ColumnArrangement.LockRightMoving(_all, Locked, LockedRight, target);
        if (columns.SequenceEqual(_all) && left == Locked && right == LockedRight)
        {
            return;
        }

        _all = [.. columns];
        (Locked, LockedRight) = ColumnArrangement.SeparateLocks(VisibleColumns(), left, right, leftWins: false);
        Update();
    }

    /// <summary>Unlock columns > Unlock all: both locks go.</summary>
    public void Unlock() => SetLocks(null, null);

    /// <summary>Unlock columns > Unlock left.</summary>
    public void UnlockLeft() => SetLocks(null, LockedRight);

    /// <summary>Unlock columns > Unlock right.</summary>
    public void UnlockRight() => SetLocks(Locked, null);

    public void Load(IEnumerable<ColumnSetting> settings, ListColumn? locked, ListColumn? lockedRight = null)
    {
        _all = [.. ListColumns.Normalize(settings)];
        (Locked, LockedRight) = ColumnArrangement.SeparateLocks(
            VisibleColumns(), ColumnArrangement.NormalizeLock(_all, locked), ColumnArrangement.NormalizeLock(_all, lockedRight), leftWins: true);
        Update();
    }

    private void SetLocks(ListColumn? left, ListColumn? right)
    {
        if (left != Locked || right != LockedRight)
        {
            Locked = left;
            LockedRight = right;
            Update();
        }
    }

    private List<ListColumn> VisibleColumns() => [.. _all.Where(c => c.Visible).Select(c => c.Column)];

    private void Update()
    {
        _visible = [.. _all.Where(c => c.Visible)];
        var visible = VisibleColumns();
        LockedCount = ColumnArrangement.LockedCount(visible, Locked);
        LockedRightCount = ColumnArrangement.LockedRightCount(visible, LockedRight);
        Changed?.Invoke(this, EventArgs.Empty);
    }
}

/// <summary>What a row shows in one column.</summary>
public readonly record struct RowCell(string Text, string Tip, string? Color);
