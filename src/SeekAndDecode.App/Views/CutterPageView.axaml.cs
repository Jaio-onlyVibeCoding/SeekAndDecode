using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Media;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The Cutter page (spec/59): a file dropped on the page opens; the keys of decision M5f-8 (I, O, Left/Right, Shift, Home/End) work anywhere on
/// the page except in a text field; the bar moves the cursor; parts move by drag and Alt+Up / Alt+Down, Delete removes the selected one; the
/// Render Queue panel is shared with the Files page (spec/20).
/// </summary>
public partial class CutterPageView : UserControl
{
    /// <summary>The tooltip of a time of the parts table (decision M5f-11).</summary>
    public const string CellTip = "Select the row, then click its time to type a new one";

    /// <summary>The state of the file: an error is red, "Analysing..." is grey.</summary>
    public static readonly IValueConverter StateBrush = new FuncValueConverter<bool, IBrush?>(error =>
        Application.Current?.TryFindResource(error ? "SadErrorBrush" : "SadMutedTextBrush", out var brush) == true ? brush as IBrush : Brushes.Gray);

    /// <summary>A problem is red; a note (overlap, rounding) is grey (decision M5f-5).</summary>
    public static readonly IValueConverter NoteBrush = new FuncValueConverter<bool, IBrush?>(problem =>
        Application.Current?.TryFindResource(problem ? "SadErrorBrush" : "SadMutedTextBrush", out var brush) == true ? brush as IBrush : Brushes.Gray);

    /// <summary>The file area keeps at least this much room above the queue panel.</summary>
    private const double MinAreaHeight = 320;

    private double? _dragStartY;
    private double _dragStartHeight;
    private int _rowDragIndex = -1;

    // A press on a time of the row that was already selected: the release there types in it (decision M5f-11)
    private (int Row, CutPartField Field)? _cellPress;
    private Key? _heldArrow;
    private int _holdRun;
    private Window? _window;

    /// <summary>An arrow held this long plays the sound (shorter: a single step).</summary>
    internal static TimeSpan HoldDelay { get; set; } = TimeSpan.FromMilliseconds(350);

    public CutterPageView()
    {
        InitializeComponent();
        SplitterHandle.PointerPressed += OnSplitterPressed;
        SplitterHandle.PointerMoved += OnSplitterMoved;
        SplitterHandle.PointerReleased += (_, _) => _dragStartY = null;
        SplitterHandle.PointerCaptureLost += (_, _) => _dragStartY = null;

        // The page is as wide as the window shows (the left column shrinks with it) and scrolls only below its least width
        CutterPageScroll.PropertyChanged += (_, e) =>
        {
            if (e.Property == ScrollViewer.ViewportProperty)
            {
                FitPageWidth();
            }
        };

        DropZone.AddHandler(DragDrop.DragOverEvent, OnDragOver);
        DropZone.AddHandler(DragDrop.DropEvent, OnDrop);

        PartsList.AddHandler(PointerPressedEvent, OnRowPressed, RoutingStrategies.Tunnel, handledEventsToo: true);
        PartsList.AddHandler(PointerMovedEvent, OnRowMoved, RoutingStrategies.Tunnel, handledEventsToo: true);
        PartsList.AddHandler(PointerReleasedEvent, OnRowReleased, RoutingStrategies.Tunnel, handledEventsToo: true);
        PartsList.AddHandler(PointerCaptureLostEvent, (_, _) => (_rowDragIndex, _cellPress) = (-1, null));
        PartsList.AddHandler(KeyDownEvent, OnEditKeyDown, RoutingStrategies.Tunnel);
        PartsList.AddHandler(KeyDownEvent, OnListKeyDown, RoutingStrategies.Tunnel);
        PartsList.AddHandler(LostFocusEvent, OnEditLostFocus);

        AddHandler(KeyDownEvent, OnPageKeyDown, RoutingStrategies.Tunnel);
        AddHandler(KeyUpEvent, OnPageKeyUp, RoutingStrategies.Tunnel);

        // The sound never goes on without its key: focus leaving the page, the window losing the keyboard (Alt+Tab: the key's release goes to
        // the other program) or the page going away stops it
        LostFocus += (_, _) =>
        {
            if (!IsKeyboardFocusWithin)
            {
                ReleaseArrow();
            }
        };
        AttachedToVisualTree += (_, _) =>
        {
            if (TopLevel.GetTopLevel(this) is Window window)
            {
                _window = window;
                window.Deactivated += OnWindowDeactivated;
            }
        };
        DetachedFromVisualTree += (_, _) =>
        {
            if (_window is not null)
            {
                _window.Deactivated -= OnWindowDeactivated;
                _window = null;
            }

            ReleaseArrow();
        };
        CutterBar.Seek += (_, e) => (DataContext as CutterPageViewModel)?.SeekTo(e.Seconds, e.Final);
        CutterSoundBar.Seek += (_, e) => (DataContext as CutterPageViewModel)?.SeekTo(e.Seconds, e.Final);
        CutterBar.Zoom += (_, e) => (DataContext as CutterPageViewModel)?.ZoomAround(e.Anchor, e.Factor);
        CutterSoundBar.Zoom += (_, e) => (DataContext as CutterPageViewModel)?.ZoomAround(e.Anchor, e.Factor);
        CutterSoundBar.PointerPressed += (_, _) => Focus();
        CutterBar.PointerPressed += (_, _) => Focus();
        CutterGoToBox.KeyDown += OnGoToKeyDown;

        // A folder that was not there may exist now: ask again when the field is left
        CutterFolderBox.LostFocus += (_, _) => (DataContext as CutterPageViewModel)?.RecheckFolder();
    }

