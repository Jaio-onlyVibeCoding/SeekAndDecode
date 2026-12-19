using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.Layout;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;

namespace SeekAndDecode.UI.Tests;

/// <summary>User 2026-11-05 (spec/20 "Messages"): countdown, colours by kind, drawn over the conversion bar, the list never moves, Show/Hide stays free.</summary>
public class NoticeTests
{
    private const string LongMessage = "Could not rename \"a very long file name of a clip from the shooting day.mov\": the file is open in another program, "
        + "close it there and try again; nothing was changed and the old name stays in the list until you try again from the list or from the dialog. "
        + "This sentence only makes the message long enough to need more lines at the normal window width of the application.";

    private static (TestHost Host, FilesPageViewModel Files) Sample()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        for (var i = 0; i < 40; i++)
        {
            host.Lister.File($@"D:\M\clip{i:00}.mp4");
        }

        host.Import(@"D:\M");
        Dispatcher.UIThread.RunJobs();
        return (host, host.ViewModel.Files);
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static Rect BoundsIn(TestHost host, Control control)
    {
        var origin = control.TranslatePoint(default, host.Window)!.Value;
        return new Rect(origin, control.Bounds.Size);
    }

    [AvaloniaFact]
    public void Countdown_goes_from_ten_to_one_then_the_message_closes()
    {
        var (host, files) = Sample();
        var bar = Find<Border>(host, "RenameNoticeBar");
        var countdown = Find<TextBlock>(host, "RenameNoticeCountdown");

        files.Notice.Show("Done.", NoticeKind.Success);
        foreach (var expected in new[] { "10..", "9..", "8..", "7..", "6..", "5..", "4..", "3..", "2..", "1.." })
        {
            Dispatcher.UIThread.RunJobs();
            Assert.True(bar.IsVisible);
            Assert.Equal(expected, countdown.Text);
            files.Notice.Tick();
        }

        Dispatcher.UIThread.RunJobs();
        Assert.False(bar.IsVisible);
        Assert.Equal("", files.RenameNotice);
        Assert.False(files.Notice.IsCountingDown);
    }

    [AvaloniaFact]
    public void A_new_message_starts_a_full_countdown_also_with_the_same_text()
    {
        var notice = new TimedNotice();
        notice.Show("Done.", NoticeKind.Info);
        notice.Tick();
        notice.Tick();
        Assert.Equal(TimedNotice.Seconds - 2, notice.SecondsLeft);

        notice.Show("Done.", NoticeKind.Info);

        Assert.Equal(TimedNotice.Seconds, notice.SecondsLeft);
        Assert.True(notice.IsCountingDown);
        notice.Close();
        Assert.False(notice.IsCountingDown);
    }

    [AvaloniaFact]
    public void A_message_button_runs_its_action_keeps_the_countdown_and_goes_with_the_next_message()
    {
        var notice = new TimedNotice();
        var runs = 0;
        notice.Show("Saved.", NoticeKind.Success, "Open folder", () => runs++);
        Assert.True(notice.HasAction);
        Assert.Equal("Open folder", notice.ActionText);

        notice.Tick();
        notice.RunActionCommand.Execute(null);

        Assert.Equal(1, runs);
        Assert.Equal(TimedNotice.Seconds - 1, notice.SecondsLeft);
        Assert.True(notice.IsCountingDown);
        Assert.Equal("Saved.", notice.Text);

        notice.Show("Other.", NoticeKind.Info);
        Assert.False(notice.HasAction);
        notice.RunActionCommand.Execute(null);
        Assert.Equal(1, runs);

        notice.Show("Saved.", NoticeKind.Success, "Open folder", () => runs++);
        for (var i = 0; i < TimedNotice.Seconds; i++)
        {
            notice.Tick();
        }

        Assert.False(notice.IsVisible);
        Assert.False(notice.HasAction);
        notice.Close();
    }

