using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The text of a menu item's shortcut column. Avalonia prints <c>InputGesture="Enter"</c> as "Return" (Key.Enter and Key.Return are one
/// value); this attached text replaces it and keeps the column alignment.
/// </summary>
public static class MenuGesture
{
    public static readonly AttachedProperty<string?> TextProperty =
        AvaloniaProperty.RegisterAttached<MenuItem, MenuItem, string?>("Text");

    static MenuGesture() => TextProperty.Changed.AddClassHandler<MenuItem>(OnTextChanged);

    public static string? GetText(MenuItem item) => item.GetValue(TextProperty);

    public static void SetText(MenuItem item, string? value) => item.SetValue(TextProperty, value);

    private static void OnTextChanged(MenuItem item, AvaloniaPropertyChangedEventArgs e)
    {
        item.TemplateApplied -= OnTemplateApplied;
        item.TemplateApplied += OnTemplateApplied;
    }

    private static void OnTemplateApplied(object? sender, TemplateAppliedEventArgs e)
    {
        if (sender is MenuItem item && e.NameScope.Find<TextBlock>("PART_InputGestureText") is { } text)
        {
            text.Text = GetText(item);
        }
    }
}