    private void FitPageWidth()
    {
        var width = Math.Max(PageGrid.MinWidth, CutterPageScroll.Viewport.Width - PageGrid.Margin.Left - PageGrid.Margin.Right);
        if (Math.Abs(PageGrid.Width - width) > 0.5 || double.IsNaN(PageGrid.Width))
        {
            PageGrid.Width = width;
        }
    }

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    /// <summary>The first dropped file opens (one file at a time, spec/59); folders are left out.</summary>
    private void OnDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (DataContext is CutterPageViewModel vm && FilesPageView.DroppedPaths(e.DataTransfer).FirstOrDefault(p => !Directory.Exists(p)) is { } path)
            {
                vm.OpenPath(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            // A path that cannot be read is skipped; the drop must never crash the app
        }
    }

    /// <summary>
    /// An arrow pressed where the sound can be heard (decision M5f-9): one step at once; still held after <see cref="HoldDelay"/>, the sound plays
    /// in its direction until the key is released. The key's auto-repeat is ignored meanwhile.
    /// </summary>
    private void ArrowDown(CutterPageViewModel vm, Key key)
    {
        if (_heldArrow == key)
        {
            return;
        }

        _heldArrow = key;
        var direction = key == Key.Right ? 1 : -1;
        vm.Step(direction > 0 ? FrameStep.Next : FrameStep.Previous);
        _ = HoldAsync(vm, key, direction, ++_holdRun);
    }

    private async Task HoldAsync(CutterPageViewModel vm, Key key, int direction, int run)
    {
        await Task.Delay(HoldDelay);
        if (_heldArrow == key && run == _holdRun)
        {
            vm.StartScrub(direction);
        }
    }

    private void ReleaseArrow()
    {
        _holdRun++;
        _heldArrow = null;
        (DataContext as CutterPageViewModel)?.StopScrub();
    }

    private void OnWindowDeactivated(object? sender, EventArgs e) => ReleaseArrow();

