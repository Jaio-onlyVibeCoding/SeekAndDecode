using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.App.Views;

/// <summary>
/// Titles of the columns with a drag handle at the right edge of each (spec/40). The widths are shared with the rows. A title dragged sideways
/// moves its column; the locked titles stay in place while the list scrolls, over their own opaque background (decision M5-12).
/// </summary>
public sealed class ColumnHeaderPanel : Panel
{
    public static readonly StyledProperty<ColumnsLayout?> LayoutProperty =
        AvaloniaProperty.Register<ColumnHeaderPanel, ColumnsLayout?>(nameof(Layout));

    public static readonly StyledProperty<ListSort?> SortProperty =
        AvaloniaProperty.Register<ColumnHeaderPanel, ListSort?>(nameof(Sort));

    public static readonly StyledProperty<ITransform?> LockShiftProperty =
        AvaloniaProperty.Register<ColumnHeaderPanel, ITransform?>(nameof(LockShift));

    public static readonly StyledProperty<ITransform?> LockRightShiftProperty =
        AvaloniaProperty.Register<ColumnHeaderPanel, ITransform?>(nameof(LockRightShift));

    public static readonly StyledProperty<IBrush?> LockedBackgroundProperty =
        AvaloniaProperty.Register<ColumnHeaderPanel, IBrush?>(nameof(LockedBackground));

    public static readonly StyledProperty<IBrush?> DropMarkerBrushProperty =
        AvaloniaProperty.Register<ColumnHeaderPanel, IBrush?>(nameof(DropMarkerBrush));

    private const double GripWidth = 7;

    /// <summary>A press moves this far before it becomes a drag of the column.</summary>
    private const double DragThreshold = 5;

    private ColumnsLayout? _subscribed;

    /// <summary>Where the dragged column would go: a thin line between two titles.</summary>
    private readonly Border _dropMarker = new() { Width = 2, IsVisible = false, IsHitTestVisible = false, ZIndex = 3 };
    private ListColumn? _pressedColumn;
    private Point _pressedAt;
    private bool _dragging;
    private bool _dragJustEnded;
    private int _dropIndex = -1;

    /// <summary>The shared transform that keeps the locked titles in place (the rows use the same).</summary>
    public ITransform? LockShift
    {
        get => GetValue(LockShiftProperty);
        set => SetValue(LockShiftProperty, value);
    }

    /// <summary>The shared transform of the titles locked at the right (decision R5-2; the rows use the same).</summary>
    public ITransform? LockRightShift
    {
        get => GetValue(LockRightShiftProperty);
        set => SetValue(LockRightShiftProperty, value);
    }

    /// <summary>The opaque background of the locked titles, as the others pass under them.</summary>
    public IBrush? LockedBackground
    {
        get => GetValue(LockedBackgroundProperty);
        set => SetValue(LockedBackgroundProperty, value);
    }

    /// <summary>The colour of the line that shows where a dragged column would go.</summary>
    public IBrush? DropMarkerBrush
    {
        get => GetValue(DropMarkerBrushProperty);
        set => SetValue(DropMarkerBrushProperty, value);
    }

    /// <summary>A title was dragged: the column goes before the shown column at this index (the count of shown columns: at the end).</summary>
    public event EventHandler<(ListColumn Column, int VisibleIndex)>? ColumnMoved;

    /// <summary>Where a dragged title would land now (-1: no drag); tests read it.</summary>
    public int DropIndex => _dropIndex;

    /// <summary>A click on a title (not on its drag handle).</summary>
    public event EventHandler<ListColumn>? ColumnClicked;

    /// <summary>The order in use: its title shows an arrow.</summary>
    public ListSort? Sort
    {
        get => GetValue(SortProperty);
        set => SetValue(SortProperty, value);
    }

    /// <summary>Raised when a drag ends: the widths are saved then, not on every pixel.</summary>
    public event EventHandler? WidthsCommitted;

    /// <summary>A double click on the handle of a column: its width follows the longest of its files.</summary>
    public event EventHandler<ListColumn>? ColumnFitRequested;

