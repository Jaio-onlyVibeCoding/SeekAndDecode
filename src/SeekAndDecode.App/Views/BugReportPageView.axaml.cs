using Avalonia.Controls;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

public partial class BugReportPageView : UserControl
{
    public BugReportPageView() => InitializeComponent();

    /// <summary>Copies the full report text (same as the saved file) so it can be pasted into a message.</summary>
    private async void OnCopyClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (DataContext is not BugReportPageViewModel vm || TopLevel.GetTopLevel(this)?.Clipboard is not { } clipboard)
            {
                return;
            }

            var text = await vm.BuildForCopyAsync();
            if (text is not null)
            {
                await clipboard.SetTextAsync(text);
                vm.NoteCopied();
            }
        }
        catch (Exception ex)
        {
            (DataContext as BugReportPageViewModel)?.NoteCopyFailed(ex);
        }
    }

    private async void OnCopyAddressClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (DataContext is BugReportPageViewModel vm && TopLevel.GetTopLevel(this)?.Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(BugReportPageViewModel.DeveloperEmail);
                vm.NoteAddressCopied();
            }
        }
        catch (Exception ex)
        {
            (DataContext as BugReportPageViewModel)?.NoteAddressCopyFailed(ex);
        }
    }
}
