using System.Diagnostics;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.LogicalTree;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.Views;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// Scrolling the Files list and opening folders (user report 2026-11-15, batch 2: slow vertical scrolling with the wheel and the bar with
/// 215 files on a share, and Open all folders blocking the app). The rows are FixedRowsPanel rows whose controls are built once and kept.
/// </summary>
public class ListScrollTests
{
    private const double RowHeight = 24;

    private static TestHost Share(int files = 215, int folders = 6)
    {
        var host = new TestHost();
        host.Window.Width = 1900;
        host.Window.Height = 1300;
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        for (var i = 0; i < files; i++)
        {
            host.Lister.File($@"\\Server\Projects\Show\objects\Folder{i % folders}\image_{i:000}_v02.png", 1_000_000 + i);
        }

        host.Import(@"\\Server\Projects\Show");
        host.Settle();
        host.Window.UpdateLayout();
        return host;
    }

    private static ListBox List(TestHost host) => host.Window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FileList");

    private static ScrollViewer Scroller(TestHost host) => List(host).GetVisualDescendants().OfType<ScrollViewer>().First();

    private static void Layout(TestHost host)
    {
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
    }

    /// <summary>Every row shown holds the file of its place, at its place, once; the rows cover the visible part of the list.</summary>
    private static void AssertRowsMatch(TestHost host, string when)
    {
        var list = List(host);
        var rows = host.ViewModel.Files.Rows;
        var scroller = Scroller(host);
        var shown = list.GetRealizedContainers().Where(c => c.IsVisible).ToList();
        var seen = new HashSet<object>();
        foreach (var container in shown)
        {
            var index = list.IndexFromContainer(container);
            Assert.True(index >= 0 && index < rows.Count, $"{when}: a row has index {index}");
            Assert.Same(rows[index], container.DataContext);
            Assert.True(seen.Add(container.DataContext!), $"{when}: {rows[index].Name} is shown twice");
            Assert.Equal(index * RowHeight, container.Bounds.Y, 0.5);
        }

        var firstVisible = (int)Math.Floor(scroller.Offset.Y / RowHeight);
        var lastVisible = Math.Min(rows.Count - 1, (int)Math.Floor((scroller.Offset.Y + scroller.Viewport.Height - 1) / RowHeight));
        for (var i = firstVisible; i <= lastVisible; i++)
        {
            Assert.True(list.ContainerFromIndex(i) is { IsVisible: true }, $"{when}: row {i} ({rows[i].Name}) is in view but not shown");
        }
    }

    [AvaloniaFact]
    public void Scrolling_reuses_the_rows_and_their_controls_and_keeps_them_in_the_tree()
    {
        var host = Share();
        var list = List(host);
        var scroller = Scroller(host);
        var containers = new HashSet<Control>(list.GetRealizedContainers());
        var contents = new HashSet<object?>(containers.OfType<ContentControl>().Select(c => c.Content));
        Assert.All(contents, c => Assert.IsAssignableFrom<Control>(c));

        for (var step = 0; step < 150; step++)
        {
            scroller.Offset = scroller.Offset.WithY(step * 3 * RowHeight % scroller.Extent.Height);
            Layout(host);
            foreach (var container in list.GetRealizedContainers())
            {
                // A container made after the first page only when the visible part needs one more row; its controls are never replaced
                if (containers.Add(container))
                {
                    contents.Add(((ContentControl)container).Content);
                }

                Assert.Contains(((ContentControl)container).Content, contents);
            }

            AssertRowsMatch(host, $"scroll step {step}");
        }

        var panel = list.GetVisualDescendants().OfType<FixedRowsPanel>().Single();
        Assert.True(panel.Children.Count <= containers.Count, $"{panel.Children.Count} containers in the panel, {containers.Count} ever shown");
        Assert.True(containers.Count < 60, $"{containers.Count} containers for a view of about 46 rows");
        Assert.All(panel.Children, c => Assert.NotNull(c.GetLogicalParent()));
        Assert.Equal(containers.Count, contents.Count);
    }

    [AvaloniaFact]
    public void The_rows_stay_right_after_opening_and_closing_folders_sorting_filtering_and_removing()
    {
        var host = Share();
        var files = host.ViewModel.Files;
        var scroller = Scroller(host);
        AssertRowsMatch(host, "after the import");

        scroller.Offset = scroller.Offset.WithY(40 * RowHeight);
        Layout(host);
        AssertRowsMatch(host, "scrolled");

        files.ToggleExpandedCommand.Execute(files.Rows.First(r => r.Name == "Folder2"));
        Layout(host);
        AssertRowsMatch(host, "one folder closed");

        files.ToggleAllExpandedCommand.Execute(null);
        Layout(host);
        AssertRowsMatch(host, "all opened");

        files.ToggleAllExpandedCommand.Execute(null);
        Layout(host);
        AssertRowsMatch(host, "all closed");

        files.ToggleAllExpandedCommand.Execute(null);
        Layout(host);
        AssertRowsMatch(host, "all opened again");

        files.SortByColumn(SeekAndDecode.Core.Listing.ListColumn.Size);
        Layout(host);
        AssertRowsMatch(host, "sorted by size");

        files.QuickSearchText = "image_1";
        Layout(host);
        AssertRowsMatch(host, "searched");

        files.QuickSearchText = "";
        Layout(host);
        AssertRowsMatch(host, "search cleared");

        foreach (var row in files.Rows.Where(r => r.IsFile).Take(30))
        {
            row.CheckBoxValue = true;
        }

        files.RequestRemoveCheckedCommand.Execute(null);
        files.ConfirmRemoveCheckedCommand.Execute(null);
        Layout(host);
        AssertRowsMatch(host, "30 files removed");

        files.RequestClearCommand.Execute(null);
        files.ConfirmClearCommand.Execute(null);
        Layout(host);
        Assert.Empty(files.Rows);
        Assert.DoesNotContain(List(host).GetRealizedContainers(), c => c.IsVisible);
    }

