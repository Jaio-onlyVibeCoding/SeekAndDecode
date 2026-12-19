using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Renaming;

namespace SeekAndDecode.UI.Tests;

/// <summary>User 2026-11-05 (spec/35): Enter, double click and context menu rename in the list; the notice line closes by itself; Ctrl+Z goes back several times.</summary>
public class RenameGesturesTests
{
    /// <summary>The analysis has finished: no result can reach the rows during a gesture. Use <see cref="SampleWhileAnalysing"/> to test that case.</summary>
    private static (TestHost Host, FilesPageViewModel Files, ListBox List) Sample(params string[] names)
    {
        var sample = Build(names, hold: false);
        sample.Host.SettleAnalysis();
        return sample;
    }

    /// <summary>Every file is still waiting for its analysis until Prober.Hold is turned off.</summary>
    private static (TestHost Host, FilesPageViewModel Files, ListBox List) SampleWhileAnalysing(params string[] names) => Build(names, hold: true);

    private static (TestHost Host, FilesPageViewModel Files, ListBox List) Build(string[] names, bool hold)
    {
        var host = new TestHost();
        host.Prober.Hold = hold;
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        foreach (var name in names)
        {
            host.Lister.File(@"D:\M\" + name);
        }

        host.Import(@"D:\M");
        return (host, host.ViewModel.Files, Find<ListBox>(host, "FileList"));
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static FileRowViewModel Select(FilesPageViewModel files, ListBox list, string name)
    {
        var row = files.Rows.Single(r => r.Name == name);
        files.SelectedRow = row;
        Dispatcher.UIThread.RunJobs();
        list.ContainerFromIndex(files.Rows.IndexOf(row))!.Focus();
        return row;
    }

    private static void Tap(TestHost host, PhysicalKey key, bool release = true)
    {
        host.Window.KeyPressQwerty(key, RawInputModifiers.None);
        if (release)
        {
            host.Window.KeyReleaseQwerty(key, RawInputModifiers.None);
        }

        Dispatcher.UIThread.RunJobs();
    }

    private static Point CentreOf(TestHost host, Visual visual) =>
        visual.TranslatePoint(new Point(visual.Bounds.Width / 2, visual.Bounds.Height / 2), host.Window)!.Value;

    private static void Click(TestHost host, Point point)
    {
        host.Window.MouseDown(point, MouseButton.Left);
        host.Window.MouseUp(point, MouseButton.Left);
    }

    /// <summary>
    /// The double click window runs on the real clock, also headless (measured: 400 ms is a double click, 600 ms is two single clicks).
    /// A pause of the machine between the clicks would make two single clicks, which is not what these tests look at, so the gesture is
    /// repeated when it took too long and opened nothing: after the window has passed, or its first click would pair with the last one.
    /// </summary>
    private static void DoubleClick(TestHost host, Point point, Action? betweenTheClicks = null)
    {
        const int MaxAttempts = 3;
        const long SlowMilliseconds = 400;
        const int WindowMilliseconds = 600;
        for (var attempt = 0; attempt < MaxAttempts; attempt++)
        {
            var watch = Stopwatch.StartNew();
            Click(host, point);
            betweenTheClicks?.Invoke();
            betweenTheClicks = null;
            Click(host, point);
            var elapsed = watch.ElapsedMilliseconds;
            Dispatcher.UIThread.RunJobs();
            if (elapsed < SlowMilliseconds || host.ViewModel.Files.Rows.Any(r => r.IsEditing))
            {
                return;
            }

            Thread.Sleep(WindowMilliseconds);
        }
    }

    private static TextBox EditBox(ListBox list) =>
        list.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "RowEditBox" && t.IsEffectivelyVisible);

    private static void RenameInList(FilesPageViewModel files, string oldName, string newName)
    {
        var row = files.Rows.Single(r => r.Name == oldName);
        files.SelectedRow = row;
        files.BeginEditSelected();
        row.EditName = newName;
        var task = files.CommitEditAsync(row);
        TestHost.RunUntil(() => task.IsCompleted);
    }

    private static void Undo(FilesPageViewModel files)
    {
        var task = files.UndoLastRenameCommand.ExecuteAsync(null);
        TestHost.RunUntil(() => task.IsCompleted);
    }

    [AvaloniaFact]
    public void Enter_on_a_file_opens_the_name_box_with_the_name_selected_and_f2_no_longer_does()
    {
        var (host, files, list) = Sample("clip.mp4");
        var row = Select(files, list, "clip.mp4");

        Tap(host, PhysicalKey.F2);
        Assert.False(row.IsEditing);

        Tap(host, PhysicalKey.Enter);

        Assert.True(row.IsEditing);
        Assert.True(EditBox(list).IsFocused);
        Assert.Equal("clip", EditBox(list).SelectedText);
    }

    [AvaloniaFact]
    public void Holding_enter_does_not_open_and_commit_over_and_over()
    {
        var (host, files, list) = Sample("clip.mp4");
        var row = Select(files, list, "clip.mp4");

        Tap(host, PhysicalKey.Enter, release: false);
        Tap(host, PhysicalKey.Enter, release: false);
        Tap(host, PhysicalKey.Enter, release: false);

        Assert.True(row.IsEditing);
        Assert.Empty(host.Renamer.Renamed);
    }

    [AvaloniaFact]
    public void Enter_on_a_folder_row_and_on_a_focused_button_starts_no_edit()
    {
        var (host, files, list) = Sample("clip.mp4");
        var folder = Select(files, list, @"D:\M");

        Tap(host, PhysicalKey.Enter);
        Assert.False(folder.IsEditing);

        var row = files.Rows.Single(r => r.Name == "clip.mp4");
        files.SelectedRow = row;
        Dispatcher.UIThread.RunJobs();
        Find<Button>(host, "ClearButton").Focus();
        Tap(host, PhysicalKey.Enter);

        Assert.False(row.IsEditing);
    }

    [AvaloniaFact]
    public void Double_click_on_a_file_row_renames_it_even_when_it_was_not_selected()
    {
        var (host, files, list) = Sample("a.mp4", "b.mp4");
        var row = files.Rows.Single(r => r.Name == "b.mp4");
        var container = list.ContainerFromIndex(files.Rows.IndexOf(row))!;

        DoubleClick(host, CentreOf(host, container));

        Assert.Same(row, files.SelectedRow);
        Assert.True(row.IsEditing);
        Assert.True(EditBox(list).IsFocused);
    }

    [AvaloniaFact]
    public void Double_click_renames_when_analysis_results_arrive_between_the_two_clicks()
    {
        var (host, files, list) = SampleWhileAnalysing("a.mp4", "b.mp4");
        var row = files.Rows.Single(r => r.Name == "b.mp4");
        var point = CentreOf(host, list.ContainerFromIndex(files.Rows.IndexOf(row))!);

        DoubleClick(host, point, () =>
        {
            host.Prober.Hold = false;
            host.SettleAnalysis();
        });

        Assert.NotEqual("", row.CellFor(SeekAndDecode.Core.Listing.ListColumn.VideoCodec).Text); // the results did arrive
        Assert.Same(row, files.SelectedRow);
        Assert.True(row.IsEditing);
        Assert.True(EditBox(list).IsFocused);
    }

    /// <summary>Found by review: the press on an empty cell lands on the row, the next one on the text that has just appeared there.</summary>
    [AvaloniaFact]
    public void Double_click_on_an_empty_cell_renames_when_its_value_arrives_between_the_two_clicks()
    {
        var (host, files, list) = SampleWhileAnalysing("a.mp4", "b.mp4");
        var row = files.Rows.Single(r => r.Name == "b.mp4");
        var container = list.ContainerFromIndex(files.Rows.IndexOf(row))!;
        var codecColumn = files.Columns.Visible.Select(c => c.Column).ToList().IndexOf(SeekAndDecode.Core.Listing.ListColumn.VideoCodec);
        var cell = container.GetVisualDescendants().OfType<SeekAndDecode.App.Views.RowCellsPanel>().Single().Children[codecColumn];
        var textStart = cell.TranslatePoint(new Point(14, cell.Bounds.Height / 2), host.Window)!.Value; // where the value will be drawn

        DoubleClick(host, textStart, () =>
        {
            host.Prober.Hold = false;
            host.SettleAnalysis();
        });

        Assert.NotEqual("", row.CellFor(SeekAndDecode.Core.Listing.ListColumn.VideoCodec).Text);
        Assert.Same(row, files.SelectedRow);
        Assert.True(row.IsEditing);
    }

    [AvaloniaFact]
    public void Analysis_results_arriving_during_an_edit_keep_the_edit_and_the_typed_text()
    {
        var (host, files, list) = SampleWhileAnalysing("a.mp4", "b.mp4");
        var row = files.Rows.Single(r => r.Name == "b.mp4");

        DoubleClick(host, CentreOf(host, list.ContainerFromIndex(files.Rows.IndexOf(row))!));
        Assert.True(row.IsEditing);
        row.EditName = "typed.mp4";

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.NotEqual("", row.CellFor(SeekAndDecode.Core.Listing.ListColumn.VideoCodec).Text);
        Assert.True(row.IsEditing);
        Assert.Equal("typed.mp4", row.EditName);
        Assert.True(EditBox(list).IsFocused);
    }

    [AvaloniaFact]
    public void Analysis_results_refreshing_a_filtered_list_keep_the_edit()
    {
        var (host, files, list) = Sample("a.mp4");
        files.AddConditionCommand.Execute(null);
        files.FilterConditions[0].SelectedField = FilterConditionViewModel.FieldChoices.First(c => c.Value == SeekAndDecode.Core.Listing.FilterField.VideoCodec);
        files.FilterConditions[0].SelectedOperator = files.FilterConditions[0].OperatorChoices.First(c => c.Value == SeekAndDecode.Core.Listing.FilterOperator.Is);
        files.FilterConditions[0].Value = "H.264";
        Dispatcher.UIThread.RunJobs();

        host.Prober.Hold = true;
        host.Lister.File(@"D:\N\b.mp4");
        host.Import(@"D:\N");
        var row = files.Rows.Single(r => r.Name == "a.mp4");
        Assert.DoesNotContain(files.Rows, r => r.Name == "b.mp4"); // not analysed yet: left out

        DoubleClick(host, CentreOf(host, list.ContainerFromIndex(files.Rows.IndexOf(row))!));
        Assert.True(row.IsEditing);
        row.EditName = "typed.mp4";

        host.Prober.Hold = false;
        host.SettleAnalysis();

        Assert.Contains(files.Rows, r => r.Name == "b.mp4"); // the refresh did happen
        Assert.True(files.Rows.Single(r => r.Name == "a.mp4").IsEditing);
        Assert.Equal("typed.mp4", files.Rows.Single(r => r.Name == "a.mp4").EditName);
        Assert.True(EditBox(list).IsFocused);
    }

    [AvaloniaTheory]
    [InlineData(360)]
    [InlineData(220)]
    public void The_name_box_stays_inside_the_name_column(double nameWidth)
    {
        var (host, files, list) = Sample("a.mp4");
        files.Columns.SetWidth(SeekAndDecode.Core.Listing.ListColumn.Name, nameWidth);
        var row = files.Rows.Single(r => r.Name == "a.mp4");
        files.SelectedRow = row;
        files.BeginEditSelected();
        Dispatcher.UIThread.RunJobs();

        var box = EditBox(list);
        var column = box.GetVisualAncestors().OfType<Border>().First(b => b.ClipToBounds);
        var right = box.TranslatePoint(new Point(box.Bounds.Width, 0), column)!.Value.X;

        Assert.True(right <= column.Bounds.Width + 0.5, $"box ends at {right}, column is {column.Bounds.Width}");
        Assert.True(box.Bounds.Width >= 120, $"box is {box.Bounds.Width} wide");
    }

    [AvaloniaFact]
    public void Double_click_on_a_check_box_or_a_folder_row_starts_no_edit()
    {
        var (host, files, list) = Sample("a.mp4");
        var row = files.Rows.Single(r => r.Name == "a.mp4");
        var container = list.ContainerFromIndex(files.Rows.IndexOf(row))!;
        var check = container.GetVisualDescendants().OfType<CheckBox>().First();

        DoubleClick(host, CentreOf(host, check));
        Assert.False(row.IsEditing);

        var folderRow = files.Rows.Single(r => r.IsFolder);
        DoubleClick(host, CentreOf(host, list.ContainerFromIndex(files.Rows.IndexOf(folderRow))!));
        Assert.False(folderRow.IsEditing);
    }

    [AvaloniaFact]
    public void Context_menu_rename_opens_the_name_box_after_the_menu_closes_and_is_off_for_folders()
    {
        var (_, files, list) = Sample("a.mp4");
        Select(files, list, @"D:\M");
        Assert.False(files.CanRenameSelected);

        var row = Select(files, list, "a.mp4");
        Assert.True(files.CanRenameSelected);
        var menu = list.ContextMenu!;
        menu.Open(list);
        Dispatcher.UIThread.RunJobs();
        var item = menu.Items.OfType<MenuItem>().Single(i => i.Name == "RenameRowMenuItem");
        Assert.Equal("Rename", item.Header);
        Assert.Equal(Key.Enter, item.InputGesture?.Key);
        Assert.Equal("Enter", item.GetVisualDescendants().OfType<TextBlock>().Single(t => t.Name == "PART_InputGestureText").Text);

        item.RaiseEvent(new RoutedEventArgs(MenuItem.ClickEvent));
        menu.Close();
        TestHost.RunUntil(() => row.IsEditing);
        Dispatcher.UIThread.RunJobs();

        Assert.True(EditBox(list).IsFocused);
    }

    [AvaloniaFact]
    public void Notice_closes_by_itself_after_ten_seconds_and_close_still_works()
    {
        var (host, files, _) = Sample("a.mp4");
        Assert.Equal(TimeSpan.FromSeconds(10), FilesPageViewModel.NoticeTimeout);
        var bar = Find<Border>(host, "RenameNoticeBar");
        Assert.False(Find<Button>(host, "RenameNoticeCloseButton").Focusable);

        files.ShowRenameCommand.Execute(null); // nothing checked: says so
        Dispatcher.UIThread.RunJobs();
        Assert.True(bar.IsVisible);
        files.CloseRenameNoticeCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(bar.IsVisible);

        files.ShowRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(bar.IsVisible);
        Assert.True(files.IsNoticeCountdownRunning);
        files.ExpireNotice();
        Dispatcher.UIThread.RunJobs();
        Assert.False(bar.IsVisible);
    }

    [AvaloniaFact]
    public void Notice_closing_during_an_edit_leaves_the_edit_and_its_focus_alone_and_the_rename_works()
    {
        var (host, files, list) = Sample("a.mp4", "z.mp4");
        var row = Select(files, list, "a.mp4");
        files.ShowRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Tap(host, PhysicalKey.Enter);
        Assert.True(row.IsEditing);

        Assert.True(files.IsNoticeCountdownRunning);
        files.ExpireNotice();
        Dispatcher.UIThread.RunJobs();

        Assert.True(row.IsEditing); // the list moved up, the edit goes on
        Assert.True(EditBox(list).IsFocused);
        Assert.Empty(host.Renamer.Renamed);

        host.Window.KeyTextInput("typed");
        Tap(host, PhysicalKey.Enter);
        TestHost.RunUntil(() => host.Renamer.Renamed.Count == 1);
        Assert.Equal((@"D:\M\a.mp4", @"D:\M\typed.mp4"), host.Renamer.Renamed[0]);
    }

    [AvaloniaFact]
    public void Notice_closing_while_a_rename_runs_changes_nothing_and_the_shortcuts_work_afterwards()
    {
        var (host, files, list) = Sample("a.mp4");
        files.ShowRenameCommand.Execute(null); // the notice is up
        using var gate = new ManualResetEventSlim(false);
        host.Renamer.Gate = gate;

        var row = files.Rows.Single(r => r.Name == "a.mp4");
        files.SelectedRow = row;
        files.BeginEditSelected();
        row.EditName = "b.mp4";
        var running = files.CommitEditAsync(row);
        Assert.True(files.IsRenaming);

        Assert.True(files.IsNoticeCountdownRunning);
        files.ExpireNotice();
        Assert.True(files.IsRenaming); // still running, undisturbed
        gate.Set();
        TestHost.RunUntil(() => running.IsCompleted);
        Assert.Equal([(@"D:\M\a.mp4", @"D:\M\b.mp4")], host.Renamer.Renamed);
        Assert.Contains("Renamed", files.RenameNotice); // the new message has its own 5 seconds
        Assert.True(files.IsNoticeCountdownRunning);
        files.ExpireNotice();

        // Ctrl+Z after the line is gone
        host.Renamer.Gate = null;
        Select(files, list, "b.mp4");
        Tap(host, PhysicalKey.Z); // a plain Z does nothing
        host.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        host.Window.KeyReleaseQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        TestHost.RunUntil(() => host.Renamer.Renamed.Count == 2);
        Assert.Equal((@"D:\M\b.mp4", @"D:\M\a.mp4"), host.Renamer.Renamed[1]);
    }

    [AvaloniaFact]
    public void After_undo_the_file_stays_selected_with_the_focus_so_enter_renames_it_again()
    {
        var (host, files, list) = Sample("a.mp4", "z.mp4");
        RenameInList(files, "a.mp4", "b.mp4");
        Select(files, list, "b.mp4");

        Undo(files);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("a.mp4", files.SelectedRow?.Name);
        Assert.True(list.ContainerFromIndex(files.Rows.IndexOf(files.SelectedRow!))!.IsFocused);
        Tap(host, PhysicalKey.Enter);
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.SelectedRow!.IsEditing);
    }

