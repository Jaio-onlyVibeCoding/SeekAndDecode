using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Input.Platform;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.App.Views;

/// <summary>The Timecoder page (spec/58): the fields, and the Render Queue panel shared with the Files page (spec/20).</summary>
public partial class TimecoderPageView : UserControl
{
    /// <summary>The fields keep at least this much room above the queue panel.</summary>
    private const double MinFieldsHeight = 160;

    private double? _dragStartY;
    private double _dragStartHeight;

    public TimecoderPageView()
    {
        InitializeComponent();
        SplitterHandle.PointerPressed += OnSplitterPressed;
        SplitterHandle.PointerMoved += OnSplitterMoved;
        SplitterHandle.PointerReleased += (_, _) => _dragStartY = null;
        SplitterHandle.PointerCaptureLost += (_, _) => _dragStartY = null;

        // Read tab: a file dropped on its card is opened (spec/58 "Read tab")
        ReadDropZone.AddHandler(DragDrop.DragOverEvent, OnReadDragOver);
        ReadDropZone.AddHandler(DragDrop.DropEvent, OnReadDrop);

        // A folder that was not there may exist now (created in Explorer, share back): ask again when the field is left
        OutputFolderBox.LostFocus += (_, _) => (DataContext as TimecoderPageViewModel)?.RecheckFolder();

        // A timecode field left shows its full form ("1000000" -> "01:00:00:00", spec/58)
        foreach (var box in new[] { StartBox, DurationBox, EndBox, BatchOffsetBox })
        {
            box.LostFocus += OnTimecodeFieldLeft;
            box.KeyDown += (_, e) =>
            {
                if (e.Key == Key.Enter)
                {
                    (DataContext as TimecoderPageViewModel)?.TidyTimecodeFields();
                }
            };
        }
    }

    private void OnReadDragOver(object? sender, DragEventArgs e)
    {
        e.DragEffects = e.DataTransfer.Contains(DataFormat.File) && (DataContext as TimecoderPageViewModel)?.Read.IsReading != true
            ? DragDropEffects.Copy : DragDropEffects.None;
        e.Handled = true;
    }

    private async void OnReadDrop(object? sender, DragEventArgs e)
    {
        e.Handled = true;
        try
        {
            if (DataContext is TimecoderPageViewModel { Read.IsReading: false } vm
                && FilesPageView.DroppedPaths(e.DataTransfer).FirstOrDefault(p => !Directory.Exists(p)) is { } path)
            {
                await vm.Read.OpenAsync(path);
            }
        }
        catch (Exception ex)
        {
            (DataContext as TimecoderPageViewModel)?.Read.NoteCopyFailed(ex);
        }
    }

    /// <summary>Copy report (decision M5d2-2): the whole result as text on the clipboard.</summary>
    private async void OnCopyReportClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not TimecoderPageViewModel vm)
        {
            return;
        }

        try
        {
            if (vm.Read.ReportText is { } text && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(text);
                vm.Read.NoteCopied();
            }
        }
        catch (Exception ex)
        {
            vm.Read.NoteCopyFailed(ex);
        }
    }

    private void OnTimecodeFieldLeft(object? sender, RoutedEventArgs e) => (DataContext as TimecoderPageViewModel)?.TidyTimecodeFields();

    private void OnSplitterPressed(object? sender, PointerPressedEventArgs e)
    {
        if (DataContext is not TimecoderPageViewModel vm)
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
        if (_dragStartY is not { } startY || DataContext is not TimecoderPageViewModel vm)
        {
            return;
        }

        var max = Math.Max(UiSettings.MinConversionPanelHeight, Root.Bounds.Height - ConversionHeader.Bounds.Height - MinFieldsHeight);
        var height = _dragStartHeight + (startY - e.GetPosition(Root).Y);
        vm.Queue.ConversionPanelHeight = Math.Round(Math.Clamp(height, UiSettings.MinConversionPanelHeight, max));
    }
}