    [AvaloniaFact]
    public void Arrow_page_Home_and_End_keys_move_the_selection_and_bring_it_into_view()
    {
        var host = Share();
        var files = host.ViewModel.Files;
        var list = List(host);
        var scroller = Scroller(host);
        files.SelectedRow = files.Rows[0];
        Layout(host);
        list.ContainerFromIndex(0)!.Focus();

        void Press(PhysicalKey key)
        {
            host.Window.KeyPressQwerty(key, RawInputModifiers.None);
            host.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
            Layout(host);
        }

        void AssertSelectedInView(string when)
        {
            var index = files.Rows.IndexOf(files.SelectedRow!);
            var top = index * RowHeight;
            Assert.True(top >= scroller.Offset.Y - 0.5 && top + RowHeight <= scroller.Offset.Y + scroller.Viewport.Height + 0.5,
                $"{when}: row {index} at {top} outside {scroller.Offset.Y}..{scroller.Offset.Y + scroller.Viewport.Height}");
            Assert.True(list.ContainerFromIndex(index)!.IsKeyboardFocusWithin, $"{when}: the selected row has the focus");
            AssertRowsMatch(host, when);
        }

        Press(PhysicalKey.ArrowDown);
        Assert.Same(files.Rows[1], files.SelectedRow);
        AssertSelectedInView("Down");

        Press(PhysicalKey.End);
        Assert.Same(files.Rows[^1], files.SelectedRow);
        AssertSelectedInView("End");

        Press(PhysicalKey.ArrowUp);
        Assert.Same(files.Rows[^2], files.SelectedRow);
        AssertSelectedInView("Up");

        Press(PhysicalKey.Home);
        Assert.Same(files.Rows[0], files.SelectedRow);
        AssertSelectedInView("Home");

        // As with Avalonia's own panel: Page Down scrolls the list a page and leaves the selection where it is
        Press(PhysicalKey.PageDown);
        Assert.Same(files.Rows[0], files.SelectedRow);
        Assert.True(scroller.Offset.Y > 20 * RowHeight, $"Page Down scrolled to {scroller.Offset.Y}");
        AssertRowsMatch(host, "Page Down");
    }

    [AvaloniaFact]
    public void A_name_being_edited_keeps_its_row_while_the_list_scrolls_away_and_back()
    {
        var host = Share();
        var files = host.ViewModel.Files;
        var list = List(host);
        var scroller = Scroller(host);
        var row = files.Rows.First(r => r.IsFile);
        files.SelectedRow = row;
        Layout(host);
        files.RenameSelectedCommand.Execute(null);
        Layout(host);
        var box = list.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "RowEditBox" && t.IsEffectivelyVisible);
        box.Focus();
        Assert.True(row.IsEditing);

        scroller.Offset = scroller.Offset.WithY(scroller.Extent.Height);
        Layout(host);
        AssertRowsMatch(host, "scrolled to the end while editing");
        Assert.True(row.IsEditing);
        Assert.Same(row, box.DataContext);
        Assert.True(box.IsFocused);

        scroller.Offset = default;
        Layout(host);
        AssertRowsMatch(host, "back at the top");
        Assert.True(row.IsEditing);
        Assert.Same(row, box.DataContext);
        Assert.True(box.IsEffectivelyVisible);
    }

    /// <summary>
    /// Budgets with a wide margin (measured on the dev PC in Release: a scroll step about 2 ms of layout, Open all folders about 20 ms;
    /// before the fix 23 ms and 230 ms).
    /// </summary>
    [AvaloniaFact]
    public void Scrolling_and_opening_all_folders_are_quick()
    {
        var host = Share();
        var files = host.ViewModel.Files;
        var scroller = Scroller(host);
        var layouts = new List<double>();
        for (var step = 0; step < 160; step++)
        {
            var watch = Stopwatch.StartNew();
            scroller.Offset = scroller.Offset.WithY(step % 80 < 40 ? step % 40 * 3 * RowHeight : (40 - (step % 40)) * 3 * RowHeight);
            host.Window.UpdateLayout();
            layouts.Add(watch.Elapsed.TotalMilliseconds);
            host.Window.CaptureRenderedFrame()?.Dispose();
        }

        scroller.Offset = default;
        Layout(host);
        files.ToggleAllExpandedCommand.Execute(null);
        Layout(host);
        Assert.Single(files.Rows);
        var open = Stopwatch.StartNew();
        files.ToggleAllExpandedCommand.Execute(null);
        host.Window.UpdateLayout();
        open.Stop();

        var scrolling = layouts.Skip(40).Average();
        TestContext.Current.SendDiagnosticMessage($"215 files: scroll step {scrolling:0.0} ms, Open all folders {open.Elapsed.TotalMilliseconds:0} ms");
        Assert.True(scrolling < 8, $"a scroll step takes {scrolling:0.0} ms of layout");
        Assert.True(open.Elapsed < TimeSpan.FromMilliseconds(120), $"Open all folders took {open.Elapsed.TotalMilliseconds:0} ms");
    }
}