    [AvaloniaFact]
    public void Undo_of_another_file_leaves_the_selected_row_alone()
    {
        var (_, files, list) = Sample("a.mp4", "z.mp4");
        RenameInList(files, "a.mp4", "b.mp4");
        var other = Select(files, list, "z.mp4");

        Undo(files);
        Dispatcher.UIThread.RunJobs();

        Assert.Same(other, files.SelectedRow);
        Assert.Contains(files.Rows, r => r.Name == "a.mp4");
    }

    [AvaloniaFact]
    public void Undo_goes_back_step_by_step_through_every_rename()
    {
        var (host, files, _) = Sample("a.mp4");
        RenameInList(files, "a.mp4", "b.mp4");
        RenameInList(files, "b.mp4", "c.mp4");
        RenameInList(files, "c.mp4", "d.mp4");
        host.Renamer.Renamed.Clear();

        Undo(files);
        Assert.Contains(files.Rows, r => r.Name == "c.mp4");
        Assert.Equal("Old names restored (1 file). 2 more renames can be undone (Ctrl+Z).", files.RenameNotice);
        Undo(files);
        Assert.Contains(files.Rows, r => r.Name == "b.mp4");
        Assert.True(files.UndoLastRenameCommand.CanExecute(null));
        Undo(files);
        Assert.Contains(files.Rows, r => r.Name == "a.mp4");
        Assert.Equal("Old names restored (1 file).", files.RenameNotice);
        Assert.False(files.UndoLastRenameCommand.CanExecute(null));

        Assert.Equal(
            [(@"D:\M\d.mp4", @"D:\M\c.mp4"), (@"D:\M\c.mp4", @"D:\M\b.mp4"), (@"D:\M\b.mp4", @"D:\M\a.mp4")],
            host.Renamer.Renamed);
    }

