using Avalonia.Controls;
using Avalonia.Data;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

/// <summary>The list of columns (spec/40): View > Columns and the right click on a column title show the same items.</summary>
public static class ColumnsMenu
{
    public const string LockHereText = "Lock Left";
    public const string LockHereTip = "This column and the ones at its left stay in place when the list scrolls sideways";
    public const string LockRightText = "Lock Right";
    public const string LockRightTip = "This column and the ones at its right stay at the right edge, next to Actions, when the list scrolls sideways";
    public const string UnlockText = "Unlock columns";

    /// <summary>New items each time, as a menu item belongs to one menu only. The menu stays open so several columns can be switched in one go.</summary>
    public static List<object> Build(FilesPageViewModel files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var items = new List<object>();
        foreach (var choice in files.ColumnChoices)
        {
            var item = new MenuItem { Header = choice.Title, ToggleType = MenuItemToggleType.CheckBox, StaysOpenOnClick = true, DataContext = choice };
            item.Bind(MenuItem.IsCheckedProperty, new Binding(nameof(choice.IsVisible)) { Mode = BindingMode.TwoWay });
            items.Add(item);
        }

        items.Add(new Separator());
        items.Add(new MenuItem { Header = "Reset columns", Command = files.ResetColumnsCommand });
        return items;
    }

    /// <summary>
    /// The right click on a column title (decisions M5-12, R5-2, requests 6): Lock Left, Lock Right and the Unlock columns submenu (Unlock all,
    /// Unlock left, Unlock right) first, then the columns. <paramref name="lockHere"/> and <paramref name="lockRight"/> act on the title under the
    /// pointer; the page enables them and the items of <paramref name="unlock"/>.
    /// </summary>
    public static List<object> BuildForTitles(FilesPageViewModel files, out MenuItem lockHere, out MenuItem lockRight, out UnlockItems unlock)
    {
        ArgumentNullException.ThrowIfNull(files);
        lockHere = new MenuItem { Name = "LockHereMenuItem", Header = LockHereText, [ToolTip.TipProperty] = LockHereTip };
        lockRight = new MenuItem { Name = "LockRightMenuItem", Header = LockRightText, [ToolTip.TipProperty] = LockRightTip };
        var all = new MenuItem { Name = "UnlockAllMenuItem", Header = "Unlock all", [ToolTip.TipProperty] = "Both locks go" };
        var left = new MenuItem { Name = "UnlockLeftMenuItem", Header = "Unlock left", [ToolTip.TipProperty] = "The columns locked at the left scroll again" };
        var right = new MenuItem { Name = "UnlockRightMenuItem", Header = "Unlock right", [ToolTip.TipProperty] = "The columns locked at the right scroll again" };
        all.Click += (_, _) => files.UnlockColumns();
        left.Click += (_, _) => files.LockColumns(null);
        right.Click += (_, _) => files.LockColumnsRight(null);
        var parent = new MenuItem { Name = "UnlockColumnsMenuItem", Header = UnlockText, ItemsSource = new[] { all, left, right } };
        unlock = new UnlockItems(parent, all, left, right);
        var items = new List<object> { lockHere, lockRight, parent, new Separator() };
        items.AddRange(Build(files));
        return items;
    }
}

/// <summary>The Unlock columns submenu and its three items.</summary>
public sealed record UnlockItems(MenuItem Menu, MenuItem All, MenuItem Left, MenuItem Right);
