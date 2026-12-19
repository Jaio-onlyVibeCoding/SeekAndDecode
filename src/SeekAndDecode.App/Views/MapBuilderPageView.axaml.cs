using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

public partial class MapBuilderPageView : UserControl
{
    public MapBuilderPageView()
    {
        InitializeComponent();

        // A selected display row scrolls the table itself, never the whole page.
        DisplaysList.AddHandler(RequestBringIntoViewEvent, (_, e) => e.Handled = true);

        // A click on the empty part of the table clears the selection (user 2026-11-11). Fields of a row that is not selected do not take the click
        // (IsHitTestVisible follows IsSelected), so the first click on a row selects it and the second edits the value; check boxes work at once.
        DisplaysList.AddHandler(PointerPressedEvent, OnTablePressed, handledEventsToo: true);

        // Tab goes from field to field (decision M5b-6): a field reached in another row selects that row, so the preview follows the keyboard.
        DisplaysList.AddHandler(GotFocusEvent, OnFieldFocused, RoutingStrategies.Bubble, handledEventsToo: true);
    }

    private void OnTablePressed(object? sender, PointerPressedEventArgs e)
    {
        if (e.Source is Visual source && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is null
            && source.FindAncestorOfType<Avalonia.Controls.Primitives.ScrollBar>(includeSelf: true) is null
            && DataContext is MapBuilderPageViewModel page && e.GetCurrentPoint(DisplaysList).Properties.IsLeftButtonPressed)
        {
            page.Display.SelectedDisplay = null;
        }
    }

    private void OnFieldFocused(object? sender, FocusChangedEventArgs e)
    {
        if (e.NavigationMethod == NavigationMethod.Tab && e.Source is Visual source
            && source.FindAncestorOfType<ListBoxItem>(includeSelf: true) is { DataContext: DisplayRowViewModel row }
            && DataContext is MapBuilderPageViewModel page && !ReferenceEquals(page.Display.SelectedDisplay, row))
        {
            page.Display.SelectedDisplay = row;
        }
    }
}