    private void OnPageKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key == _heldArrow)
        {
            ReleaseArrow();
            e.Handled = true;
        }
    }

    private void OnGoToKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is CutterPageViewModel vm)
        {
            vm.GoToCommand.Execute(null);
            e.Handled = true;
            Focus();
        }
    }

    /// <summary>The page keys; a text field, a number box or an open list keeps its own keys.</summary>
    private void OnPageKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not CutterPageViewModel vm || !vm.IsReady || IsTyping(e.Source))
        {
            return;
        }

        var shift = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        var plain = (e.KeyModifiers & ~KeyModifiers.Shift) == KeyModifiers.None;
        if (!plain)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Left or Key.Right when !shift && vm.CanScrub:
                ArrowDown(vm, e.Key);
                break;
            case Key.Left:
                vm.Step(FrameStep.Previous, shift);
                break;
            case Key.Right:
                vm.Step(FrameStep.Next, shift);
                break;
            case Key.Home when !shift:
                vm.Step(FrameStep.First);
                break;
            case Key.End when !shift:
                vm.Step(FrameStep.Last);
                break;
            case Key.I when !shift:
                vm.SetInCommand.Execute(null);
                break;
            case Key.O when !shift:
                vm.SetOutCommand.Execute(null);
                break;
            case Key.Escape when !shift && (vm.MarkIn is not null || vm.MarkOut is not null):
                vm.ClearMarksCommand.Execute(null);
                break;
            default:
                return;
        }

        e.Handled = true;
    }

    private static bool IsTyping(object? source) =>
        source is TextBox || (source as Visual)?.FindAncestorOfType<NumericUpDown>() is not null || source is ComboBox { IsDropDownOpen: true }
        || (source as Visual)?.FindAncestorOfType<TextBox>() is not null;

    private int RowIndexAt(PointerEventArgs e)
    {
        var hit = PartsList.InputHitTest(e.GetPosition(PartsList)) as Visual;
        var item = hit as ListBoxItem ?? hit?.FindAncestorOfType<ListBoxItem>();
        return item is null ? -1 : PartsList.IndexFromContainer(item);
    }

    private void OnRowPressed(object? sender, PointerPressedEventArgs e)
    {
        var source = e.Source as Visual;
        var onControl = source is Button || source?.FindAncestorOfType<ComboBox>() is not null || source?.FindAncestorOfType<NumericUpDown>() is not null
            || source?.FindAncestorOfType<TextBox>(includeSelf: true) is not null;
        var left = e.GetCurrentPoint(PartsList).Properties.IsLeftButtonPressed;
        _rowDragIndex = left && !onControl ? RowIndexAt(e) : -1;
        _cellPress = left && !onControl && DataContext is CutterPageViewModel vm && CellAt(source) is { } cell && cell.Row.Index == (vm.SelectedRow?.Index ?? -1)
            ? (cell.Row.Index, cell.Field)
            : null;
    }

    /// <summary>The time cell a pointer is on: its row and field.</summary>
    private static (CutterPartRowViewModel Row, CutPartField Field, Panel Cell)? CellAt(Visual? source)
    {
        var cell = source as Panel is { } p && p.Classes.Contains("timeCell") ? p : source?.GetVisualAncestors().OfType<Panel>().FirstOrDefault(a => a.Classes.Contains("timeCell"));
        return cell is { DataContext: CutterPartRowViewModel row, Tag: string tag } && Enum.TryParse<CutPartField>(tag, out var field) ? (row, field, cell) : null;
    }

    private void OnRowReleased(object? sender, PointerReleasedEventArgs e)
    {
        var press = _cellPress;
        (_rowDragIndex, _cellPress) = (-1, null);
        if (press is not { } p || DataContext is not CutterPageViewModel || CellAt(PartsList.InputHitTest(e.GetPosition(PartsList)) as Visual) is not { } cell
            || cell.Row.Index != p.Row || cell.Field != p.Field)
        {
            return;
        }

        BeginEdit(cell.Row, cell.Field, cell.Cell);
    }

    /// <summary>Types in a time of a row: its field shows, focused with its text selected.</summary>
    internal static void BeginEdit(CutterPartRowViewModel row, CutPartField field, Panel cell)
    {
        row.BeginEdit(field);
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (cell.Children.OfType<TextBox>().FirstOrDefault(b => b.IsVisible) is { } box)
            {
                box.Focus();
                box.SelectAll();
            }
        });
    }

    /// <summary>Enter applies the typed time (it stays red when refused), Escape leaves it as it was.</summary>
    private void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox { DataContext: CutterPartRowViewModel row } || row.Editing == CutPartField.None || DataContext is not CutterPageViewModel vm)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (vm.CommitEdit(row))
            {
                FocusSelectedRow();
            }

            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            row.EndEdit();
            FocusSelectedRow();
            e.Handled = true;
        }
    }

    /// <summary>Clicking elsewhere applies the typed time; one that is refused is dropped.</summary>
    private void OnEditLostFocus(object? sender, RoutedEventArgs e)
    {
        if (e.Source is TextBox { DataContext: CutterPartRowViewModel row } && row.Editing != CutPartField.None && DataContext is CutterPageViewModel vm
            && !vm.CommitEdit(row))
        {
            row.EndEdit();
        }
    }

    private void FocusSelectedRow() => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        if (PartsList.SelectedIndex >= 0)
        {
            PartsList.ContainerFromIndex(PartsList.SelectedIndex)?.Focus();
        }
    });

    private void OnRowMoved(object? sender, PointerEventArgs e)
    {
        if (_rowDragIndex < 0 || DataContext is not CutterPageViewModel vm || !e.GetCurrentPoint(PartsList).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var target = RowIndexAt(e);
        if (target >= 0 && target != _rowDragIndex)
        {
            vm.MovePart(_rowDragIndex, target);
            _rowDragIndex = target;
            _cellPress = null;
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not CutterPageViewModel vm || IsTyping(e.Source))
        {
            return;
        }

        System.Windows.Input.ICommand? command = (e.Key, e.KeyModifiers) switch
        {
            (Key.Up, KeyModifiers.Alt) => vm.MoveUpCommand,
            (Key.Down, KeyModifiers.Alt) => vm.MoveDownCommand,
            (Key.Delete, KeyModifiers.None) => vm.DeletePartCommand,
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
            if (PartsList.SelectedIndex >= 0)
            {
                PartsList.ContainerFromIndex(PartsList.SelectedIndex)?.Focus();
            }
        });
    }

    private void OnSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not CutterPageViewModel vm)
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
        if (_dragStartY is not { } startY || DataContext is not CutterPageViewModel vm)
        {
            return;
        }

        var max = Math.Max(UiSettings.MinConversionPanelHeight, Root.Bounds.Height - ConversionHeader.Bounds.Height - MinAreaHeight);
        var height = _dragStartHeight + (startY - e.GetPosition(Root).Y);
        vm.Queue.ConversionPanelHeight = Math.Round(Math.Clamp(height, UiSettings.MinConversionPanelHeight, max));
    }
}
