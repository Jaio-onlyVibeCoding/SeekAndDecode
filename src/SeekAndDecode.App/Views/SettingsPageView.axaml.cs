using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;

namespace SeekAndDecode.App.Views;

public partial class SettingsPageView : UserControl
{
    public SettingsPageView()
    {
        InitializeComponent();
        NetworkTimeoutBox.TextConverter = new HalfStepTextConverter();
    }

    /// <summary>Back on the page: the place it showed when it was left, once the sections are measured (decision M6-7).</summary>
    protected override void OnAttachedToVisualTree(VisualTreeAttachmentEventArgs e)
    {
        base.OnAttachedToVisualTree(e);
        if (DataContext is ViewModels.SettingsPageViewModel { ScrollOffset: > 0 } page)
        {
            var offset = page.ScrollOffset;
            Dispatcher.UIThread.Post(() => SettingsScroller.Offset = new Vector(SettingsScroller.Offset.X, offset), DispatcherPriority.Background);
        }
    }

    protected override void OnDetachedFromVisualTree(VisualTreeAttachmentEventArgs e)
    {
        if (DataContext is ViewModels.SettingsPageViewModel page)
        {
            page.ScrollOffset = SettingsScroller.Offset.Y;
        }

        base.OnDetachedFromVisualTree(e);
    }

    /// <summary>The menu at the right: opens the section when it is collapsed and brings its card to the top of the page.</summary>
    private void OnJumpClick(object? sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: string cardName } || this.FindControl<Border>(cardName) is not { } card)
        {
            return;
        }

        if (card.Child is Expander section)
        {
            section.IsExpanded = true;
        }

        // After the layout: a section that just opened changes the height of the page
        Dispatcher.UIThread.Post(() =>
        {
            if (card.TranslatePoint(default, SettingsScroller) is { } top)
            {
                SettingsScroller.Offset = new Vector(SettingsScroller.Offset.X, Math.Max(0, SettingsScroller.Offset.Y + top.Y - 12));
            }
        }, DispatcherPriority.Background);
    }
}
