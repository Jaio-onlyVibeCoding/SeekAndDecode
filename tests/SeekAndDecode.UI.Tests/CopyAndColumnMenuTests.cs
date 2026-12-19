using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.UI.Tests;

/// <summary>Right click: Copy in the list and on any text (spec/20, spec/30), the list of columns on the titles (spec/40).</summary>
public class CopyAndColumnMenuTests
{
    private static (TestHost Host, ListBox List) Sample()
    {
        var host = new TestHost();
        host.Window.Width = 1400;
        host.Window.Show();
        host.Lister.File(@"D:\M\intro.mp4", 5000);
        host.Prober.Results[@"D:\M\intro.mp4"] = new MediaInfo { Kind = MediaKind.Video, VideoCodec = "H.264", Width = 1920, Height = 1080 };
        host.Lister.File(@"D:\M\song.wav", 3000);
        host.Prober.Results[@"D:\M\song.wav"] = new MediaInfo { Kind = MediaKind.Audio, HasAudio = true, AudioCodec = "PCM" };
        host.Import(@"D:\M");
        host.SettleAnalysis();
        Dispatcher.UIThread.RunJobs();
        var list = host.Window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FileList");
        Dispatcher.UIThread.RunJobs();
        return (host, list);
    }

    private static void RightClick(TestHost host, Control target)
    {
        var point = target.TranslatePoint(new Point(target.Bounds.Width / 2, target.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseMove(point);
        host.Window.MouseDown(point, MouseButton.Right);
        host.Window.MouseUp(point, MouseButton.Right);
        Dispatcher.UIThread.RunJobs();
    }

    private static TextBlock Cell(ListBox list, string rowName, ListColumn column)
    {
        var item = list.GetVisualDescendants().OfType<ListBoxItem>().First(i => (i.DataContext as FileRowViewModel)?.Name == rowName);
        var panel = item.GetVisualDescendants().OfType<RowCellsPanel>().Single();
        return panel.Children.OfType<TextBlock>().First(c => panel.ColumnOf(c) == column);
    }

    private static MenuItem Item(ContextMenu menu, string name) => menu.Items.OfType<MenuItem>().Single(i => i.Name == name);

    private static async Task<string?> Click(TestHost host, MenuItem item)
    {
        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        return await host.Window.Clipboard!.TryGetTextAsync();
    }

    [AvaloniaFact]
    public async Task Right_click_on_a_cell_copies_its_value_the_name_the_path_or_the_row()
    {
        var (host, list) = Sample();

        RightClick(host, Cell(list, "intro.mp4", ListColumn.VideoCodec));
        var menu = list.ContextMenu!;
        Assert.True(menu.IsOpen);
        var value = Item(menu, "CopyValueMenuItem");
        Assert.True(value.IsVisible);
        Assert.Equal("Copy Video codec", value.Header);

        Assert.Equal("H.264", await Click(host, value));
        Assert.Equal("intro.mp4", await Click(host, Item(menu, "CopyNameMenuItem")));
        Assert.Equal(@"D:\M\intro.mp4", await Click(host, Item(menu, "CopyPathMenuItem")));
        var row = await Click(host, Item(menu, "CopyRowMenuItem"));
        Assert.StartsWith("intro.mp4\tmp4\tH.264\t1920x1080\t", row, StringComparison.Ordinal);
        Assert.Equal(host.ViewModel.Files.Columns.Visible.Count, row!.Split('\t').Length);
        menu.Close();
    }

    [AvaloniaFact]
    public void The_right_click_acts_on_the_row_under_the_pointer_and_an_empty_cell_has_no_copy_value()
    {
        var host = new TestHost();
        host.Window.Width = 1400;
        host.Window.Show();
        host.Lister.File(@"D:\M\intro.mp4", 5000);
        host.Lister.File(@"D:\M\song.wav", 3000);
        host.Prober.Hold = true;
        host.Import(@"D:\M");
        Dispatcher.UIThread.RunJobs();
        var list = host.Window.GetVisualDescendants().OfType<ListBox>().First(l => l.Name == "FileList");
        var files = host.ViewModel.Files;
        files.SelectedRow = files.Rows.First(r => r.Name == "intro.mp4");
        Dispatcher.UIThread.RunJobs();

        RightClick(host, Cell(list, "song.wav", ListColumn.Resolution)); // waiting for the analysis: empty

        Assert.Same(files.Rows.First(r => r.Name == "song.wav"), files.SelectedRow);
        Assert.False(Item(list.ContextMenu!, "CopyValueMenuItem").IsVisible);
        Assert.True(Item(list.ContextMenu!, "CopyNameMenuItem").IsEnabled);
        list.ContextMenu!.Close();
    }

    [AvaloniaFact]
    public void Texts_offer_copy_but_captions_of_buttons_and_empty_texts_do_not()
    {
        Assert.Equal("a path", CopyTextMenu.TextOf(new TextBlock { Text = "a path" }));
        Assert.Null(CopyTextMenu.TextOf(new TextBlock { Text = "  " }));
        Assert.Null(CopyTextMenu.TextOf(new Border()));

        var caption = new TextBlock { Text = "Save" };
        var window = new Window { Content = new Button { Content = caption } };
        window.Show();
        Dispatcher.UIThread.RunJobs();
        Assert.Null(CopyTextMenu.TextOf(caption));
        window.Close();
    }

    [AvaloniaFact]
    public async Task Right_click_on_a_text_outside_the_list_opens_copy_and_copies_it()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        var summary = host.ViewModel.Files.StatusSummary;
        var status = host.Window.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t.Text == summary);

        RightClick(host, status);

        var menu = Assert.IsType<ContextMenu>(CopyTextMenu.LastOpened);
        Assert.True(menu.IsOpen);
        var copy = menu.Items.OfType<MenuItem>().Single();
        Assert.Equal("Copy", copy.Header);
        Assert.Equal(summary, await Click(host, copy));
        menu.Close();
    }

    [AvaloniaFact]
    public void Right_click_on_a_column_title_shows_the_same_list_as_view_columns_and_changes_the_same_setting()
    {
        var (host, _) = Sample();
        var files = host.ViewModel.Files;
        var title = host.Window.GetVisualDescendants().OfType<ColumnHeaderPanel>().Single().Children.OfType<TextBlock>().First(t => t.Text == "Resolution");

        RightClick(host, title);

        var area = host.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "ColumnHeaderArea");
        var menu = area.ContextMenu!;
        Assert.True(menu.IsOpen);
        var items = menu.ItemsSource!.OfType<MenuItem>().ToList();
        // Lock Left, Lock Right and Unlock columns come first on the titles (decision M5-12), then the same list as View > Columns
        Assert.Equal(
            files.ColumnChoices.Select(c => c.Title).Prepend("Unlock columns").Prepend("Lock Right").Prepend("Lock Left").Append("Reset columns"),
            items.Select(i => (string)i.Header!));
        Assert.True(items[0].IsEnabled); // Lock Left
        Assert.True(items[1].IsEnabled); // Lock Right
        Assert.False(items[2].IsEnabled); // nothing to unlock yet

        var type = items.Single(i => (string)i.Header! == "Type");
        Assert.True(type.StaysOpenOnClick);
        type.IsChecked = true;
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.ColumnChoices.Single(c => c.Column == ListColumn.Type).IsVisible);
        Assert.Contains(files.Columns.Visible, c => c.Column == ListColumn.Type);
        Assert.Contains(host.Settings.Current.Ui.Columns, c => c.Column == ListColumn.Type && c.Visible);
        menu.Close();
    }
}
