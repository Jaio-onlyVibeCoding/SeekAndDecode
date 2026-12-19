using System.ComponentModel;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data;
using Avalonia.Layout;
using Avalonia.Media;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The cells of one row (spec/40): the check box, then the columns in the user's order, Name included (its cell comes from the template).
/// The text cells are built in code rather than with bindings: the set of columns is the user's choice, and a virtualised list reuses these
/// panels for different rows, so one panel only swaps texts. The check box and the locked columns (decision M5-12) take a shared transform
/// that follows the horizontal scrolling, over an opaque backdrop, so the other cells pass under them.
/// </summary>
public sealed class RowCellsPanel : Panel
{
    public static readonly StyledProperty<ColumnsLayout?> LayoutProperty =
        AvaloniaProperty.Register<RowCellsPanel, ColumnsLayout?>(nameof(Layout));

    public static readonly StyledProperty<ITransform?> LockShiftProperty =
        AvaloniaProperty.Register<RowCellsPanel, ITransform?>(nameof(LockShift));

    public static readonly StyledProperty<ITransform?> LockRightShiftProperty =
        AvaloniaProperty.Register<RowCellsPanel, ITransform?>(nameof(LockRightShift));

    public static readonly StyledProperty<Control?> CheckCellProperty =
        AvaloniaProperty.Register<RowCellsPanel, Control?>(nameof(CheckCell));

    public static readonly StyledProperty<Control?> NameCellProperty =
        AvaloniaProperty.Register<RowCellsPanel, Control?>(nameof(NameCell));

    private const int UnlockedLayer = 0;
    private const int BackdropLayer = 1;
    private const int LockedLayer = 2;

    /// <summary>The text cells, in the order of the columns shown (Name excluded). They are the first children.</summary>
    private readonly List<(ListColumn Column, TextBlock Cell)> _cells = [];
    private List<ColumnSetting> _columns = [];
    private int _lockedCount;
    private int _lockedRightCount;
    private readonly Border _backdrop;

    /// <summary>The opaque backdrop of the columns locked at the right (decision R5-2).</summary>
    private readonly Border _rightBackdrop;
    private FileRowViewModel? _row;
    private ColumnsLayout? _subscribedLayout;
    private bool _isAttached;

    public RowCellsPanel()
    {
        // Opaque (styled as Border.rowLocked: the window colour, or the selection), with the row's own colour on top
        _backdrop = new Border { Child = new Border { [!Border.BackgroundProperty] = new Binding(nameof(FileRowViewModel.RowBackground)) } };
        _backdrop.Classes.Add("rowLocked");
        _backdrop.ZIndex = BackdropLayer;
        Children.Add(_backdrop);
        _rightBackdrop = new Border { Child = new Border { [!Border.BackgroundProperty] = new Binding(nameof(FileRowViewModel.RowBackground)) } };
        _rightBackdrop.Classes.Add("rowLocked");
        _rightBackdrop.ZIndex = BackdropLayer;
        Children.Add(_rightBackdrop);
    }

    /// <summary>The page's shared transform that keeps the columns locked at the right just left of the Actions column (decision R5-2).</summary>
    public ITransform? LockRightShift
    {
        get => GetValue(LockRightShiftProperty);
        set => SetValue(LockRightShiftProperty, value);
    }

    public ColumnsLayout? Layout
    {
        get => GetValue(LayoutProperty);
        set => SetValue(LayoutProperty, value);
    }

    /// <summary>The page's shared transform that keeps the locked part in place while the list scrolls sideways.</summary>
    public ITransform? LockShift
    {
        get => GetValue(LockShiftProperty);
        set => SetValue(LockShiftProperty, value);
    }

    /// <summary>The check box of the row: always at the left, always locked.</summary>
    public Control? CheckCell
    {
        get => GetValue(CheckCellProperty);
        set => SetValue(CheckCellProperty, value);
    }

