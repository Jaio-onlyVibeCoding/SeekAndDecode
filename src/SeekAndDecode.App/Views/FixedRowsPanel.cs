using System.Collections.Specialized;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;

namespace SeekAndDecode.App.Views;

/// <summary>
/// A virtualising panel for rows of one fixed height (the Files list, batch 2 bugs 2026-11-15). Avalonia 12's VirtualizingStackPanel takes a
/// row that scrolls away out of the logical tree and puts it back for the next row: every row coming into view had all its styles and
/// bindings attached again (several ms a row: slow scrolling with the wheel or the bar, and Open all folders blocked for a while). Here the
/// row containers stay in the panel for good; a row that leaves the view is hidden and given to the next row that comes in, which only changes
/// its data. With one height for every row the place of each row and the size of the list follow from its index, nothing is estimated.
/// The row that holds the keyboard focus keeps its file while scrolled away (an edit or the keyboard navigation does not move to another
/// file), like Avalonia's own panel. Items must need a container (no controls as items).
/// </summary>
public sealed class FixedRowsPanel : VirtualizingPanel
{
    public static readonly StyledProperty<double> RowHeightProperty =
        AvaloniaProperty.Register<FixedRowsPanel, double>(nameof(RowHeight), 24);

    /// <summary>Rows realised beyond each edge of the visible part.</summary>
    private const int ExtraRows = 1;

    private readonly Dictionary<object, Control> _byItem = new(ReferenceEqualityComparer.Instance);
    private readonly Dictionary<Control, int> _indexOf = [];
    private readonly Stack<Control> _free = new();
    private Rect _viewport;
    private int _first;
    private int _last = -1;

    public FixedRowsPanel()
    {
        EffectiveViewportChanged += OnEffectiveViewportChanged;
    }

    public double RowHeight
    {
        get => GetValue(RowHeightProperty);
        set => SetValue(RowHeightProperty, value);
    }

    private int Count => Items.Count;

