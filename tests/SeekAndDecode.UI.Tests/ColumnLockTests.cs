using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Shapes;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.UI.Tests;

/// <summary>Column titles dragged to another place, Lock here, the dashed line and the locked part of the rows (decision M5-12).</summary>
public class ColumnLockTests
{
    private static TestHost Sample(int files = 2, int width = 900)
    {
        var host = new TestHost();
        host.Window.Width = width;
        host.Window.Height = 700;
        host.Window.Show();
        for (var i = 0; i < files; i++)
        {
            var path = $@"D:\M\clip{i:00}.mp4";
            host.Lister.File(path, 5000 + i);
            host.Prober.Results[path] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "H.264", Width = 1920, Height = 1080 };
        }

        host.Import(@"D:\M");
        host.SettleAnalysis();
        foreach (var choice in host.ViewModel.Files.ColumnChoices)
        {
            choice.IsVisible = true;
        }

        Settle(host);
        return host;
    }

    private static void Settle(TestHost host)
    {
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
    }

    private static T Named<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static ColumnHeaderPanel Header(TestHost host) => host.Window.GetVisualDescendants().OfType<ColumnHeaderPanel>().Single();

    private static TextBlock Title(TestHost host, ListColumn column) =>
        Header(host).Children.OfType<TextBlock>().First(t => t.Tag is ListColumn c && c == column);

    private static ScrollViewer Scroller(TestHost host) => Named<ListBox>(host, "FileList").GetVisualDescendants().OfType<ScrollViewer>().First();

    private static RowCellsPanel Row(TestHost host, string name) =>
        Named<ListBox>(host, "FileList").GetVisualDescendants().OfType<RowCellsPanel>().First(p => (p.DataContext as FileRowViewModel)?.Name == name);

    private static Control Cell(TestHost host, string row, ListColumn column)
    {
        var panel = Row(host, row);
        return column == ListColumn.Name ? panel.NameCell! : panel.Children.OfType<TextBlock>().First(c => panel.ColumnOf(c) == column);
    }

    /// <summary>Where a control is drawn in the window (transforms included).</summary>
    private static double ScreenX(TestHost host, Visual control) => control.TranslatePoint(default, host.Window)!.Value.X;

    private static Point Center(TestHost host, Control control) =>
        control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;

    private static void LockHere(TestHost host, ListColumn column)
    {
        var point = Center(host, Title(host, column));
        host.Window.MouseMove(point);
        host.Window.MouseDown(point, MouseButton.Right);
        host.Window.MouseUp(point, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        var menu = Named<Border>(host, "ColumnHeaderArea").ContextMenu!;
        var item = menu.ItemsSource!.OfType<MenuItem>().First(i => i.Name == "LockHereMenuItem");
        Assert.True(item.IsEnabled);
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Settle(host);
    }

    private static void ScrollTo(TestHost host, double x)
    {
        var scroller = Scroller(host);
        scroller.Offset = new Vector(x, scroller.Offset.Y);
        Settle(host);
    }

    private static ListColumn[] Order(TestHost host) => [.. host.ViewModel.Files.Columns.Visible.Select(c => c.Column)];

    [AvaloniaFact]
    public void Lock_here_keeps_the_check_boxes_and_the_locked_columns_in_place_while_the_others_scroll()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        LockHere(host, ListColumn.Extension);

        Assert.Equal(ListColumn.Extension, files.Columns.Locked);
        Assert.Equal(ListColumn.Extension, host.Settings.Current.Ui.LockedColumn);
        Assert.True(files.HasLockedColumns);
        var lockedWidth = files.Columns.Visible.Take(2).Sum(c => c.Width);
        Assert.Equal(ColumnsLayout.CheckWidth + lockedWidth, files.LockLineX);

        var check = Named<CheckBox>(host, "RowCheck");
        var before = (Check: ScreenX(host, check), Name: ScreenX(host, Cell(host, "clip00.mp4", ListColumn.Name)),
            Ext: ScreenX(host, Cell(host, "clip00.mp4", ListColumn.Extension)), Codec: ScreenX(host, Cell(host, "clip00.mp4", ListColumn.VideoCodec)),
            ExtTitle: ScreenX(host, Title(host, ListColumn.Extension)), CodecTitle: ScreenX(host, Title(host, ListColumn.VideoCodec)));

        ScrollTo(host, 200);
        Assert.Equal(200, Scroller(host).Offset.X);
        Assert.Equal(before.Check, ScreenX(host, check), 1);
        Assert.Equal(before.Name, ScreenX(host, Cell(host, "clip00.mp4", ListColumn.Name)), 1);
        Assert.Equal(before.Ext, ScreenX(host, Cell(host, "clip00.mp4", ListColumn.Extension)), 1);
        Assert.Equal(before.ExtTitle, ScreenX(host, Title(host, ListColumn.Extension)), 1);
        Assert.Equal(before.Codec - 200, ScreenX(host, Cell(host, "clip00.mp4", ListColumn.VideoCodec)), 1);
        Assert.Equal(before.CodecTitle - 200, ScreenX(host, Title(host, ListColumn.VideoCodec)), 1);

        // A cell that scrolled under the locked area is covered: a click there lands on the locked part, not on it
        var codecCell = Cell(host, "clip00.mp4", ListColumn.VideoCodec);
        var underLock = new Point(ScreenX(host, codecCell) + 5, Center(host, codecCell).Y);
        Assert.True(underLock.X < ScreenX(host, check) + ColumnsLayout.CheckWidth + lockedWidth);
        var hit = host.Window.InputHitTest(underLock) as Visual;
        Assert.NotNull(hit);
        Assert.False(ReferenceEquals(hit, codecCell));
    }

    [AvaloniaFact]
    public void The_dashed_line_runs_from_the_titles_to_the_last_file_and_grows_with_the_list()
    {
        var host = Sample(files: 2);
        var line = Named<Line>(host, "ListLockLine");
        Assert.False(line.IsEffectivelyVisible);
        LockHere(host, ListColumn.Name);
        Assert.True(line.IsEffectivelyVisible);
        Assert.True(Named<Line>(host, "HeaderLockLine").IsEffectivelyVisible);

        // The folder row and two files: three rows of 24 px
        var scroller = Scroller(host);
        Assert.True(Math.Abs((3 * 24) - line.EndPoint.Y) < 1, $"line {line.EndPoint.Y}, extent {scroller.Extent}, viewport {scroller.Viewport}, offset {scroller.Offset}");
        Assert.Equal(host.ViewModel.Files.LockLineX, Canvas.GetLeft(line));

        for (var i = 2; i < 5; i++)
        {
            host.Lister.File($@"D:\M\more{i}.mp4", 100);
        }

        host.Import(@"D:\M");
        host.SettleAnalysis();
        Settle(host);
        Assert.Equal(host.ViewModel.Files.Rows.Count * 24, line.EndPoint.Y, 1);

        // A long list: the line stops at the bottom of the visible part
        var many = Sample(files: 60);
        LockHere(many, ListColumn.Name);
        var longLine = Named<Line>(many, "ListLockLine");
        Assert.Equal(Scroller(many).Viewport.Height, longLine.EndPoint.Y, 1);
    }

    [AvaloniaFact]
    public void A_title_dragged_to_the_left_of_the_line_moves_its_column_into_the_locked_area_and_is_saved()
    {
        var host = Sample(width: 1400);
        var files = host.ViewModel.Files;
        LockHere(host, ListColumn.Extension);
        var codecTitle = Title(host, ListColumn.VideoCodec);
        var extTitle = Title(host, ListColumn.Extension);

        // Drag Video codec onto the boundary between Name and Extension
        var start = Center(host, codecTitle);
        var target = new Point(ScreenX(host, extTitle) + 3, start.Y);
        host.Window.MouseMove(start);
        host.Window.MouseDown(start, MouseButton.Left);
        host.Window.MouseMove(new Point(start.X - 20, start.Y), RawInputModifiers.LeftMouseButton);
        host.Window.MouseMove(target, RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1, Header(host).DropIndex);
        host.Window.MouseUp(target, MouseButton.Left);
        Settle(host);

        Assert.Equal([ListColumn.Name, ListColumn.VideoCodec, ListColumn.Extension], Order(host).Take(3));
        Assert.Equal(ListColumn.Extension, files.Columns.Locked);
        Assert.Equal(3, files.Columns.LockedCount);
        Assert.Equal(ListColumn.VideoCodec, host.Settings.Current.Ui.Columns.Where(c => c.Visible).Select(c => c.Column).ElementAt(1));
        Assert.Null(files.Sort); // a drag is not a click on the title
        Assert.Equal(-1, Header(host).DropIndex);

        // The row follows: Video codec is drawn between Name and Extension
        Assert.True(ScreenX(host, Cell(host, "clip00.mp4", ListColumn.VideoCodec)) < ScreenX(host, Cell(host, "clip00.mp4", ListColumn.Extension)));

        // Copy row follows the order shown
        var row = files.Rows.First(r => r.Name == "clip00.mp4");
        Assert.StartsWith("clip00.mp4\tH.264\tmp4", files.RowAsText(row), StringComparison.Ordinal);

        // A plain click still sorts
        var click = Center(host, Title(host, ListColumn.Resolution));
        host.Window.MouseDown(click, MouseButton.Left);
        host.Window.MouseUp(click, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(ListColumn.Resolution, files.Sort?.Column);
    }

    [AvaloniaFact]
    public void Moving_or_hiding_the_locked_column_and_unlock_and_reset()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        LockHere(host, ListColumn.Extension);
        var second = Order(host)[2];

        // The locked column itself moved to the end: the line stays after two columns
        files.MoveColumn(ListColumn.Extension, files.Columns.Visible.Count);
        Settle(host);
        Assert.Equal(ListColumn.Extension, Order(host)[^1]);
        Assert.Equal(second, files.Columns.Locked);
        Assert.Equal(2, files.Columns.LockedCount);

        // Hidden: the lock passes to the column at its left
        files.ColumnChoices.Single(c => c.Column == second).IsVisible = false;
        Settle(host);
        Assert.Equal(ListColumn.Name, files.Columns.Locked);
        Assert.Equal(ListColumn.Name, host.Settings.Current.Ui.LockedColumn);

        // Unlock columns
        var menu = Named<Border>(host, "ColumnHeaderArea").ContextMenu!;
        var point = Center(host, Title(host, ListColumn.Name));
        host.Window.MouseDown(point, MouseButton.Right);
        host.Window.MouseUp(point, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        var lockHere = menu.ItemsSource!.OfType<MenuItem>().First(i => i.Name == "LockHereMenuItem");
        var unlock = MenuItems(menu).First(i => i.Name == "UnlockAllMenuItem");
        Assert.False(lockHere.IsEnabled); // already locked here
        Assert.True(unlock.IsEnabled);
        unlock.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Settle(host);
        Assert.Null(files.Columns.Locked);
        Assert.False(files.HasLockedColumns);
        Assert.Null(host.Settings.Current.Ui.LockedColumn);

        // Reset columns: starting order and no lock
        files.LockColumns(ListColumn.Extension);
        Assert.Equal(ListColumn.Extension, files.Columns.Locked);
        files.ResetColumnsCommand.Execute(null);
        Settle(host);
        Assert.Equal(ListColumns.Defaults.Where(c => c.Visible).Select(c => c.Column), Order(host));
        Assert.Null(files.Columns.Locked);
        Assert.Null(host.Settings.Current.Ui.LockedColumn);
    }

    [AvaloniaFact]
    public void The_order_and_the_lock_come_back_from_the_settings()
    {
        var host = Sample();
        host.ViewModel.Files.MoveColumn(ListColumn.Size, 0);
        LockHere(host, ListColumn.Size);
        var saved = host.Settings.Current.Ui;

        var next = new TestHost(savedSettings: s => s with { Ui = saved });
        Assert.Equal(ListColumn.Size, next.ViewModel.Files.Columns.Visible[0].Column);
        Assert.Equal(ListColumn.Size, next.ViewModel.Files.Columns.Locked);
    }

    /// <summary>The items of the title menu and of its submenus (Unlock columns).</summary>
    private static IEnumerable<MenuItem> MenuItems(ContextMenu menu) =>
        menu.ItemsSource!.OfType<MenuItem>().SelectMany(i => (i.ItemsSource?.OfType<MenuItem>() ?? []).Prepend(i));

    private static void ClickTitleMenu(TestHost host, ListColumn column, string item)
    {
        var point = Center(host, Title(host, column));
        host.Window.MouseMove(point);
        host.Window.MouseDown(point, MouseButton.Right);
        host.Window.MouseUp(point, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        var menu = Named<Border>(host, "ColumnHeaderArea").ContextMenu!;
        var menuItem = MenuItems(menu).First(i => i.Name == item);
        Assert.True(menuItem.IsEnabled);
        menuItem.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        Settle(host);
    }

    private static Border RowActions(TestHost host, string row) =>
        Named<ListBox>(host, "FileList").GetVisualDescendants().OfType<Border>().First(b => b.Name == "RowActions" && (b.DataContext as FileRowViewModel)?.Name == row);

    [AvaloniaFact]
    public void Lock_right_keeps_the_last_columns_next_to_actions_while_the_others_scroll_and_both_locks_go_together()
    {
        var host = Sample(width: 1100); // room for the titles between the locked columns and the six row actions
        var files = host.ViewModel.Files;
        var visible = files.Columns.Visible;
        var (first, second) = (visible[^1].Column, visible[^2].Column);
        ClickTitleMenu(host, ListColumn.Extension, "LockHereMenuItem");

        // The last titles are out of view at the right: Lock Right on the title under the pointer needs it in view. The last column is
        // already at the far right; the one before it then moves to the far right and joins the lock, at its right (requests 6)
        ScrollTo(host, Scroller(host).Extent.Width);
        ClickTitleMenu(host, first, "LockRightMenuItem");
        Assert.Equal(first, files.Columns.LockedRight);
        Assert.Equal(1, files.Columns.LockedRightCount);
        ClickTitleMenu(host, second, "LockRightMenuItem");
        Assert.Equal([first, second], files.Columns.Visible.TakeLast(2).Select(c => c.Column));
        var (lastButOne, last) = (first, second);
        Assert.Equal(lastButOne, files.Columns.LockedRight);
        Assert.Equal(2, files.Columns.LockedRightCount);
        Assert.Equal(lastButOne, host.Settings.Current.Ui.LockedRightColumn);
        Assert.Equal(ListColumn.Extension, files.Columns.Locked); // both at once (decision R5-2)
        Assert.True(files.HasLockedRightColumns);

        // From the start of the list to its end, the locked columns stay just left of Actions; the others scroll under them
        foreach (var offset in new[] { 0d, 200d, Scroller(host).Extent.Width })
        {
            ScrollTo(host, offset);
            var actionsX = ScreenX(host, RowActions(host, "clip00.mp4"));
            var cell = Cell(host, "clip00.mp4", last);
            Assert.Equal(actionsX, ScreenX(host, cell) + cell.Bounds.Width, 1);
            var title = Title(host, last);
            Assert.Equal(ScreenX(host, cell), ScreenX(host, title), 1);
            var lineX = ScreenX(host, Named<Line>(host, "HeaderLockRightLine"));
            Assert.Equal(ScreenX(host, Cell(host, "clip00.mp4", lastButOne)), lineX, 1);
            Assert.True(ScreenX(host, Cell(host, "clip00.mp4", ListColumn.Extension)) < lineX); // the left lock stays as well
        }

        ScrollTo(host, 0);
        var codec = Cell(host, "clip00.mp4", ListColumn.VideoCodec);
        var codecX = ScreenX(host, codec);
        ScrollTo(host, 100);
        Assert.Equal(codecX - 100, ScreenX(host, Cell(host, "clip00.mp4", ListColumn.VideoCodec)), 1);

        // Unlock columns takes off both; before that, both come back from the settings
        var saved = host.Settings.Current.Ui;
        ClickTitleMenu(host, ListColumn.Name, "UnlockAllMenuItem");
        Assert.Null(files.Columns.Locked);
        Assert.Null(files.Columns.LockedRight);
        Assert.False(files.HasLockedRightColumns);
        Assert.Null(host.Settings.Current.Ui.LockedRightColumn);

        var next = new TestHost(savedSettings: s => s with { Ui = saved });
        Assert.Equal(lastButOne, next.ViewModel.Files.Columns.LockedRight);
        Assert.Equal(ListColumn.Extension, next.ViewModel.Files.Columns.Locked);
    }

    [AvaloniaFact]
    public void Lock_right_moves_the_column_to_the_far_right_and_unlock_left_or_right_takes_off_one_lock()
    {
        var host = Sample(width: 1000); // the title of Video codec clear of the Actions column (seven icons)
        var files = host.ViewModel.Files;
        var last = files.Columns.Visible[^1].Column;
        ClickTitleMenu(host, ListColumn.Extension, "LockHereMenuItem");

        // Requests 6: Lock Right moves the column to the far right, then locks it
        ClickTitleMenu(host, ListColumn.VideoCodec, "LockRightMenuItem");
        Assert.Equal(ListColumn.VideoCodec, files.Columns.Visible[^1].Column);
        Assert.Equal(last, files.Columns.Visible[^2].Column);
        Assert.Equal(ListColumn.VideoCodec, files.Columns.LockedRight);
        Assert.Equal(1, files.Columns.LockedRightCount);
        Assert.Contains(host.Settings.Current.Ui.Columns, c => c.Column == ListColumn.VideoCodec);
        Assert.Equal(ListColumn.VideoCodec, host.Settings.Current.Ui.Columns.Where(c => c.Visible).Last().Column);

        // A column already locked at the right cannot be locked again; the submenu has all, left and right
        ScrollTo(host, Scroller(host).Extent.Width);
        var point = Center(host, Title(host, ListColumn.VideoCodec));
        host.Window.MouseDown(point, MouseButton.Right);
        host.Window.MouseUp(point, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
        var menu = Named<Border>(host, "ColumnHeaderArea").ContextMenu!;
        Assert.False(MenuItems(menu).First(i => i.Name == "LockRightMenuItem").IsEnabled);
        Assert.Equal(["Unlock all", "Unlock left", "Unlock right"], MenuItems(menu).First(i => i.Name == "UnlockColumnsMenuItem").ItemsSource!.OfType<MenuItem>().Select(i => i.Header));
        menu.Close();
        Dispatcher.UIThread.RunJobs();

        ClickTitleMenu(host, ListColumn.Name, "UnlockRightMenuItem");
        Assert.Null(files.Columns.LockedRight);
        Assert.Equal(ListColumn.Extension, files.Columns.Locked);
        Assert.Equal(ListColumn.VideoCodec, files.Columns.Visible[^1].Column); // unlocking does not move it back

        ScrollTo(host, Scroller(host).Extent.Width);
        ClickTitleMenu(host, ListColumn.VideoCodec, "LockRightMenuItem");
        ScrollTo(host, 0);
        ClickTitleMenu(host, ListColumn.Name, "UnlockLeftMenuItem");
        Assert.Null(files.Columns.Locked);
        Assert.Equal(ListColumn.VideoCodec, files.Columns.LockedRight);
        Assert.Null(host.Settings.Current.Ui.LockedColumn);
        Assert.Equal(ListColumn.VideoCodec, host.Settings.Current.Ui.LockedRightColumn);
    }
}