    public ColumnsLayout? Layout
    {
        get => GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LayoutProperty)
        {
            if (_subscribed is not null)
            {
                _subscribed.Changed -= OnLayoutChanged;
            }

            _subscribed = Layout;
            if (_subscribed is not null)
            {
                _subscribed.Changed += OnLayoutChanged;
            }

            Rebuild();
        }
        else if (change.Property == LockShiftProperty || change.Property == LockRightShiftProperty || change.Property == LockedBackgroundProperty)
        {
            ApplyLayers();
        }
        else if (change.Property == DropMarkerBrushProperty)
        {
            _dropMarker.Background = DropMarkerBrush;
        }
        else if (change.Property == SortProperty)
        {
            // In place: a second quick click must land on the same control to count as a double tap
            var columns = Layout?.Visible ?? [];
            for (var i = 0; i < columns.Count && (i * 2) < Children.Count; i++)
            {
                if (Children[i * 2] is TextBlock title)
                {
                    var (text, tip) = TitleOf(columns[i].Column);
                    title.Text = text;
                    ToolTip.SetTip(title, tip);
                }
            }
        }
    }

    /// <summary>The title with the arrow of the order in use, and what the next click does.</summary>
    private (string Text, string Tip) TitleOf(ListColumn column)
    {
        var title = ListColumns.Title(column);
        return Sort?.Column != column
            ? (title, $"{title}. Click to sort, lowest first")
            : Sort.Descending
                ? (title + " ↓", $"{title}: highest first. Click to go back to the original order")
                : (title + " ↑", $"{title}: lowest first. Click for highest first");
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var columns = Layout?.Visible ?? [];
        for (var i = 0; i < columns.Count; i++)
        {
            Children[i * 2].Measure(new Size(columns[i].Width, availableSize.Height));
            Children[(i * 2) + 1].Measure(new Size(GripWidth, availableSize.Height));
        }

        _dropMarker.Measure(availableSize);
        return new Size(Layout?.TotalWidth ?? 0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var columns = Layout?.Visible ?? [];
        var x = 0d;
        for (var i = 0; i < columns.Count; i++)
        {
            Children[i * 2].Arrange(new Rect(x, 0, columns[i].Width, finalSize.Height));
            x += columns[i].Width;
            Children[(i * 2) + 1].Arrange(new Rect(x - GripWidth, 0, GripWidth, finalSize.Height));
        }

        _dropMarker.Arrange(_dropIndex >= 0 ? new Rect(Math.Max(0, BoundaryPosition(_dropIndex) - 1), 0, 2, finalSize.Height) : default);
        return finalSize;
    }

    private void OnLayoutChanged(object? sender, EventArgs e)
    {
        // A width change keeps the same children, so the handle being dragged is not replaced under the pointer
        var columns = Layout?.Visible ?? [];
        if (Children.Count == (columns.Count * 2) + 1 && columns.Select((c, i) => Children[(i * 2) + 1].Tag is ListColumn tag && tag == c.Column).All(same => same))
        {
            ApplyLayers();
            InvalidateMeasure();
        }
        else
        {
            Rebuild();
        }
    }

    private void Rebuild()
    {
        Children.Clear();
        foreach (var column in Layout?.Visible ?? [])
        {
            var (text, tip) = TitleOf(column.Column);
            var title = new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                TextTrimming = TextTrimming.CharacterEllipsis,
                TextAlignment = ListColumns.IsRightAligned(column.Column) ? TextAlignment.Right : TextAlignment.Left,
                Padding = new Thickness(column.Column == ListColumn.Name ? 4 : 8, 0, 8, 0),
                // The whole cell takes the click, not only the letters
                Background = Brushes.Transparent,
                Cursor = new Cursor(StandardCursorType.Hand),
                [ToolTip.TipProperty] = tip,
                Tag = column.Column,
            };
            var clicked = column.Column;
            title.Tapped += (_, _) => OnTitleClicked(clicked);

            // Two quick clicks are a double tap: the second one still moves on to the next order
            title.DoubleTapped += (_, _) => OnTitleClicked(clicked);
            title.PointerPressed += (_, e) => OnTitlePressed(clicked, e);
            title.PointerMoved += OnTitleMoved;
            title.PointerReleased += OnTitleReleased;
            title.PointerCaptureLost += (_, _) => EndDrag(null);
            Children.Add(title);
            Children.Add(CreateGrip(column.Column));
        }

        Children.Add(_dropMarker);
        ApplyLayers();
        InvalidateMeasure();
    }

    // ---------- Locked titles (decisions M5-12, R5-2) ----------

    private double LockOffset => (LockShift as TranslateTransform)?.X ?? 0;

    private double LockRightOffset => (LockRightShift as TranslateTransform)?.X ?? 0;

    private int LockedLeft => Layout?.LockedCount ?? 0;

    /// <summary>The index of the first title locked at the right; the count of titles without that lock.</summary>
    private int RightStart => (Layout?.Visible.Count ?? 0) - (Layout?.LockedRightCount ?? 0);

    /// <summary>The title at this index is locked at the right (a title in both locks, on a narrow list, keeps the left one).</summary>
    private bool IsRightLocked(int index) => index >= LockedLeft && index >= RightStart && (Layout?.LockedRightCount ?? 0) > 0;

    /// <summary>The locked titles and their handles follow the shared transforms over an opaque background; the others scroll under them.</summary>
    private void ApplyLayers()
    {
        var locked = LockedLeft;
        for (var i = 0; (i * 2) + 1 < Children.Count && Children[i * 2] is TextBlock title; i++)
        {
            var isLeft = i < locked;
            var isRight = !isLeft && IsRightLocked(i);
            foreach (var part in new[] { Children[i * 2], Children[(i * 2) + 1] })
            {
                part.ZIndex = isLeft || isRight ? 2 : 0;
                if (isLeft || isRight)
                {
                    part.RenderTransform = isRight ? LockRightShift : LockShift;
                }
                else
                {
                    part.ClearValue(RenderTransformProperty);
                }
            }

            title.Background = (isLeft || isRight) && LockedBackground is { } brush ? brush : Brushes.Transparent;
        }
    }

    /// <summary>
    /// Where the line before the shown column at <paramref name="index"/> is drawn, in this panel's coordinates: locked boundaries move with
    /// their lock transform; the right edge of the left locked area counts as locked, and so does the left edge of the right one.
    /// </summary>
    private double BoundaryPosition(int index)
    {
        var columns = Layout?.Visible ?? [];
        var x = columns.Take(index).Sum(c => c.Width);
        var locked = LockedLeft;
        if (locked > 0 && index <= locked)
        {
            return x + LockOffset;
        }

        return (Layout?.LockedRightCount ?? 0) > 0 && index >= RightStart ? x + LockRightOffset : x;
    }

    /// <summary>The boundaries that can be seen (not under the locked titles) and where they are.</summary>
    private List<(int Index, double X)> VisibleBoundaries()
    {
        var count = Layout?.Visible.Count ?? 0;
        var locked = LockedLeft;
        var lockedEdge = locked > 0 ? BoundaryPosition(locked) : double.NegativeInfinity;
        var hasRight = (Layout?.LockedRightCount ?? 0) > 0;
        var rightEdge = hasRight ? BoundaryPosition(RightStart) : double.PositiveInfinity;
        var result = new List<(int, double)>();
        for (var i = 0; i <= count; i++)
        {
            var x = BoundaryPosition(i);
            if ((i <= locked || x > lockedEdge) && (!hasRight || i >= RightStart || x < rightEdge))
            {
                result.Add((i, x));
            }
        }

        return result;
    }

    /// <summary>Where a title dropped at this point of the panel would go: before the shown column with the nearest boundary.</summary>
    public int DropIndexAt(Point point)
    {
        var boundaries = VisibleBoundaries();
        return boundaries.Count == 0 ? -1 : boundaries.MinBy(b => Math.Abs(b.X - point.X)).Index;
    }

    /// <summary>The column whose title is drawn at this point of the panel (right click > Lock Left / Lock Right); null after the last title.</summary>
    public ListColumn? ColumnAt(Point point)
    {
        var columns = Layout?.Visible ?? [];
        var locked = LockedLeft;
        if (locked > 0 && point.X < BoundaryPosition(locked))
        {
            return ColumnFrom(columns, 0, locked, LockOffset, point.X);
        }

        if ((Layout?.LockedRightCount ?? 0) > 0 && point.X >= BoundaryPosition(Math.Max(RightStart, locked)))
        {
            var first = Math.Max(RightStart, locked);
            return ColumnFrom(columns, first, columns.Count, columns.Take(first).Sum(c => c.Width) + LockRightOffset, point.X);
        }

        return ColumnFrom(columns, 0, columns.Count, 0, point.X);
    }

    /// <summary>The column among <paramref name="from"/>..<paramref name="to"/> (excluded) drawn at <paramref name="x"/>, the first starting at <paramref name="start"/>.</summary>
    private static ListColumn? ColumnFrom(IReadOnlyList<ColumnSetting> columns, int from, int to, double start, double x)
    {
        for (var i = from; i < to; i++)
        {
            if (x >= start && x < start + columns[i].Width)
            {
                return columns[i].Column;
            }

            start += columns[i].Width;
        }

        return null;
    }

    // ---------- Drag a title to move its column (decision M5-12) ----------

    private void OnTitleClicked(ListColumn column)
    {
        // The release of a drag is no click
        if (_dragJustEnded)
        {
            _dragJustEnded = false;
            return;
        }

        ColumnClicked?.Invoke(this, column);
    }

    private void OnTitlePressed(ListColumn column, PointerPressedEventArgs e)
    {
        _dragJustEnded = false;
        if (e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            _pressedColumn = column;
            _pressedAt = e.GetPosition(this);
        }
    }

    private void OnTitleMoved(object? sender, PointerEventArgs e)
    {
        if (_pressedColumn is null || !e.GetCurrentPoint(this).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var point = e.GetPosition(this);
        if (!_dragging && Math.Abs(point.X - _pressedAt.X) < DragThreshold)
        {
            return;
        }

        if (!_dragging)
        {
            _dragging = true;
            e.Pointer.Capture(sender as IInputElement);
            Cursor = new Cursor(StandardCursorType.DragMove);
        }

        _dropIndex = DropIndexAt(point);
        _dropMarker.IsVisible = _dropIndex >= 0;
        InvalidateArrange();
    }

    private void OnTitleReleased(object? sender, PointerReleasedEventArgs e)
    {
        (ListColumn, int)? drop = _dragging && _pressedColumn is { } column && _dropIndex >= 0 ? (column, _dropIndex) : null;
        if (_dragging)
        {
            _dragJustEnded = true;
            e.Handled = true;
        }

        EndDrag(drop);
        e.Pointer.Capture(null);
    }

    /// <summary>The end of a press: moves the column when it was dragged somewhere, and clears the drag state.</summary>
    private void EndDrag((ListColumn Column, int Index)? drop)
    {
        _pressedColumn = null;
        _dragging = false;
        _dropIndex = -1;
        _dropMarker.IsVisible = false;
        ClearValue(CursorProperty);
        if (drop is { } d)
        {
            ColumnMoved?.Invoke(this, (d.Column, d.Index));
        }
    }

    private Thumb CreateGrip(ListColumn column)
    {
        var grip = new Thumb
        {
            Tag = column,
            Cursor = new Cursor(StandardCursorType.SizeWestEast),
            Background = Brushes.Transparent,
            Template = new FuncControlTemplate<Thumb>((_, _) => new Border
            {
                Background = Brushes.Transparent,
                Child = new Border
                {
                    Width = 1,
                    Margin = new Thickness(0, 7),
                    HorizontalAlignment = HorizontalAlignment.Right,
                    [!Border.BackgroundProperty] = new Avalonia.Data.Binding { Source = this, Path = nameof(GripBrush) },
                },
            }),
        };
        ToolTip.SetTip(grip, $"Drag to change the width of {ListColumns.Title(column)}. Double click to fit its longest file");
        Avalonia.Automation.AutomationProperties.SetName(grip, "Width of " + ListColumns.Title(column));
        grip.DragDelta += (_, e) =>
        {
            if (Layout is { } layout)
            {
                layout.SetWidth(column, layout.Visible.First(c => c.Column == column).Width + e.Vector.X);
            }
        };
        grip.DragCompleted += (_, _) => WidthsCommitted?.Invoke(this, EventArgs.Empty);
        grip.DoubleTapped += (_, e) =>
        {
            e.Handled = true;
            ColumnFitRequested?.Invoke(this, column);
        };
        return grip;
    }

    /// <summary>Colour of the thin line that marks each drag handle.</summary>
    public static IBrush GripBrush => new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF));
}