    protected override Size MeasureOverride(Size availableSize)
    {
        var height = RowHeight;
        var count = Count;
        (_first, _last) = WantedRange(count, availableSize);
        Realize(count);

        var width = 0d;
        foreach (var (container, _) in _indexOf)
        {
            container.Measure(new Size(double.PositiveInfinity, height));
            width = Math.Max(width, container.DesiredSize.Width);
        }

        return new Size(width, count * height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        var height = RowHeight;
        foreach (var (container, index) in _indexOf)
        {
            container.Arrange(new Rect(0, index * height, finalSize.Width, height));
        }

        return finalSize;
    }

    /// <summary>The rows to realise: the visible part and one more at each side.</summary>
    private (int First, int Last) WantedRange(int count, Size availableSize)
    {
        if (count == 0)
        {
            return (0, -1);
        }

        // Before the visible part is known (the first layout, in a ScrollViewer the height is unbounded) nothing is realised: the layout
        // runs again as soon as the viewport is known, before anything is drawn
        var height = RowHeight;
        if (_viewport.Height <= 0)
        {
            return double.IsFinite(availableSize.Height) ? (0, Math.Min(count - 1, (int)Math.Ceiling(availableSize.Height / height) + ExtraRows)) : (0, -1);
        }

        var first = (int)Math.Floor(Math.Max(0, _viewport.Top) / height) - ExtraRows;
        var last = (int)Math.Ceiling(Math.Max(0, _viewport.Bottom) / height) + ExtraRows;
        first = Math.Clamp(first, 0, count - 1);
        last = Math.Clamp(last, first, count - 1);
        return (first, last);
    }

    /// <summary>Gives every row of the range a container: the one it already has, or one freed by a row that left.</summary>
    private void Realize(int count)
    {
        var generator = ItemContainerGenerator;
        if (generator is null)
        {
            return;
        }

        // The rows kept: in the range, or holding the keyboard focus; the others give their container back
        var kept = new Dictionary<object, Control>(ReferenceEqualityComparer.Instance);
        for (var i = _first; i <= _last; i++)
        {
            if (Items[i] is { } item && _byItem.TryGetValue(item, out var container))
            {
                kept[item] = container;
            }
        }

        foreach (var (item, container) in _byItem)
        {
            if (!kept.ContainsKey(item) && container.IsKeyboardFocusWithin && IndexOfItem(item, count) >= 0)
            {
                kept[item] = container;
            }
        }

        foreach (var (item, container) in _byItem)
        {
            if (!kept.ContainsKey(item))
            {
                Free(container);
            }
        }

        _byItem.Clear();
        var oldIndexes = new Dictionary<Control, int>(_indexOf);
        _indexOf.Clear();
        foreach (var (item, container) in kept)
        {
            _byItem[item] = container;
        }

        for (var i = _first; i <= _last; i++)
        {
            var item = Items[i];
            if (item is not null && _byItem.TryGetValue(item, out var container))
            {
                _indexOf[container] = i;
                if (oldIndexes.TryGetValue(container, out var oldIndex) && oldIndex != i)
                {
                    generator.ItemContainerIndexChanged(container, oldIndex, i);
                }

                continue;
            }

            container = Take(generator, item, i);
            if (item is not null)
            {
                _byItem[item] = container;
            }

            _indexOf[container] = i;
        }

        // The focused row outside the range stays where its file is
        foreach (var (item, container) in _byItem)
        {
            if (!_indexOf.ContainsKey(container))
            {
                var index = IndexOfItem(item, count);
                _indexOf[container] = index;
                if (oldIndexes.TryGetValue(container, out var oldIndex) && oldIndex != index)
                {
                    generator.ItemContainerIndexChanged(container, oldIndex, index);
                }
            }
        }
    }

    private int IndexOfItem(object item, int count)
    {
        for (var i = 0; i < count; i++)
        {
            if (ReferenceEquals(Items[i], item))
            {
                return i;
            }
        }

        return -1;
    }

    /// <summary>A free container prepared for the row, or a new one added to the panel for good.</summary>
    private Control Take(Avalonia.Controls.Generators.ItemContainerGenerator generator, object? item, int index)
    {
        if (_free.TryPop(out var container))
        {
            generator.PrepareItemContainer(container, item, index);
            container.SetCurrentValue(IsVisibleProperty, true);
            generator.ItemContainerPrepared(container, item, index);
            return container;
        }

        generator.NeedsContainer(item, index, out var recycleKey);
        container = generator.CreateContainer(item, index, recycleKey);
        generator.PrepareItemContainer(container, item, index);
        AddInternalChild(container);
        generator.ItemContainerPrepared(container, item, index);
        return container;
    }

    /// <summary>Hidden and kept in the panel: no style or binding is attached again when it is used for another row.</summary>
    private void Free(Control container)
    {
        ItemContainerGenerator?.ClearItemContainer(container);
        container.SetCurrentValue(IsVisibleProperty, false);
        _free.Push(container);
    }

    private void OnEffectiveViewportChanged(object? sender, EffectiveViewportChangedEventArgs e)
    {
        var old = _viewport;
        _viewport = e.EffectiveViewport;
        var count = Count;
        if (count == 0)
        {
            return;
        }

        var size = new Size(Bounds.Width, Bounds.Height);
        var (first, last) = WantedRange(count, size);
        if (first != _first || last != _last || old.Height <= 0)
        {
            InvalidateMeasure();
        }
    }

    protected override void OnItemsChanged(IReadOnlyList<object?> items, NotifyCollectionChangedEventArgs e)
    {
        base.OnItemsChanged(items, e);

        // Rows whose file left the list give their container back now; the others find their new place at the next measure
        if (e.Action == NotifyCollectionChangedAction.Reset)
        {
            foreach (var container in _byItem.Values)
            {
                Free(container);
            }

            _byItem.Clear();
            _indexOf.Clear();
        }
        else if (e.OldItems is { } removed)
        {
            foreach (var item in removed)
            {
                if (item is not null && _byItem.Remove(item, out var container))
                {
                    _indexOf.Remove(container);
                    Free(container);
                }
            }
        }

        InvalidateMeasure();
    }

    protected override void OnItemsControlChanged(ItemsControl? oldValue)
    {
        base.OnItemsControlChanged(oldValue);
        _byItem.Clear();
        _indexOf.Clear();
        _free.Clear();
        Children.Clear();
        InvalidateMeasure();
    }

    protected override Control? ScrollIntoView(int index)
    {
        if (index < 0 || index >= Count)
        {
            return null;
        }

        var height = RowHeight;
        if (ContainerFromIndex(index) is { } shown)
        {
            shown.BringIntoView();
            return shown;
        }

        // Scroll to where the row is, then lay out so that it is realised
        this.BringIntoView(new Rect(0, index * height, Math.Max(1, Bounds.Width), height));
        UpdateLayout();
        return ContainerFromIndex(index);
    }

    protected override Control? ContainerFromIndex(int index)
    {
        foreach (var (container, at) in _indexOf)
        {
            if (at == index)
            {
                return container;
            }
        }

        return null;
    }

    protected override int IndexFromContainer(Control container) => _indexOf.TryGetValue(container, out var index) ? index : -1;

    protected override IEnumerable<Control>? GetRealizedContainers() => _indexOf.Keys;

    protected override IInputElement? GetControl(NavigationDirection direction, IInputElement? from, bool wrap)
    {
        // The same rules as Avalonia's VirtualizingStackPanel (vertical): Page Up and Page Down are left to the ScrollViewer
        var count = Count;
        var fromControl = from as Control;
        if (count == 0 || (fromControl is null && direction is not NavigationDirection.First and not NavigationDirection.Last))
        {
            return null;
        }

        var fromIndex = fromControl is not null ? IndexFromContainer(fromControl) : -1;
        int toIndex;
        switch (direction)
        {
            case NavigationDirection.First:
                toIndex = 0;
                break;
            case NavigationDirection.Last:
                toIndex = count - 1;
                break;
            case NavigationDirection.Next or NavigationDirection.Down:
                toIndex = fromIndex + 1;
                break;
            case NavigationDirection.Previous or NavigationDirection.Up:
                toIndex = fromIndex - 1;
                break;
            case NavigationDirection.Left or NavigationDirection.Right:
                toIndex = fromIndex;
                break;
            default:
                return null;
        }

        if (fromIndex == toIndex)
        {
            return from;
        }

        if (wrap)
        {
            toIndex = toIndex < 0 ? count - 1 : toIndex >= count ? 0 : toIndex;
        }

        return ScrollIntoView(toIndex);
    }
}