    [AvaloniaTheory]
    [InlineData(NoticeKind.Warning, "warning")]
    [InlineData(NoticeKind.Success, "success")]
    public void Warning_and_success_have_their_colour_and_close_by_themselves(NoticeKind kind, string cssClass)
    {
        var (host, files) = Sample();
        var bar = Find<Border>(host, "RenameNoticeBar");
        var text = Find<TextBlock>(host, "RenameNoticeText");
        var normal = text.Foreground;

        files.Notice.Show("Message.", kind);
        Dispatcher.UIThread.RunJobs();

        Assert.Contains(cssClass, bar.Classes);
        Assert.Contains(cssClass, text.Classes);
        Assert.NotEqual(normal, text.Foreground);
        Assert.True(files.IsNoticeCountdownRunning);
        for (var i = 0; i < TimedNotice.Seconds; i++)
        {
            files.Notice.Tick();
        }

        Dispatcher.UIThread.RunJobs();
        Assert.False(bar.IsVisible);
    }

    [AvaloniaFact]
    public void A_rename_error_in_the_list_is_red_and_a_rename_is_green()
    {
        var (host, files) = Sample();
        var row = files.Rows.First(r => r.IsFile);
        files.SelectedRow = row;
        files.BeginEditSelected();
        row.EditName = "a:b.mp4";
        files.CommitEditAsync(row).GetAwaiter().GetResult();
        Assert.StartsWith("Not renamed", files.RenameNotice, StringComparison.Ordinal);
        Assert.Equal(NoticeKind.Error, files.Notice.Kind);

        files.BeginEditSelected();
        row.EditName = "good.mp4";
        var commit = files.CommitEditAsync(row);
        TestHost.RunUntil(() => commit.IsCompleted);
        Assert.StartsWith("Renamed", files.RenameNotice, StringComparison.Ordinal);
        Assert.Equal(NoticeKind.Success, files.Notice.Kind);
    }

    [AvaloniaFact]
    public void The_list_does_not_move_and_is_not_covered_by_a_one_line_message()
    {
        var (host, files) = Sample();
        var list = Find<ListBox>(host, "FileList");
        var before = BoundsIn(host, list);
        var header = BoundsIn(host, Find<Border>(host, "ConversionHeader"));

        files.Notice.Show("Renamed \"a\" to \"b\".", NoticeKind.Success);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before, BoundsIn(host, list));
        var bar = BoundsIn(host, Find<Border>(host, "RenameNoticeBar"));
        Assert.Equal(header.Top, bar.Top, 1);
        Assert.Equal(header.Bottom, bar.Bottom, 1);