    /// <summary>The Name cell of the row (icons, indent, name), placed where the user put the Name column.</summary>
    public Control? NameCell
    {
        get => GetValue(NameCellProperty);
        set => SetValue(NameCellProperty, value);
    }

    /// <summary>The column of a text cell of this row; null when the control is not one of them.</summary>
    public ListColumn? ColumnOf(Control cell)
    {
        foreach (var (column, text) in _cells)
        {
            if (ReferenceEquals(text, cell))
            {
                return column;
            }
        }

        return null;
    }

    protected override void OnPropertyChanged(AvaloniaPropertyChangedEventArgs change)
    {
        base.OnPropertyChanged(change);
        if (change.Property == LayoutProperty)
        {
            Subscribe();
            Rebuild();
        }
        else if (change.Property == CheckCellProperty || change.Property == NameCellProperty)
        {
            if (change.OldValue is Control old)
            {
                Children.Remove(old);
            }

            if (change.NewValue is Control added)
            {
                Children.Add(added);
            }

            ApplyLayers();
        }
        else if (change.Property == LockShiftProperty || change.Property == LockRightShiftProperty)
        {
            ApplyLayers();
        }
    }

    protected override void OnDataContextChanged(EventArgs e)
    {
        base.OnDataContextChanged(e);
        if (_row is not null)
        {
            _row.PropertyChanged -= OnRowChanged;
        }

        _row = DataContext as FileRowViewModel;
        if (_row is not null && _isAttached)
        {
            _row.PropertyChanged += OnRowChanged;
        }

        UpdateTexts();
    }

    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        _isAttached = true;
        if (_row is not null)
        {
            _row.PropertyChanged += OnRowChanged;
        }

        Subscribe();
        Rebuild();
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnDetachedFromVisualTree(e);
        _isAttached = false;
        if (_row is not null)
        {
            _row.PropertyChanged -= OnRowChanged;
        }

