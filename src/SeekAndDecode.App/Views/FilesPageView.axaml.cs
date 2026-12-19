using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.Views;

public partial class FilesPageView : UserControl
{
    private const double MinListHeight = 160;
    private double? _dragStartY;
    private double _dragStartHeight;

    private readonly Avalonia.Media.TranslateTransform _headerShift = new();

    /// <summary>Right click on a title: Lock Left and Lock Right act on the title under the pointer (decisions M5-12, R5-2).</summary>
    private MenuItem? _lockHereItem;
    private MenuItem? _lockRightItem;
    private UnlockItems? _unlockItem;
    private ListColumn? _titleMenuColumn;

    public FilesPageView()
    {
        InitializeComponent();
        SplitterHandle.PointerPressed += OnSplitterPressed;
        SplitterHandle.PointerMoved += OnSplitterMoved;
        SplitterHandle.PointerReleased += (_, _) => _dragStartY = null;
        SplitterHandle.PointerCaptureLost += (_, _) => _dragStartY = null;

        // Drag & drop of files and folders, mixed (spec/30)
        AddHandler(DragDrop.DragOverEvent, OnDragOver);
        AddHandler(DragDrop.DragLeaveEvent, (_, _) => DropHint.Classes.Set("dragging", false));
        AddHandler(DragDrop.DropEvent, OnDrop);

        // Keyboard on the list: Space checks, Left/Right collapse/expand folders
        ColumnHeader.RenderTransform = _headerShift;
        ColumnHeaderArea.AddHandler(ContextRequestedEvent, OnTitlesContextRequested, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        FileList.TemplateApplied += (_, _) => FollowHorizontalScroll();
        FileList.LayoutUpdated += OnFileListLayoutUpdated;
        FileList.AddHandler(KeyDownEvent, OnListKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // Page shortcuts (Edit menu): Ctrl+A, Ctrl+Shift+A, Delete. Tunnel, so the list box does not take Ctrl+A first; never while
        // typing in a text box or while a dialog of the page is open.
        // Registered on the window, so they also work when the focus is not inside the page (for example right after a rename).
        AttachedToVisualTree += (_, _) =>
        {
            _shortcutRoot = TopLevel.GetTopLevel(this);
            _shortcutRoot?.AddHandler(KeyDownEvent, OnPageKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
            _shortcutRoot?.AddHandler(KeyUpEvent, OnWindowKeyUp, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        };
        DetachedFromVisualTree += (_, _) =>
        {
            _shortcutRoot?.RemoveHandler(KeyDownEvent, OnPageKeyDown);
            _shortcutRoot?.RemoveHandler(KeyUpEvent, OnWindowKeyUp);
            _shortcutRoot = null;
        };

        // Renaming in the list (spec/35): Enter, double click, context menu
        DataContextChanged += OnDataContextChangedForEdit;
        FileList.AddHandler(KeyDownEvent, OnEditKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        FileList.AddHandler(LostFocusEvent, OnEditLostFocus);
        FileList.AddHandler(DoubleTappedEvent, OnListDoubleTapped);
        FileList.AddHandler(ContextRequestedEvent, OnListContextRequested, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // Shift + click on a check box checks a range (spec/30): the Shift state of each click reaches the view model before the check box
        // toggles (tunnel phase, also when a child already handled the event)
        FileList.AddHandler(PointerPressedEvent, OnListPointer, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        FileList.AddHandler(PointerReleasedEvent, OnListPointer, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);

        // Rename dialog: drag a preview row to change the order of the files (the numbers follow it); Alt+Up / Alt+Down move the selected one
        RenamePreviewList.AddHandler(PointerPressedEvent, OnRenameRowPressed, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        RenamePreviewList.AddHandler(PointerMovedEvent, OnRenameRowMoved, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        RenamePreviewList.AddHandler(PointerReleasedEvent, (_, _) => _renameDragIndex = -1, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        RenamePreviewList.AddHandler(PointerCaptureLostEvent, (_, _) => _renameDragIndex = -1);
        RenamePreviewList.AddHandler(KeyDownEvent, OnRenameListKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // Rename dialog keyboard (spec/35): Enter asks, Enter again renames; Esc in the confirmation goes back
        RenameDialog.AddHandler(KeyDownEvent, OnRenameDialogKeyDown, Avalonia.Interactivity.RoutingStrategies.Tunnel);

        // Render Queue list: selection and drag and drop to reorder (spec/60)

        // Import path: after picking a saved server, the caret waits after "\\server\" for the share name
        SavedServersBox.SelectionChanged += (_, _) =>
        {
            if (SavedServersBox.SelectedItem is not null)
            {
                // Posted: the view model fills the path box through the binding first
                Avalonia.Threading.Dispatcher.UIThread.Post(() =>
                {
                    ImportPathBox.Focus();
                    ImportPathBox.CaretIndex = ImportPathBox.Text?.Length ?? 0;
                });
            }
        };
    }

    /// <summary>Paths of the dropped items (local, mapped and UNC paths).</summary>
    public static IReadOnlyList<string> DroppedPaths(IDataTransfer data) =>
        data.TryGetFiles()?.Select(f => f.TryGetLocalPath()).OfType<string>().ToList() ?? [];

    private void OnDragOver(object? sender, DragEventArgs e)
    {
        var hasFiles = e.DataTransfer.Contains(DataFormat.File);
        e.DragEffects = hasFiles ? DragDropEffects.Copy : DragDropEffects.None;
        DropHint.Classes.Set("dragging", hasFiles);
        e.Handled = true;
    }

    private void OnDrop(object? sender, DragEventArgs e)
    {
        DropHint.Classes.Set("dragging", false);
        if (DataContext is FilesPageViewModel vm)
        {
            vm.Import(DroppedPaths(e.DataTransfer));
        }

        e.Handled = true;
    }

    private void OnPageKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not FilesPageViewModel vm || vm.IsAnyDialogOpen || !IsEffectivelyVisible || e.Handled || e.Source is MenuItem)
        {
            return;
        }

        if (e.Key == Key.F && e.KeyModifiers == KeyModifiers.Control)
        {
            // Ctrl+F goes to the search box, which is always there (decision R1-1)
            vm.OpenSearch();
            e.Handled = true;
            return;
        }

        if (e.Source is TextBox)
        {
            return;
        }

        // Enter renames the selected file, when the focus is on the list or nowhere in particular: a focused button or menu keeps its own Enter.
        // A held key repeats: it must not open, commit and reopen the name box over and over.
        if (e.Key == Key.Enter && e.KeyModifiers == KeyModifiers.None && e.Source is ListBox or ListBoxItem or TopLevel)
        {
            if (!_enterHeld && vm.SelectedRow is { IsFile: true })
            {
                vm.RenameSelectedCommand.Execute(null);
            }

            _enterHeld = true;
            e.Handled = true;
            return;
        }

        var command = (e.Key, e.KeyModifiers) switch
        {
            (Key.A, KeyModifiers.Control) => vm.CheckAllCommand,
            (Key.A, KeyModifiers.Control | KeyModifiers.Shift) => vm.UncheckAllCommand,
            (Key.Delete, KeyModifiers.None) => vm.RequestRemoveCheckedCommand,
            (Key.Z, KeyModifiers.Control) => (System.Windows.Input.ICommand)vm.UndoLastRenameCommand,
            _ => null,
        };
        if (command is not null)
        {
            if (command.CanExecute(null))
            {
                command.Execute(null);
            }

            e.Handled = true;
        }
    }

    /// <summary>Enter is held down: a held key repeats, and a repeat must never pass the confirmation by itself.</summary>
    private bool _enterHeld;

    private void OnWindowKeyUp(object? sender, KeyEventArgs e)
    {
        if (e.Key is Key.Enter)
        {
            _enterHeld = false;
        }
    }

    /// <summary>
    /// Enter opens the confirmation from a text box or the preview, and Enter in the confirmation renames. A focused button or list
    /// box of another kind keeps its own Enter (Back goes back, a drop-down opens).
    /// </summary>
    private void OnRenameDialogKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not FilesPageViewModel vm || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        if (e.Key == Key.Escape && vm.IsRenameConfirmVisible)
        {
            vm.BackToRenameRulesCommand.Execute(null);
            e.Handled = true;
            return;
        }

        if (e.Key != Key.Enter)
        {
            return;
        }

        var repeated = _enterHeld;
        _enterHeld = true;
        if (vm.IsRenameConfirmVisible)
        {
            if (e.Source is Button && !ReferenceEquals(e.Source, ConfirmRenameButton))
            {
                return;
            }

            e.Handled = true;
            if (!repeated)
            {
                vm.ConfirmRenameCommand.Execute(null);
            }
        }
        else if (vm.IsRenameEditing && e.Source is TextBox or ListBoxItem or ListBox)
        {
            e.Handled = true;
            if (!repeated && vm.RequestRenameCommand.CanExecute(null))
            {
                vm.RequestRenameCommand.Execute(null);
            }
        }
    }

    /// <summary>The keyboard follows the dialog: the name box while editing, the confirm button while asking (posted: wait for the bindings).</summary>
    private void OnRenameStateChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName is not (nameof(FilesPageViewModel.IsRenameVisible) or nameof(FilesPageViewModel.IsRenameConfirmVisible) or nameof(FilesPageViewModel.IsRenaming)))
        {
            return;
        }

        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_editVm is not { IsRenameVisible: true } vm)
            {
                return;
            }

            if (vm.IsRenameConfirmVisible)
            {
                ConfirmRenameButton.Focus();
            }
            else if (vm.IsRenameEditing)
            {
                RenameBaseNameBox.Focus();
            }
        });
    }

    private TopLevel? _shortcutRoot;
    private FilesPageViewModel? _editVm;

    /// <summary>After editing a name in the list: rename, then put the keyboard focus back on the (renamed) row so the list keys keep working.</summary>
    private async Task CommitAndRefocusAsync(FilesPageViewModel vm, FileRowViewModel row)
    {
        var oldPath = row.FullPath;
        await vm.CommitEditAsync(row);
        var newPath = vm.LastRenamedPath(oldPath);
        vm.SelectedRow = vm.Rows.FirstOrDefault(r => string.Equals(r.FullPath, newPath, StringComparison.OrdinalIgnoreCase)) ?? vm.SelectedRow;
        FocusSelectedRow();
    }

    private void FocusSelectedRow()
    {
        if (DataContext is FilesPageViewModel { SelectedRow: { } selected } vm && vm.Rows.IndexOf(selected) is var index and >= 0)
        {
            FileList.ScrollIntoView(index);
            FileList.UpdateLayout();
            FileList.ContainerFromIndex(index)?.Focus();
        }
        else
        {
            FileList.Focus();
        }
    }

    private void OnSelectionFollowedUndo(object? sender, EventArgs e) => FocusSelectedRow();

    private void OnDataContextChangedForEdit(object? sender, EventArgs e)
    {
        if (_editVm is not null)
        {
            _editVm.EditStarted -= OnEditStarted;
            _editVm.SelectionFollowedUndo -= OnSelectionFollowedUndo;
            _editVm.RowRevealed -= OnSelectionFollowedUndo;
            _editVm.SearchFocusRequested -= OnSearchFocusRequested;
            _editVm.PropertyChanged -= OnRenameStateChanged;
            _editVm.RowsChanging -= OnRowsChanging;
            _editVm.SelectionPutBack -= OnSelectionPutBack;
        }

        _editVm = DataContext as FilesPageViewModel;
        if (_editVm is not null)
        {
            _editVm.EditStarted += OnEditStarted;
            _editVm.SelectionFollowedUndo += OnSelectionFollowedUndo;
            _editVm.RowRevealed += OnSelectionFollowedUndo;
            _editVm.SearchFocusRequested += OnSearchFocusRequested;
            _editVm.PropertyChanged += OnRenameStateChanged;
            _editVm.RowsChanging += OnRowsChanging;
            _editVm.SelectionPutBack += OnSelectionPutBack;
            var vm = _editVm;
            var titleItems = ColumnsMenu.BuildForTitles(vm, out var lockHere, out var lockRight, out var unlock);
            lockHere.Click += (_, _) =>
            {
                if (_titleMenuColumn is { } column)
                {
                    vm.LockColumns(column);
                }
            };
            lockRight.Click += (_, _) =>
            {
                if (_titleMenuColumn is { } column)
                {
                    vm.LockColumnsRight(column);
                }
            };
            _lockHereItem = lockHere;
            _lockRightItem = lockRight;
            _unlockItem = unlock;
            ColumnHeaderArea.ContextMenu = new ContextMenu { ItemsSource = titleItems };
        }
    }

    /// <summary>Index of the preview row being dragged (-1: none).</summary>
    private int _renameDragIndex = -1;

    /// <summary>Index of the preview row under the pointer, or -1.</summary>
    private int RenameRowIndexAt(PointerEventArgs e)
    {
        var hit = RenamePreviewList.InputHitTest(e.GetPosition(RenamePreviewList)) as Avalonia.Visual;
        var item = hit as ListBoxItem ?? hit?.FindAncestorOfType<ListBoxItem>();
        return item is null ? -1 : RenamePreviewList.IndexFromContainer(item);
    }

    private void OnRenameRowPressed(object? sender, PointerPressedEventArgs e) =>
        _renameDragIndex = e.GetCurrentPoint(RenamePreviewList).Properties.IsLeftButtonPressed ? RenameRowIndexAt(e) : -1;

    /// <summary>While the button is held, the dragged row follows the pointer: it takes the place of the row under it.</summary>
    private void OnRenameRowMoved(object? sender, PointerEventArgs e)
    {
        if (_renameDragIndex < 0 || DataContext is not FilesPageViewModel vm || !e.GetCurrentPoint(RenamePreviewList).Properties.IsLeftButtonPressed)
        {
            return;
        }

        var target = RenameRowIndexAt(e);
        if (target >= 0 && target != _renameDragIndex)
        {
            vm.MoveRenameItem(_renameDragIndex, target);
            _renameDragIndex = target;
        }
    }

    private void OnRenameListKeyDown(object? sender, KeyEventArgs e)
    {
        if (DataContext is not FilesPageViewModel vm || e.KeyModifiers != KeyModifiers.Alt)
        {
            return;
        }

        var command = e.Key switch
        {
            Key.Up => vm.MoveRenameUpCommand,
            Key.Down => vm.MoveRenameDownCommand,
            _ => null,
        };
        if (command is not null)
        {
            command.Execute(null);
            e.Handled = true;
            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                if (RenamePreviewList.SelectedIndex >= 0)
                {
                    RenamePreviewList.ContainerFromIndex(RenamePreviewList.SelectedIndex)?.Focus();
                }
            });
        }
    }

    /// <summary>Search row opened: the box takes the focus (posted: the row becomes visible on the next layout pass).</summary>
    private void OnSearchFocusRequested(object? sender, EventArgs e) =>
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            QuickSearchBox.Focus();
            QuickSearchBox.SelectAll();
        });

    /// <summary>Editing starts: focus the row's name box with the name selected up to the extension, like Explorer.</summary>
    private void OnEditStarted(object? sender, FileRowViewModel row)
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            var index = _editVm?.Rows.IndexOf(row) ?? -1;
            if (index < 0)
            {
                return;
            }

            FileList.ScrollIntoView(index);
            FileList.UpdateLayout();
            var box = FileList.ContainerFromIndex(index)?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "RowEditBox");
            if (box is null)
            {
                return;
            }

            box.Focus();
            var dot = row.EditName.LastIndexOf('.');
            box.SelectionStart = 0;
            box.SelectionEnd = dot > 0 ? dot : row.EditName.Length;
        });
    }

    /// <summary>In the row's name box: Enter renames, Esc cancels.</summary>
    private void OnEditKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is not TextBox { Name: "RowEditBox", DataContext: FileRowViewModel row } || _editVm is null)
        {
            return;
        }

        if (e.Key == Key.Enter)
        {
            if (!_enterHeld)
            {
                _ = CommitAndRefocusAsync(_editVm, row);
            }

            _enterHeld = true;
            e.Handled = true;
        }
        else if (e.Key == Key.Escape)
        {
            _editVm.CancelEdit(row);
            FocusSelectedRow();
            e.Handled = true;
        }
    }

    /// <summary>
    /// Keeps caret keys inside the name box while editing. Attached on the box itself (it runs after the box moved the caret): at the
    /// start or end of the name the box does not use the arrow, and the list box then moved the selection and closed the edit.
    /// </summary>
    private void OnEditNavigationKey(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox { Name: "RowEditBox", DataContext: FileRowViewModel { IsEditing: true } }
            && e.Key is Key.Left or Key.Right or Key.Up or Key.Down or Key.Home or Key.End or Key.PageUp or Key.PageDown)
        {
            e.Handled = true;
        }
    }

    /// <summary>Leaving the name box keeps the typed name, like Explorer.</summary>
    private void OnEditLostFocus(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (e.Source is TextBox { Name: "RowEditBox", DataContext: FileRowViewModel { IsEditing: true } row } && _editVm is not null)
        {
            _ = _editVm.CommitEditAsync(row);
        }
    }

    /// <summary>The file row under an event source, or null (folder rows, empty area).</summary>
    private static FileRowViewModel? FileRowAt(object? source) =>
        (source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as FileRowViewModel is { IsFile: true } row ? row : null;

    /// <summary>Double click on a file row renames it; the check box, the arrow and the name box being edited keep their own clicks.</summary>
    private void OnListDoubleTapped(object? sender, TappedEventArgs e)
    {
        var source = e.Source as Avalonia.Visual;
        if (DataContext is not FilesPageViewModel vm || FileRowAt(source) is not { } row
            || source?.FindAncestorOfType<CheckBox>(includeSelf: true) is not null
            || source?.FindAncestorOfType<Button>(includeSelf: true) is not null
            || source?.FindAncestorOfType<TextBox>(includeSelf: true) is not null
            || source?.GetSelfAndVisualAncestors().OfType<Border>().Any(b => b.Classes.Contains("rowActions")) == true)
        {
            return;
        }

        vm.SelectedRow = row;
        vm.RenameSelectedCommand.Execute(null);
        e.Handled = true;
    }

    /// <summary>Right click: the menu acts on the row under the pointer, also when it was not the selected one.</summary>
    private void OnListContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        var row = (e.Source as Avalonia.Visual)?.FindAncestorOfType<ListBoxItem>(includeSelf: true)?.DataContext as FileRowViewModel;
        if (row is not null && DataContext is FilesPageViewModel vm)
        {
            vm.SelectedRow = row;
        }

        // The cell under the pointer: empty cells have nothing to copy, and the Name cell is "Copy name"
        _menuRow = row;
        _menuColumn = e.Source is Control { Parent: RowCellsPanel cells } cell ? cells.ColumnOf(cell) : null;
        _menuValue = row is not null && _menuColumn is { } column ? row.CellFor(column).Text : "";
        CopyValueMenuItem.IsVisible = _menuValue.Length > 0;
        CopyValueMenuItem.Header = _menuColumn is { } shown ? "Copy " + ListColumns.Title(shown) : "";
        AnalyseAgainMenuItem.IsEnabled = CopyNameMenuItem.IsEnabled = CopyPathMenuItem.IsEnabled = CopyRowMenuItem.IsEnabled = row is not null;
        ShowInExplorerMenuItem.IsEnabled = row?.HasExplorerAction == true;
        OpenInMediaInfoMenuItem.IsEnabled = row?.CanOpenInMediaInfo == true;
        OpenInPlayerMenuItem.IsEnabled = row?.CanOpenInPlayer == true;
        ToolTip.SetShowOnDisabled(OpenInMediaInfoMenuItem, true);
        ToolTip.SetShowOnDisabled(OpenInPlayerMenuItem, true);
        ToolTip.SetTip(OpenInMediaInfoMenuItem, row is { IsFile: true } ? row.MediaInfoTip : null);
        ToolTip.SetTip(OpenInPlayerMenuItem, row is { IsFile: true } ? row.PlayerTip : null);
        InspectFramesMenuItem.IsEnabled = row?.CanInspectFrames == true;
        ToolTip.SetShowOnDisabled(InspectFramesMenuItem, true);
        ToolTip.SetTip(InspectFramesMenuItem, row is { IsFile: true, CanInspectFrames: false } ? row.InspectFramesTip : null);
        ConvertMenuItem.IsEnabled = row is { IsFile: true } && _editVm?.CanConvert == true;
        SendToCutterMenuItem.IsEnabled = row?.CanSendToCutter == true;
        ToolTip.SetShowOnDisabled(SendToCutterMenuItem, true);
        ToolTip.SetTip(SendToCutterMenuItem, row is { IsFile: true } ? row.SendToCutterTip : null);
    }

    private FileRowViewModel? _menuRow;
    private ListColumn? _menuColumn;
    private string _menuValue = "";

    private void OnShowInExplorerClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _editVm?.ShowRowInExplorerCommand.Execute(_menuRow);

    private void OnOpenInMediaInfoClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _editVm?.OpenRowInMediaInfoCommand.Execute(_menuRow);

    private void OnOpenInPlayerClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _editVm?.OpenRowInPlayerCommand.Execute(_menuRow);

    private void OnInspectFramesClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _editVm?.InspectRowFramesCommand.Execute(_menuRow);

    private void OnConvertMenuClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _editVm?.ConvertRowCommand.Execute(_menuRow);

    private void OnSendToCutterClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _editVm?.SendRowToCutterCommand.Execute(_menuRow);

    private void OnCopyValueClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => CopyFromMenu(_menuValue);

    private void OnCopyNameClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => CopyFromMenu(_menuRow?.Name);

    private void OnCopyPathClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => CopyFromMenu(_menuRow?.FullPath);

    private void OnCopyRowClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) =>
        CopyFromMenu(_menuRow is { } row && DataContext is FilesPageViewModel vm ? vm.RowAsText(row) : null);

    private async void OnCopyRejectedClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (DataContext is not FilesPageViewModel vm || await vm.BuildRejectedTextAsync() is not { } text)
        {
            return;
        }

        if (await CopyTextMenu.CopyAsync(TopLevel.GetTopLevel(this), text) is { } error)
        {
            vm.CancelExportRejectedCommand.Execute(null);
            vm.NoteCopyFailed(error);
        }
        else
        {
            vm.NoteRejectedCopied();
        }
    }

    private async void CopyFromMenu(string? text)
    {
        if (!string.IsNullOrEmpty(text) && await CopyTextMenu.CopyAsync(TopLevel.GetTopLevel(this), text) is { } error)
        {
            (DataContext as FilesPageViewModel)?.NoteCopyFailed(error);
        }
    }

    private bool _renameAfterMenu;

    private void OnRenameMenuClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => _renameAfterMenu = true;

    private void OnCloseNoticeClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => (DataContext as FilesPageViewModel)?.CloseRenameNoticeCommand.Execute(null);

    /// <summary>The closing menu gives the focus back, which would end the edit at once: the name box opens after that.</summary>
    /// <summary>The titles follow the rows when the list scrolls sideways.</summary>
    private void FollowHorizontalScroll()
    {
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (FileList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault() is { } scroller)
            {
                scroller.ScrollChanged -= OnListScrollChanged;
                scroller.ScrollChanged += OnListScrollChanged;
                _editVm?.PinActions(scroller.Offset.X, scroller.Viewport.Width);
                _listScroller = scroller;
                UpdateLockLine(scroller);
                UpdateHeaderRoom(scroller);
            }
        });
    }

    private ScrollViewer? _listScroller;

    /// <summary>Height of a row of the list (the ListBoxItem style in FilesPageView.axaml).</summary>
    private const double ListRowHeight = 24;

    private void OnListScrollChanged(object? sender, ScrollChangedEventArgs e)
    {
        if (sender is ScrollViewer scroller)
        {
            _headerShift.X = -scroller.Offset.X;
            _editVm?.PinActions(scroller.Offset.X, scroller.Viewport.Width);
            UpdateLockLine(scroller);
            UpdateHeaderRoom(scroller);
        }
    }

    /// <summary>
    /// The titles leave room at the right for the vertical scroll bar only while the bar shows (user report 2026-11-15: a fixed 16 px put
    /// "Actions" left of the icons when a few files need no bar). The room is what the bar takes from the list: the list minus its visible part.
    /// </summary>
    private void UpdateHeaderRoom(ScrollViewer scroller)
    {
        var room = Math.Max(0, FileList.Bounds.Width - scroller.Viewport.Width);
        if (Math.Abs(ColumnHeaderBar.Padding.Right - room) > 0.1)
        {
            ColumnHeaderBar.Padding = new Avalonia.Thickness(0, 0, room, 0);
        }
    }

    /// <summary>
    /// The dashed line runs down the list to the last file, or to the bottom of the visible part (decision M5-12). From the number of rows: the
    /// extent of the list is never smaller than its visible part. Called after every layout, so it grows as soon as files are added.
    /// </summary>
    private void UpdateLockLine(ScrollViewer scroller)
    {
        var rows = (FileList.ItemsSource as System.Collections.ICollection)?.Count ?? FileList.ItemCount;
        var height = Math.Clamp((rows * ListRowHeight) - scroller.Offset.Y, 0, scroller.Viewport.Height);
        if (Math.Abs(ListLockLine.EndPoint.Y - height) > 0.1)
        {
            ListLockLine.EndPoint = new Avalonia.Point(0, height);
            ListLockRightLine.EndPoint = new Avalonia.Point(0, height);
        }
    }

    private void OnFileListLayoutUpdated(object? sender, EventArgs e)
    {
        if (_listScroller is { } scroller)
        {
            UpdateLockLine(scroller);
        }
    }

    /// <summary>Remembers the title under the pointer and enables Lock Left, Lock Right and the Unlock columns items for it.</summary>
    private void OnTitlesContextRequested(object? sender, ContextRequestedEventArgs e)
    {
        _titleMenuColumn = e.TryGetPosition(ColumnHeader, out var point) ? ColumnHeader.ColumnAt(point) : null;
        var columns = (DataContext as FilesPageViewModel)?.Columns;
        var locked = columns?.Locked;
        var lockedRight = columns?.LockedRight;
        if (_lockHereItem is not null)
        {
            _lockHereItem.IsEnabled = _titleMenuColumn is { } column && column != locked;
        }

        if (_lockRightItem is not null)
        {
            // A column already locked at the right stays where it is (requests 6: Lock Right moves the column to the far right)
            var index = _titleMenuColumn is { } column && columns is not null ? columns.Visible.ToList().FindIndex(c => c.Column == column) : -1;
            _lockRightItem.IsEnabled = index >= 0 && !columns!.IsLockedRight(index);
        }

        if (_unlockItem is not null)
        {
            _unlockItem.Menu.IsEnabled = locked is not null || lockedRight is not null;
            _unlockItem.All.IsEnabled = _unlockItem.Menu.IsEnabled;
            _unlockItem.Left.IsEnabled = locked is not null;
            _unlockItem.Right.IsEnabled = lockedRight is not null;
        }
    }

    /// <summary>A title was dragged to another place (decision M5-12).</summary>
    private void OnColumnMoved(object? sender, (ListColumn Column, int VisibleIndex) move) =>
        (DataContext as FilesPageViewModel)?.MoveColumn(move.Column, move.VisibleIndex);

    private void OnColumnWidthsCommitted(object? sender, EventArgs e) => (DataContext as FilesPageViewModel)?.CommitColumnWidths();

    private void OnColumnFitRequested(object? sender, ListColumn column) => (DataContext as FilesPageViewModel)?.FitColumnToFiles(column, MeasureRowText);

    /// <summary>The width of a text as the rows draw it.</summary>
    private double MeasureRowText(string text, bool semiBold)
    {
        var typeface = new Avalonia.Media.Typeface(FileList.FontFamily, FileList.FontStyle, semiBold ? Avalonia.Media.FontWeight.SemiBold : FileList.FontWeight);
        using var layout = new Avalonia.Media.TextFormatting.TextLayout(text, typeface, FileList.FontSize, null);
        return layout.WidthIncludingTrailingWhitespace;
    }

    private void OnColumnClicked(object? sender, ListColumn column) => (DataContext as FilesPageViewModel)?.SortByColumn(column);

    private Avalonia.Vector _offsetBeforeRowsChange;

    private ScrollViewer? ListScroller => FileList.GetVisualDescendants().OfType<ScrollViewer>().FirstOrDefault();

    private void OnRowsChanging(object? sender, EventArgs e) => _offsetBeforeRowsChange = ListScroller?.Offset ?? default;

    /// <summary>Posted after the scroll the list itself posts to reach its selection.</summary>
    private void OnSelectionPutBack(object? sender, EventArgs e)
    {
        var offset = _offsetBeforeRowsChange;
        Avalonia.Threading.Dispatcher.UIThread.Post(
            () =>
            {
                if (ListScroller is { } scroller)
                {
                    scroller.Offset = offset;
                }
            },
            Avalonia.Threading.DispatcherPriority.Background);
    }

    private void OnFileListMenuClosed(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_renameAfterMenu)
        {
            _renameAfterMenu = false;
            Avalonia.Threading.Dispatcher.UIThread.Post(
                () => _editVm?.RenameSelectedCommand.Execute(null), Avalonia.Threading.DispatcherPriority.Background);
        }
    }

    private void OnListPointer(object? sender, PointerEventArgs e)
    {
        if (DataContext is FilesPageViewModel vm)
        {
            vm.ExtendCheckRange = e.KeyModifiers.HasFlag(KeyModifiers.Shift);
        }
    }

    private void OnListKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Source is TextBox)
        {
            return; // typing a new name
        }

        if (DataContext is FilesPageViewModel shiftVm && e.Key == Key.Space && e.KeyModifiers == KeyModifiers.Shift)
        {
            shiftVm.ToggleSelectedChecked(extendRange: true);
            e.Handled = true;
            return;
        }

        if (DataContext is not FilesPageViewModel vm || e.KeyModifiers != KeyModifiers.None)
        {
            return;
        }

        switch (e.Key)
        {
            case Key.Space:
                vm.ToggleSelectedChecked();
                e.Handled = true;
                break;
            case Key.Left when vm.SelectedRow?.IsExpandable == true:
                vm.SetSelectedExpanded(false);
                e.Handled = true;
                break;
            case Key.Right when vm.SelectedRow?.IsExpandable == true:
                vm.SetSelectedExpanded(true);
                e.Handled = true;
                break;
        }
    }

    private void OnSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not FilesPageViewModel vm)
        {
            return;
        }

        _dragStartY = e.GetPosition(Root).Y;
        _dragStartHeight = vm.ConversionPanelHeight;
        e.Pointer.Capture(SplitterHandle);
        e.Handled = true;
    }

    /// <summary>Pure view behaviour: the new height goes to the view model, which stores it in settings.</summary>
    private void OnSplitterMoved(object? sender, PointerEventArgs e)
    {
        if (_dragStartY is not { } startY || DataContext is not FilesPageViewModel vm)
        {
            return;
        }

        var max = Math.Max(UiSettings.MinConversionPanelHeight, Root.Bounds.Height - ConversionHeader.Bounds.Height - MinListHeight);
        var height = _dragStartHeight + (startY - e.GetPosition(Root).Y);
        vm.ConversionPanelHeight = Math.Round(Math.Clamp(height, UiSettings.MinConversionPanelHeight, max));
    }
}
