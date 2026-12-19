using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input.Platform;
using Avalonia.VisualTree;

namespace SeekAndDecode.App.Views;

/// <summary>
/// Right click on any text of a window offers Copy (spec/20). Controls with a menu of their own (the file list, the column titles, text
/// boxes) handle the request first, and the caption of a button or a menu is not a text the user reads as a value.
/// </summary>
public static class CopyTextMenu
{
    /// <summary>Listens on the whole window. <paramref name="copyFailed"/> gets the error when the clipboard refuses the text.</summary>
    public static void Attach(Window window, Action<Exception> copyFailed)
    {
        ArgumentNullException.ThrowIfNull(window);
        window.AddHandler(Control.ContextRequestedEvent, (_, e) =>
        {
            if (e.Source is Control source && TextOf(source) is { } text)
            {
                Open(source, text, copyFailed);
                e.Handled = true;
            }
        });
    }

    /// <summary>The text this control offers to copy, or null when it offers none.</summary>
    public static string? TextOf(Control control)
    {
        ArgumentNullException.ThrowIfNull(control);
        if (control is not TextBlock block || control.FindAncestorOfType<Button>() is not null || control.FindAncestorOfType<MenuItem>() is not null
            || control.FindAncestorOfType<ToggleSwitch>() is not null || control.FindAncestorOfType<ComboBox>() is not null
            || control.FindAncestorOfType<TextBox>() is not null || control.FindAncestorOfType<TabStrip>() is not null)
        {
            return null;
        }

        var text = block.Text ?? block.Inlines?.Text;
        return string.IsNullOrWhiteSpace(text) ? null : text;
    }

    /// <summary>Puts the text on the clipboard; returns the error instead of throwing, as the clipboard may be locked by another program.</summary>
    public static async Task<Exception?> CopyAsync(TopLevel? topLevel, string text)
    {
#pragma warning disable CA1031 // The clipboard of Windows can fail in many ways: the user gets a message, never a crash
        try
        {
            if (topLevel?.Clipboard is not { } clipboard)
            {
                return new InvalidOperationException("The clipboard is not available.");
            }

            await clipboard.SetTextAsync(text);
            return null;
        }
        catch (Exception ex)
        {
            return ex;
        }
#pragma warning restore CA1031
    }

    /// <summary>The last menu opened by a right click on a text (tests).</summary>
    internal static ContextMenu? LastOpened { get; private set; }

    private static void Open(Control target, string text, Action<Exception> copyFailed)
    {
        var item = new MenuItem { Header = "Copy" };
        item.Click += async (_, _) =>
        {
            if (await CopyAsync(TopLevel.GetTopLevel(target), text) is { } error)
            {
                copyFailed(error);
            }
        };
        var menu = new ContextMenu { Items = { item } };
        LastOpened = menu;
        menu.Open(target);
    }
}