        files.Notice.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(before, BoundsIn(host, list));
    }

    [AvaloniaFact]
    public void The_arrow_button_stays_free_under_any_message_and_the_list_stays_where_it_is()
    {
        var (host, files) = Sample();
        var toggle = Find<Button>(host, "ConversionToggleButton");
        var list = Find<ListBox>(host, "FileList");
        var before = BoundsIn(host, list);
        var position = BoundsIn(host, toggle);

        files.Notice.Show(LongMessage, NoticeKind.Error);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(before, BoundsIn(host, list));
        Assert.Equal(position, BoundsIn(host, toggle));
        var hit = host.Window.InputHitTest(position.Center) as Visual;
        Assert.True(hit == toggle || hit?.GetVisualAncestors().Contains(toggle) == true);

        var expanded = files.IsConversionPanelExpanded;
        toggle.Command!.Execute(null);
        Assert.NotEqual(expanded, files.IsConversionPanelExpanded);
    }

    [AvaloniaTheory]
    [InlineData(NoticeKind.Info)]
    [InlineData(NoticeKind.Success)]
    [InlineData(NoticeKind.Warning)]
    [InlineData(NoticeKind.Error)]
    public void The_message_leaves_the_arrow_uncoloured_with_equal_space_at_both_sides_and_covers_the_title(NoticeKind kind)
    {
        var (host, files) = Sample();
        var page = BoundsIn(host, Find<Border>(host, "ConversionHeader"));
        var toggle = BoundsIn(host, Find<Button>(host, "ConversionToggleButton"));
        var title = BoundsIn(host, Find<TextBlock>(host, "ConversionTitleText"));

        files.Notice.Show("Renamed \"a\" to \"b\".", kind);
        Dispatcher.UIThread.RunJobs();

        // The bar's bounds hold both its background and its line
        var bar = BoundsIn(host, Find<Border>(host, "RenameNoticeBar"));
        Assert.Equal(toggle.Left - page.Left, bar.Left - toggle.Right, 1);
        Assert.True(toggle.Left - page.Left > 0);
        Assert.True(title.Left >= bar.Left, "the title Conversion must stay under the message");
        Assert.True(title.Right <= bar.Right);
        Assert.True(title.Top >= bar.Top && title.Bottom <= bar.Bottom);
    }

    [AvaloniaFact]
    public void The_rename_busy_line_starts_where_the_message_starts()
    {
        var (host, files) = Sample();
        var toggle = BoundsIn(host, Find<Button>(host, "ConversionToggleButton"));
        files.Notice.Show("Renamed \"a\" to \"b\".", NoticeKind.Success);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(Find<Border>(host, "RenameNoticeBar").Margin, Find<Border>(host, "RenameBusyLine").Margin);
        Assert.True(BoundsIn(host, Find<Border>(host, "RenameNoticeBar")).Left > toggle.Right);
    }

    [AvaloniaFact]
    public void A_long_message_uses_the_full_width_on_every_line_and_grows_upward()
    {
        var (host, files) = Sample();
        var text = Find<TextBlock>(host, "RenameNoticeText");
        var layout = Find<NoticeBarPanel>(host, "RenameNoticeLayout");
        var close = Find<Button>(host, "RenameNoticeCloseButton");
        var toggle = Find<Button>(host, "ConversionToggleButton");

        files.Notice.Show(LongMessage, NoticeKind.Error);
        Dispatcher.UIThread.RunJobs();

        var lines = text.TextLayout.TextLines;
        Assert.True(lines.Count >= 2);
        Assert.Equal(layout.Bounds.Width, text.Bounds.Width, 1);
        Assert.True(lines[0].Width > text.Bounds.Width - 100, "the first line must use the full width");

        var bar = BoundsIn(host, Find<Border>(host, "RenameNoticeBar"));
        var header = BoundsIn(host, Find<Border>(host, "ConversionHeader"));
        Assert.Equal(header.Bottom, bar.Bottom, 1);
        Assert.True(bar.Top < header.Top);

        // Nothing overlaps on the bottom row: the text starts after the arrow button and ends before Close
        var closeBounds = BoundsIn(host, close);
        var textBounds = BoundsIn(host, text);
        var lastLineEnd = textBounds.Left + lines[lines.Count - 1].WidthIncludingTrailingWhitespace;
        var textBottom = textBounds.Top + lines.Sum(l => l.Height);
        Assert.True(textBottom <= closeBounds.Top + 1 || lastLineEnd <= closeBounds.Left, "text and Close overlap");
        Assert.True(BoundsIn(host, toggle).Right <= textBounds.Left);
        Assert.InRange(textBottom, bar.Top, bar.Bottom);
    }

    [AvaloniaFact]
    public void The_busy_line_of_a_rename_does_not_move_the_list()
    {
        var (host, _) = Sample();
        var busy = Find<Border>(host, "RenameBusyLine");
        Assert.Equal(VerticalAlignment.Bottom, busy.VerticalAlignment);
        Assert.IsNotType<DockPanel>(busy.GetVisualParent());
    }

    [AvaloniaFact]
    public void An_error_has_no_timeout_and_only_close_removes_it()
    {
        var (host, files) = Sample();
        var bar = Find<Border>(host, "RenameNoticeBar");
        var text = Find<TextBlock>(host, "RenameNoticeText");
        var normal = text.Foreground;

        files.Notice.Show("Could not rename.", NoticeKind.Error);
        Dispatcher.UIThread.RunJobs();

        Assert.Contains("error", bar.Classes);
        Assert.NotEqual(normal, text.Foreground);
        Assert.False(files.IsNoticeCountdownRunning);
        Assert.Equal("", Find<TextBlock>(host, "RenameNoticeCountdown").Text);
        for (var i = 0; i < 2 * TimedNotice.Seconds; i++)
        {
            files.Notice.Tick();
        }

        files.Notice.CloseUnlessError(); // e.g. the rename dialog opens
        Dispatcher.UIThread.RunJobs();
        Assert.True(bar.IsVisible);

        Find<Button>(host, "RenameNoticeCloseButton").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Dispatcher.UIThread.RunJobs();
        Assert.False(bar.IsVisible);
    }

    [AvaloniaFact]
    public void An_error_inside_a_page_has_its_close_button_and_other_messages_do_not()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.BugReport);
        Dispatcher.UIThread.RunJobs();
        var line = Find<NoticeLine>(host, "BugAddressNoticeText");

        host.ViewModel.BugReport.NoteAddressCopied();
        Dispatcher.UIThread.RunJobs();
        Assert.True(line.IsVisible);
        var close = line.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "LineCloseButton");
        Assert.False(close.IsVisible);

        host.ViewModel.BugReport.NoteAddressCopyFailed(new InvalidOperationException("clipboard busy"));
        Dispatcher.UIThread.RunJobs();
        Assert.True(close.IsVisible);
        close.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(line.IsVisible);
    }

    [AvaloniaFact]
    public void The_conversion_button_is_an_arrow_at_the_left_of_the_title()
    {
        var (host, files) = Sample();
        var toggle = Find<Button>(host, "ConversionToggleButton");
        var header = BoundsIn(host, Find<Border>(host, "ConversionHeader"));
        var title = Find<Border>(host, "ConversionHeader").GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Render Queue");
        Assert.True(BoundsIn(host, toggle).Right <= BoundsIn(host, title).Left);
        Assert.True(BoundsIn(host, toggle).Left - header.Left < 20);
        Assert.DoesNotContain(toggle.GetVisualDescendants().OfType<TextBlock>(), t => t.IsEffectivelyVisible);

        var show = Find<Avalonia.Controls.Shapes.Path>(host, "ConversionShowIcon");
        var hide = Find<Avalonia.Controls.Shapes.Path>(host, "ConversionHideIcon");
        Assert.True(show.IsEffectivelyVisible != hide.IsEffectivelyVisible);
        var wasExpanded = files.IsConversionPanelExpanded;
        Assert.Equal(wasExpanded, hide.IsEffectivelyVisible);
        var tip = files.ConversionToggleTip;

        files.ToggleConversionPanelCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(!wasExpanded, hide.IsEffectivelyVisible);
        Assert.NotEqual(tip, files.ConversionToggleTip);
    }

    [AvaloniaFact]
    public void Sidebar_icons_keep_place_and_size_when_it_collapses()
    {
        var host = new TestHost();
        host.Window.Width = 1280;
        host.Window.Height = 800;
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        foreach (var page in new PageViewModel[] { host.ViewModel.Files, host.ViewModel.MapBuilder })
        {
            host.ViewModel.NavigateCommand.Execute(page);
            host.ViewModel.IsSidebarCollapsed = false;
            Dispatcher.UIThread.RunJobs();
            var open = Icons(host);
            host.ViewModel.IsSidebarCollapsed = true;
            Dispatcher.UIThread.RunJobs();
            var rail = Icons(host);

            Assert.True(open.Count >= 10);
            Assert.Equal(open, rail);
            var sidebar = Find<Border>(host, "Sidebar");
            Assert.All(rail, r => Assert.True(r.Right < sidebar.Bounds.Width, "icon outside the rail"));
        }

        host.ViewModel.IsSidebarCollapsed = false;
    }

    private static List<Rect> Icons(TestHost host)
    {
        var sidebar = Find<Border>(host, "Sidebar");
        return sidebar.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Where(p => p.IsEffectivelyVisible)
            .Select(p => BoundsIn(host, p)).OrderBy(r => r.Top).ThenBy(r => r.Left).ToList();
    }

    [AvaloniaFact]
    public void Messages_inside_pages_and_dialogs_count_down_and_close_too()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        host.ViewModel.BugReport.NoteAddressCopyFailed(new InvalidOperationException("clipboard busy"));
        Assert.Equal(NoticeKind.Error, host.ViewModel.BugReport.AddressNoticeLine.Kind);
        Assert.False(host.ViewModel.BugReport.AddressNoticeLine.IsCountingDown);
        host.ViewModel.BugReport.NoteAddressCopied();
        Assert.True(host.ViewModel.BugReport.AddressNoticeLine.IsCountingDown);
        host.ViewModel.NoteAuthorEmailCopied();
        Assert.Equal(NoticeKind.Success, host.ViewModel.AboutNoticeLine.Kind);
        for (var i = 0; i < TimedNotice.Seconds; i++)
        {
            host.ViewModel.BugReport.AddressNoticeLine.Tick();
            host.ViewModel.AboutNoticeLine.Tick();
        }

        Assert.Equal("", host.ViewModel.BugReport.AddressNotice);
        Assert.Equal("", host.ViewModel.AboutNotice);
    }

    [AvaloniaFact]
    public void The_cutter_sidebar_item_opens_its_page_no_longer_a_planned_one()
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        host.ViewModel.TopItems.Single(i => i.Title == "Cutter").IsSelected = true;
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("Cutter", host.ViewModel.CurrentPage.Title);
        Assert.IsType<SeekAndDecode.App.ViewModels.CutterPageViewModel>(host.ViewModel.CurrentPage);
        Assert.Single(host.Window.GetVisualDescendants().OfType<SeekAndDecode.App.Views.CutterPageView>());
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<TextBlock>(), t => t.Name == "PlannedTitleText");
    }

    [AvaloniaFact]
    public void The_sidebar_keeps_the_spec_order()
    {
        var host = new TestHost();
        Assert.Equal(
            ["Files and Conversion", "Pixelmap Builder", "Slideshow Builder", "Cutter", "Timecoder"],
            host.ViewModel.TopItems.Select(i => i.Title));
    }

    [AvaloniaTheory]
    [InlineData(PhysicalKey.Digit4, "Timecoder")]
    [InlineData(PhysicalKey.Digit5, "Slideshow Builder")]
    [InlineData(PhysicalKey.Digit6, "Cutter")]
    public void Page_shortcuts_open_the_new_pages(PhysicalKey key, string title)
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        Avalonia.Headless.HeadlessWindowExtensions.KeyPressQwerty(host.Window, key, RawInputModifiers.Control);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(title, host.ViewModel.CurrentPage.Title);
    }

    [AvaloniaFact]
    public void All_sidebar_rows_fit_at_the_smallest_window_with_sub_items_open()
    {
        var host = new TestHost();
        host.Window.Width = 960;
        host.Window.Height = 600;
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();

        var nav = host.Window.GetVisualDescendants().OfType<RadioButton>().Where(r => r.Classes.Contains("nav")).ToList();
        Assert.Equal(9, nav.Count);
        var rects = nav.Select(r => BoundsIn(host, r)).OrderBy(r => r.Top).ToList();
        for (var i = 1; i < rects.Count; i++)
        {
            Assert.True(rects[i - 1].Bottom <= rects[i].Top + 0.5, $"sidebar rows {i - 1} and {i} overlap");
        }
    }
}