    [AvaloniaFact]
    public void A_refused_or_unchanged_rename_keeps_the_earlier_steps()
    {
        var (_, files, _) = Sample("a.mp4", "keep.mp4");
        RenameInList(files, "a.mp4", "b.mp4");

        RenameInList(files, "keep.mp4", "keep.mp4"); // unchanged
        RenameInList(files, "keep.mp4", "bad?.mp4"); // refused

        Assert.True(files.UndoLastRenameCommand.CanExecute(null));
        Undo(files);
        Assert.Contains(files.Rows, r => r.Name == "a.mp4");
    }

    [AvaloniaFact]
    public void A_file_open_in_a_program_stays_in_the_history_and_undo_finishes_after_it_is_closed()
    {
        var (host, files, _) = Sample("a.mp4", "z.mp4");
        RenameInList(files, "a.mp4", "b.mp4");
        RenameInList(files, "b.mp4", "c.mp4");
        host.Renamer.InUse[@"D:\M\c.mp4"] = ["Some Player"];

        Undo(files);
        Assert.Contains(files.Rows, r => r.Name == "c.mp4"); // still there
        Assert.True(files.UndoLastRenameCommand.CanExecute(null));

        host.Renamer.InUse.Clear();
        Undo(files);
        Assert.Contains(files.Rows, r => r.Name == "b.mp4");
        Undo(files);
        Assert.Contains(files.Rows, r => r.Name == "a.mp4");
        Assert.False(files.UndoLastRenameCommand.CanExecute(null));
    }

    [AvaloniaFact]
    public void History_has_the_documented_limit() => Assert.Equal(100, RenameHistory.MaxSteps);
}
