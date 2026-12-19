using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The Slideshow Builder page (spec/57): files dropped on the table are added, rows move by drag and Alt+Up / Alt+Down, Delete removes the
/// selected row; the Render Queue panel is shared with the Files page (spec/20).
/// </summary>
public partial class SlideshowPageView : UserControl
{
    /// <summary>A skipped row (audio export, no sound) is dimmed.</summary>
    public static readonly IValueConverter SkippedOpacity = new FuncValueConverter<bool, double>(skipped => skipped ? 0.45 : 1);

    /// <summary>A problem is red; a note (no problem) keeps the normal colour.</summary>
    public static readonly IValueConverter ProblemBrush = new FuncValueConverter<bool, IBrush?>(problem =>
        problem && Application.Current?.TryFindResource("SadErrorBrush", out var brush) == true ? brush as IBrush : null);

    /// <summary>The table keeps at least this much room above the queue panel.</summary>
    private const double MinItemsHeight = 200;

    private double? _dragStartY;
    private double _dragStartHeight;
    private int _rowDragIndex = -1;

    public SlideshowPageView()
    {
        InitializeComponent();
        SplitterHandle.PointerPressed += OnSplitterPressed;
        SplitterHandle.PointerMoved += OnSplitterMoved;
        SplitterHandle.PointerReleased += (_, _) => _dragStartY = null;
        SplitterHandle.PointerCaptureLost += (_, _) => _dragStartY = null;

        DropZone.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        DropZone.AddHandler(DragDrop.DropEvent, OnDrop);

        ItemsList.AddHandler(PointerPressedEvent, OnRowPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        ItemsList.AddHandler(PointerMovedEvent, OnRowMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        ItemsList.AddHandler(PointerReleasedEvent, (_, _) => _rowDragIndex = -1, RoutingStrategies.Tunnel, handledEventsToo: true);
        ItemsList.AddHandler(PointerCaptureLostEvent, (_, _) => _rowDragIndex = -1);
        ItemsList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);

        // A folder that was not there may exist now: ask again when the field is left
        OutputFolderBox.LostFocus += (_, _) => (DataContext as SlideshowPageViewModel)?.RecheckFolder();
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>Dropped files are added at the end, in the order Windows gives them; folders are left out (spec/57: files).</summary>
    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (DataContext is SlideshowPageViewModel vm)
            {
                vm.AddPaths([.. FilesPageView.DroppedPaths(e.DataTransfer).Where(p => !Directory.Exists(p))]);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A path that cannot be read is skipped; the drop must never crash the app
        }
    }

    private int RowIndexAt(PointerEventArgs e)
    {
        var hit = ItemsList.InputHitTest(e.GetPosition(ItemsList)) as Visual;
        var item = hit as ListBoxItem ?? hit?.FindAncestorOfType<ListBoxItem>();
        return item is null ? -1 : ItemsList.IndexFromContainer(item);
    }

    private void OnRowPressed(object? sender, PointerPressedEventArgs e) =>
        _rowDragIndex = e.GetCurrentPoint(ItemsList).Properties.IsLeftButtonPressed && e.Source is not Button ? RowIndexAt(e) : -1;

    private void OnRowMoved(object? sender, PointerEventArgs e)
    {
        if (_rowDragIndex < 0 || DataContext is not SlideshowPageViewModel vm || !e.GetCurrentPoint(ItemsList).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var target = RowIndexAt(e);
        if (target >= 0 && target != _rowDragIndex)
        {
            vm.MoveItem(_rowDragIndex, target);
            _rowDragIndex = target;
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not SlideshowPageViewModel vm)
        {
            return;
        }

        System.Windows.Input.ICommand? command = (e.Key, e.KeyModifiers) switch
        {
            (Key.Up, KeyModifiers.Alt) => vm.MoveUpCommand,
            (Key.Down, KeyModifiers.Alt) => vm.MoveDownCommand,
            (Key.Delete, KeyModifiers.None) => vm.RemoveCommand,
            _ => null,
        };
        if (command is null)
        {
            return;
        }

        if (command.CanExecute(null))
        {
            command.Execute(null);
        }

        e.Handled = true;
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (ItemsList.SelectedIndex >= 0)
            {
                ItemsList.ContainerFromIndex(ItemsList.SelectedIndex)?.Focus();
            }
        });
    }

    private void OnSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not SlideshowPageViewModel vm)
        {
            return;
        }

        _dragStartY = e.GetPosition(Root).Y;
        _dragStartHeight = vm.Queue.ConversionPanelHeight;
        e.Pointer.Capture(SplitterHandle);
        e.Handled = true;
    }

    /// <summary>The same height as on the Files page: it is one setting (spec/20).</summary>
    private void OnSplitterMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStartY is not { } startY || DataContext is not SlideshowPageViewModel vm)
        {
            return;
        }

        var max = Math.Max(UiSettings.MinConversionPanelHeight, Root.Bounds.Height - ConversionHeader.Bounds.Height - MinItemsHeight);
        var height = _dragStartHeight + (startY - e.GetPosition(Root).Y);
        vm.Queue.ConversionPanelHeight = Math.Round(Math.Clamp(height, UiSettings.MinConversionPanelHeight, max));
    }
}