        if (_subscribedLayout is not null)
        {
            _subscribedLayout.Changed -= OnLayoutChanged;
            _subscribedLayout = null;
        }
    }

    /// <summary>The control drawn in each shown column, in order.</summary>
    private IEnumerable<(ColumnSetting Column, Control? Cell)> Placed()
    {
        var next = 0;
        foreach (var column in _columns)
        {
            yield return column.Column == ListColumn.Name ? (column, NameCell) : (column, next < _cells.Count ? _cells[next++].Cell : null);
        }
    }

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = 0d;
        CheckCell?.Measure(new Size(ColumnsLayout.CheckWidth, availableSize.Height));
        height = Math.Max(height, CheckCell?.DesiredSize.Height ?? 0);
        foreach (var (column, cell) in Placed())
        {
            if (cell is not null)
            {
                cell.Measure(new Size(column.Width, availableSize.Height));
                height = Math.Max(height, cell.DesiredSize.Height);
            }
        }

        _backdrop.Measure(availableSize);
        _rightBackdrop.Measure(availableSize);
        return new Size(ColumnsLayout.CheckWidth + _columns.Sum(c => c.Width), height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        CheckCell?.Arrange(new Rect(0, 0, ColumnsLayout.CheckWidth, finalSize.Height));
        var x = ColumnsLayout.CheckWidth;
        var lockedEnd = x;
        var rightStart = double.NaN;
        var index = 0;
        foreach (var (column, cell) in Placed())
        {
            if (index >= _columns.Count - _lockedRightCount && double.IsNaN(rightStart))
            {
                rightStart = x;
            }

            cell?.Arrange(new Rect(x, 0, column.Width, finalSize.Height));
            x += column.Width;
            if (++index <= _lockedCount)
            {
                lockedEnd = x;
            }
        }

        _backdrop.Arrange(new Rect(0, 0, lockedEnd, finalSize.Height));
        _rightBackdrop.IsVisible = _lockedRightCount > 0;
        _rightBackdrop.Arrange(_lockedRightCount > 0 && !double.IsNaN(rightStart) ? new Rect(rightStart, 0, x - rightStart, finalSize.Height) : default);
        return finalSize;
    }

    private void Subscribe()
    {
        if (!_isAttached || ReferenceEquals(_subscribedLayout, Layout))
        {
            return;
        }

        if (_subscribedLayout is not null)
        {
            _subscribedLayout.Changed -= OnLayoutChanged;
        }

        _subscribedLayout = Layout;
        if (_subscribedLayout is not null)
        {
            _subscribedLayout.Changed += OnLayoutChanged;
        }
    }

    private void OnLayoutChanged(object? sender, EventArgs e) => Rebuild();

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FileRowViewModel.CellsVersion))
        {
            UpdateTexts();
        }
    }

    private void Rebuild()
    {
        _columns = Layout is { } layout ? [.. layout.Visible] : [];
        _lockedCount = Layout?.LockedCount ?? 0;
        _lockedRightCount = Layout?.LockedRightCount ?? 0;
        var wanted = _columns.Where(c => c.Column != ListColumn.Name).Select(c => c.Column).ToList();
        while (_cells.Count > wanted.Count)
        {
            Children.Remove(_cells[^1].Cell);
            _cells.RemoveAt(_cells.Count - 1);
        }

        while (_cells.Count < wanted.Count)
        {
            var cell = new TextBlock
            {
                VerticalAlignment = VerticalAlignment.Center,
                // Hit-testable also while empty: a value appearing between two clicks must not change what the second click lands on
                Background = Brushes.Transparent,
                TextTrimming = TextTrimming.CharacterEllipsis,
                Padding = new Thickness(ListColumns.CellPadding, 0),
            };

            // The text cells stay the first children, in the order of the columns
            Children.Insert(_cells.Count, cell);
            _cells.Add((wanted[_cells.Count], cell));
        }

        for (var i = 0; i < wanted.Count; i++)
        {
            _cells[i] = (wanted[i], _cells[i].Cell);
        }

        ApplyLayers();
        UpdateTexts();
        InvalidateMeasure();
    }

    /// <summary>The check box and the locked cells above the backdrop, which is above the cells that scroll.</summary>
    private void ApplyLayers()
    {
        var shift = LockShift;
        SetLayer(CheckCell, locked: true, shift);
        SetLayer(_backdrop, locked: true, shift);
        _backdrop.ZIndex = BackdropLayer;
        SetLayer(_rightBackdrop, locked: true, LockRightShift);
        _rightBackdrop.ZIndex = BackdropLayer;
        var index = 0;
        foreach (var (_, cell) in Placed())
        {
            // A column in both locks (a narrow list) keeps the left one
            var isLeft = index < _lockedCount;
            var isRight = !isLeft && index >= _columns.Count - _lockedRightCount;
            SetLayer(cell, isLeft || isRight, isRight ? LockRightShift : shift);
            index++;
        }
    }

    private static void SetLayer(Control? cell, bool locked, ITransform? shift)
    {
        if (cell is null)
        {
            return;
        }

        cell.ZIndex = locked ? LockedLayer : UnlockedLayer;
        if (locked)
        {
            cell.RenderTransform = shift;
        }
        else
        {
            cell.ClearValue(RenderTransformProperty);
        }
    }

    private void UpdateTexts()
    {
        foreach (var (column, cell) in _cells)
        {
            var value = _row?.CellFor(column) ?? default;
            cell.Text = value.Text;
            cell.TextAlignment = ListColumns.IsRightAligned(column) ? TextAlignment.Right : TextAlignment.Left;
            ToolTip.SetTip(cell, string.IsNullOrEmpty(value.Tip) ? null : value.Tip);
            if (value.Color is not null && Color.TryParse(value.Color, out var color))
            {
                cell.Foreground = new SolidColorBrush(color);
                cell.FontWeight = FontWeight.SemiBold;
            }
            else
            {
                cell.ClearValue(TextBlock.ForegroundProperty);
                cell.ClearValue(TextBlock.FontWeightProperty);
                cell.Classes.Set("muted", _row is { IsFile: false });
            }
        }
    }
}
