using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.UI.Tests;

/// <summary>Renaming source files (spec/35): batch dialog, Fix names, renaming in the list, undo, never overwriting, busy feedback.</summary>
public class RenameTests
{
    private static TestHost Sample(params string[] names)
    {
        var host = new TestHost();
        host.Window.Show();
        Dispatcher.UIThread.RunJobs();
        foreach (var name in names)
        {
            host.Lister.File(@"D:\M\" + name);
        }

        host.Import(@"D:\M");
        return host;
    }

    private static T Find<T>(TestHost host, string name)
        where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void Check(FilesPageViewModel files, params string[] names)
    {
        foreach (var name in names)
        {
            files.List.SetChecked(files.List.FindFile(@"D:\M\" + name)!, true);
        }

        files.InvertCheckedCommand.Execute(null); // refresh states through a command, then back
        files.InvertCheckedCommand.Execute(null);
    }

    private static string[] FileNames(FilesPageViewModel files) => [.. files.Rows.Where(r => r.IsFile).Select(r => r.Name)];

    private static (TestHost Host, FilesPageViewModel Files) OpenDialogForKeys()
    {
        var host = Sample("old.mp4");
        var files = host.ViewModel.Files;
        Check(files, "old.mp4");
        files.ShowRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        return (host, files);
    }

    private static void Press(TestHost host, PhysicalKey key)
    {
        host.Window.KeyPressQwerty(key, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void Enter_in_the_rename_dialog_asks_then_renames_and_the_name_box_is_ready_again()
    {
        var (host, files) = OpenDialogForKeys();
        var box = Find<TextBox>(host, "RenameBaseNameBox");
        Assert.True(box.IsFocused); // ready to type as soon as the dialog opens

        files.RenameBaseName = "new";
        Dispatcher.UIThread.RunJobs();

        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        host.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.IsRenameConfirmVisible);
        Assert.True(Find<Button>(host, "ConfirmRenameButton").IsFocused);
        Assert.Empty(host.Renamer.Renamed); // the first Enter only asks

        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        host.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        TestHost.RunUntil(() => files.RenameResultText.Length > 0);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal([(@"D:\M\old.mp4", @"D:\M\new.mp4")], host.Renamer.Renamed);
        Assert.True(box.IsFocused); // the dialog stays open, ready for the next rename
    }

    [AvaloniaFact]
    public void Holding_enter_never_passes_the_confirmation()
    {
        var (host, files) = OpenDialogForKeys();
        files.RenameBaseName = "new";
        Dispatcher.UIThread.RunJobs();

        // Key repeat: several presses without a release
        Press(host, PhysicalKey.Enter);
        Press(host, PhysicalKey.Enter);
        Press(host, PhysicalKey.Enter);

        Assert.True(files.IsRenameConfirmVisible);
        Assert.Empty(host.Renamer.Renamed);
    }

    [AvaloniaFact]
    public void Enter_with_nothing_to_rename_does_nothing_and_escape_in_the_confirmation_goes_back()
    {
        var (host, files) = OpenDialogForKeys();

        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None); // the name is unchanged
        host.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(files.IsRenameConfirmVisible);

        files.RenameBaseName = "new";
        Dispatcher.UIThread.RunJobs();
        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        host.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.True(files.IsRenameConfirmVisible);

        Press(host, PhysicalKey.Escape);

        Assert.False(files.IsRenameConfirmVisible);
        Assert.True(files.IsRenameVisible); // back to the rules, the dialog is still open
        Assert.Empty(host.Renamer.Renamed);
        Assert.True(Find<TextBox>(host, "RenameBaseNameBox").IsFocused);
    }

    [AvaloniaFact]
    public void Enter_on_the_back_button_goes_back_instead_of_renaming()
    {
        var (host, files) = OpenDialogForKeys();
        files.RenameBaseName = "new";
        Dispatcher.UIThread.RunJobs();
        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        host.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        Find<Button>(host, "RenameBackButton").Focus();
        Press(host, PhysicalKey.Enter);

        Assert.False(files.IsRenameConfirmVisible);
        Assert.Empty(host.Renamer.Renamed);
    }

    [AvaloniaFact]
    public void The_order_of_the_Replace_text_lines_can_change_and_the_preview_follows()
    {
        var host = Sample("a.mp4");
        var files = host.ViewModel.Files;
        Check(files, "a.mp4");
        files.ShowRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        files.RenameReplacements[0].Find = "a";
        files.RenameReplacements[0].ReplaceWith = "b";
        files.AddRenameReplacementCommand.Execute(null);
        files.RenameReplacements[1].Find = "b";
        files.RenameReplacements[1].ReplaceWith = "c";
        var first = files.RenameReplacements[0];
        var second = files.RenameReplacements[1];

        // From the top, each line on the result of the one before
        Assert.Equal("c.mp4", files.RenamePreview[0].NewName);
        Assert.False(first.CanMoveUp);
        Assert.True(first.CanMoveDown);
        Assert.True(second.CanMoveUp);
        Assert.False(second.CanMoveDown);

        files.MoveRenameReplacementDownCommand.Execute(first);

        Assert.Equal([second, first], files.RenameReplacements);
        Assert.Equal("b.mp4", files.RenamePreview[0].NewName);
        Assert.True(first.CanMoveUp);
        Assert.False(first.CanMoveDown);
        Assert.False(second.CanMoveUp);

        // The ends do nothing, and the order goes back with the other arrow
        files.MoveRenameReplacementDownCommand.Execute(first);
        files.MoveRenameReplacementUpCommand.Execute(second);
        Assert.Equal([second, first], files.RenameReplacements);
        files.MoveRenameReplacementUpCommand.Execute(first);
        Assert.Equal([first, second], files.RenameReplacements);
        Assert.Equal("c.mp4", files.RenamePreview[0].NewName);

        // Removing a line leaves the arrows right
        files.RemoveRenameReplacementCommand.Execute(second);
        Assert.False(first.CanMoveUp);
        Assert.False(first.CanMoveDown);
        Assert.Empty(host.Renamer.Renamed);
    }

    [AvaloniaFact]
    public void Batch_rename_previews_asks_renames_and_the_list_follows()
    {
        var host = Sample("a clip.mp4", "b clip.mp4", "keep.mp4");
        var files = host.ViewModel.Files;
        Check(files, "a clip.mp4", "b clip.mp4");

        files.ShowRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Border>(host, "RenameDialog").IsEffectivelyVisible);
        Assert.Equal("Rename 2 checked files", files.RenameTitle);
        Assert.False(files.RequestRenameCommand.CanExecute(null)); // nothing changes yet

        files.RenameReplacements[0].Find = " ";
        files.RenameReplacements[0].ReplaceWith = "_";
        files.RenameNumbering = true;

        Assert.Equal(["a_clip_001.mp4", "b_clip_002.mp4"], files.RenamePreview.Select(p => p.NewName));
        Assert.Equal("2 to rename - 0 unchanged - 0 problems", files.RenameSummary);
        Assert.Empty(host.Renamer.Renamed);

        files.RequestRenameCommand.Execute(null);
        Assert.True(files.IsRenameConfirmVisible);
        Assert.StartsWith("Rename 2 files on disk?", files.RenameConfirmText, StringComparison.Ordinal);
        Assert.Empty(host.Renamer.Renamed);

        files.ConfirmRenameCommand.Execute(null);
        TestHost.RunUntil(() => files.HasRenameResult);

        Assert.Equal([(@"D:\M\a clip.mp4", @"D:\M\a_clip_001.mp4"), (@"D:\M\b clip.mp4", @"D:\M\b_clip_002.mp4")], host.Renamer.Renamed);
        // The dialog stays open with the result and the files under their new names, ready for another rename (user 2026-11-04)
        Assert.True(files.IsRenameVisible);
        Assert.Equal("2 files renamed.", files.RenameResultText);
        Assert.True(files.IsRenameEditing);
        Assert.True(Find<Button>(host, "RenameUndoButton").IsEffectivelyVisible);
        Assert.Equal(["a_clip_001.mp4", "b_clip_002.mp4"], files.RenamePreview.Select(p => p.OldName));
        Assert.Equal("Close", files.RenameCloseText);
        Assert.Equal(["a_clip_001.mp4", "b_clip_002.mp4", "keep.mp4"], FileNames(files));
        Assert.Equal(2, files.List.CheckedCount); // checks follow the files
        Assert.Equal(0, files.List.AlertFileCount); // no spaces left

        // Undo (from the dialog) puts the old names back; the dialog follows again
        Assert.True(files.UndoLastRenameCommand.CanExecute(null));
        Find<Button>(host, "RenameUndoButton").Command!.Execute(null);
        TestHost.RunUntil(() => files.RenameResultText.StartsWith("Old names", StringComparison.Ordinal));
        Assert.Equal("Old names restored (2 files).", files.RenameResultText);
        Assert.Equal(["a clip.mp4", "b clip.mp4"], files.RenamePreview.Select(p => p.OldName));
        Assert.Equal(["a clip.mp4", "b clip.mp4", "keep.mp4"], FileNames(files));
        Assert.False(files.UndoLastRenameCommand.CanExecute(null));

        files.CloseRenameCommand.Execute(null);
        Assert.False(files.IsRenameVisible);
    }

    [AvaloniaFact]
    public void Several_renames_in_a_row_without_closing_the_dialog()
    {
        // User's example (2026-11-04): first ba2 -> a2, then all three -> c1, c2, c3, in one flow
        var host = Sample("a1.png", "ba2.png", "a3.png");
        var files = host.ViewModel.Files;
        Check(files, "a1.png", "ba2.png", "a3.png");
        files.ShowRenameCommand.Execute(null);

        files.RenameReplacements[0].Find = "ba2";
        files.RenameReplacements[0].ReplaceWith = "a2";
        Assert.Equal(["a1.png", "a3.png", "ba2.png>a2.png"], files.RenamePreview.Select(p => p.NewName.Length == 0 ? p.OldName : $"{p.OldName}>{p.NewName}"));
        files.RequestRenameCommand.Execute(null);
        files.ConfirmRenameCommand.Execute(null);
        TestHost.RunUntil(() => files.HasRenameResult);
        Assert.Equal("1 file renamed.", files.RenameResultText);

        // Still open, refreshed: the files in the new list order a1, a2, a3
        Assert.True(files.IsRenameVisible);
        Assert.Equal(["a1.png", "a2.png", "a3.png"], files.RenamePreview.Select(p => p.OldName));

        files.RenameReplacements[0].Find = "";
        files.RenameReplacements[0].ReplaceWith = "";
        files.RenameBaseName = "c";
        files.RenameNumberSeparator = "";
        files.RenameNumberDigits = 1;
        Assert.Equal(["c1.png", "c2.png", "c3.png"], files.RenamePreview.Select(p => p.NewName));
        files.RequestRenameCommand.Execute(null);
        files.ConfirmRenameCommand.Execute(null);
        TestHost.RunUntil(() => files.RenameResultText == "3 files renamed.");

        Assert.Equal(["c1.png", "c2.png", "c3.png"], FileNames(files));
        Assert.Equal(["c1.png", "c2.png", "c3.png"], files.RenamePreview.Select(p => p.OldName));
        Assert.Empty(files.RenameFailures);
    }

    [AvaloniaFact]
    public void A_file_open_in_another_program_says_so_in_Status_and_offers_Task_Manager()
    {
        var host = Sample("a.mp4", "b.mp4");
        var files = host.ViewModel.Files;
        Check(files, "a.mp4", "b.mp4");
        host.Renamer.InUse[@"D:\M\a.mp4"] = ["Adobe Premiere Pro (Premiere.exe)"];
        files.ShowRenameCommand.Execute(null);
        files.RenameBaseName = "shot";
        files.RequestRenameCommand.Execute(null);
        files.ConfirmRenameCommand.Execute(null);
        TestHost.RunUntil(() => files.HasRenameResult);

        Assert.Equal("1 file renamed, 1 file not renamed.", files.RenameResultText);
        var row = files.RenamePreview.Single(r => r.OldName == "a.mp4");
        Assert.Equal("Open in a program", row.StatusText); // short in the column (user 2026-11-04)
        Assert.Equal("Not renamed: Open in Adobe Premiere Pro (Premiere.exe): close the file there, then rename again", row.StatusTip);
        Assert.True(row.IsProblem);
        Assert.True(row.WillRename); // it can be tried again
        var taskManager = Find<Button>(host, "RenameTaskManagerButton");
        Assert.True(taskManager.IsEffectivelyVisible);
        taskManager.Command!.Execute(null);
        Assert.Equal(1, host.Shell.TaskManagerOpened);

        // The program was closed: renaming again works and the button goes away
        host.Renamer.InUse.Clear();
        files.RequestRenameCommand.Execute(null);
        files.ConfirmRenameCommand.Execute(null);
        TestHost.RunUntil(() => files.RenameResultText == "1 file renamed.");
        Assert.False(files.IsRenameFileInUse);
        Assert.Equal(["shot_001.mp4", "shot_002.mp4"], FileNames(files));
    }

    [AvaloniaFact]
    public void The_minus_at_the_end_of_a_row_leaves_the_file_out_and_clears_its_check()
    {
        var host = Sample("a.mp4", "b.mp4", "c.mp4");
        var files = host.ViewModel.Files;
        Check(files, "a.mp4", "b.mp4", "c.mp4");
        files.ShowRenameCommand.Execute(null);
        files.RenameBaseName = "shot";
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["shot_001.mp4", "shot_002.mp4", "shot_003.mp4"], files.RenamePreview.Select(p => p.NewName));

        var minus = host.Window.GetVisualDescendants().OfType<Button>().Where(b => b.Name == "RenameRemoveRowButton").ToList();
        Assert.Equal(3, minus.Count);
        minus[1].Command!.Execute(minus[1].CommandParameter); // b.mp4
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(["a.mp4", "c.mp4"], files.RenamePreview.Select(p => p.OldName));
        Assert.Equal(["shot_001.mp4", "shot_002.mp4"], files.RenamePreview.Select(p => p.NewName)); // numbers follow
        Assert.Equal("Rename 2 checked files", files.RenameTitle);
        Assert.Equal(2, files.List.CheckedCount);
        Assert.False(files.List.FindFile(@"D:\M\b.mp4")!.IsChecked);

        files.RemoveFromRenameCommand.Execute(files.RenamePreview[0]);
        files.RemoveFromRenameCommand.Execute(files.RenamePreview[0]);
        Assert.False(files.IsRenameVisible); // the last file closes the dialog
        Assert.Equal(0, files.List.CheckedCount);
        Assert.Empty(host.Renamer.Renamed);
    }

    [AvaloniaFact]
    public void Names_freed_by_the_same_rename_are_used_in_a_safe_order()
    {
        // a, b, shot_002 -> shot_001, shot_002, shot_003: b waits until shot_002 has moved (found on the published exe, 2026-11-04)
        var host = Sample("a.mp4", "b.mp4", "shot_002.mp4");
        var files = host.ViewModel.Files;
        Check(files, "a.mp4", "b.mp4", "shot_002.mp4");
        files.ShowRenameCommand.Execute(null);
        files.RenameBaseName = "shot";
        files.RequestRenameCommand.Execute(null);
        files.ConfirmRenameCommand.Execute(null);
        TestHost.RunUntil(() => files.HasRenameResult);

        Assert.Equal("3 files renamed.", files.RenameResultText);
        Assert.Equal(["shot_001.mp4", "shot_002.mp4", "shot_003.mp4"], FileNames(files));
        Assert.Equal((@"D:\M\b.mp4", @"D:\M\shot_002.mp4"), host.Renamer.Renamed[^1]);
    }

    [AvaloniaFact]
    public void Basic_mode_renames_the_whole_name_and_hides_the_other_options()
    {
        var host = Sample("clip 7.mov", "b.mp4");
        var files = host.ViewModel.Files;
        Check(files, "clip 7.mov");

        files.ShowRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal("clip 7", files.RenameBaseName); // one file: its name, ready to edit
        Assert.False(files.IsRenameAdvancedOpen);
        Assert.False(Find<Expander>(host, "RenameAdvanced").IsExpanded);
        Assert.Equal("The extension stays as it is.", files.RenameBaseNameHint);

        files.RenameBaseName = "Interview";
        Assert.Equal(["Interview.mov"], files.RenamePreview.Select(p => p.NewName));
        Assert.True(files.RequestRenameCommand.CanExecute(null));
        files.CloseRenameCommand.Execute(null);

        // Several files: an empty name, and numbers are added
        Check(files, "b.mp4");
        files.ShowRenameCommand.Execute(null);
        Assert.Equal("", files.RenameBaseName);
        Assert.StartsWith("Leave it empty", files.RenameBaseNameHint, StringComparison.Ordinal);
        files.RenameBaseName = "Day1";
        Assert.Equal("The 2 files get this name with a number: Day1_001, Day1_002... The extensions stay.", files.RenameBaseNameHint);
        Assert.Equal(["Day1_001.mp4", "Day1_002.mov"], files.RenamePreview.Select(p => p.NewName));
    }

    [AvaloniaFact]
    public void Order_of_the_files_can_be_changed_with_arrows_and_by_dragging_and_the_numbers_follow_it()
    {
        var host = Sample("a.mov", "b.mov", "c.mov");
        var files = host.ViewModel.Files;
        Check(files, "a.mov", "b.mov", "c.mov");
        files.ShowRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<DockPanel>(host, "RenameOrderBar").IsEffectivelyVisible);
        files.RenameBaseName = "Shot";
        string[] Order() => [.. files.RenamePreview.Select(p => $"{p.OldName}>{p.NewName}")];
        Assert.Equal(["a.mov>Shot_001.mov", "b.mov>Shot_002.mov", "c.mov>Shot_003.mov"], Order());

        // Arrow buttons act on the selected row
        Assert.False(files.MoveRenameUpCommand.CanExecute(null)); // nothing selected
        files.SelectedRenameRow = files.RenamePreview[2];
        Find<Button>(host, "RenameMoveUpButton").Command!.Execute(null);
        Assert.Equal(["a.mov>Shot_001.mov", "c.mov>Shot_002.mov", "b.mov>Shot_003.mov"], Order());
        Assert.Equal("c.mov", files.SelectedRenameRow?.OldName); // the moved file stays selected
        files.MoveRenameToTopCommand.Execute(null);
        Assert.Equal(["c.mov>Shot_001.mov", "a.mov>Shot_002.mov", "b.mov>Shot_003.mov"], Order());
        Assert.False(files.MoveRenameUpCommand.CanExecute(null));
        Assert.True(files.MoveRenameToBottomCommand.CanExecute(null));

        // Alt+Down from the keyboard
        Dispatcher.UIThread.RunJobs();
        var list = Find<ListBox>(host, "RenamePreviewList");
        list.ContainerFromIndex(0)!.Focus();
        host.Window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Alt);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["a.mov>Shot_001.mov", "c.mov>Shot_002.mov", "b.mov>Shot_003.mov"], Order());

        // Drag: press on the last row, move over the first one, release
        Dispatcher.UIThread.RunJobs();
        host.Window.CaptureRenderedFrame()?.Dispose();
        Avalonia.Point Center(int index)
        {
            var item = list.ContainerFromIndex(index)!;
            return item.TranslatePoint(new Avalonia.Point(40, item.Bounds.Height / 2), host.Window)!.Value;
        }

        host.Window.MouseDown(Center(2), MouseButton.Left);
        host.Window.MouseMove(Center(1), RawInputModifiers.LeftMouseButton);
        Dispatcher.UIThread.RunJobs();
        host.Window.CaptureRenderedFrame()?.Dispose();
        host.Window.MouseMove(Center(0), RawInputModifiers.LeftMouseButton);
        host.Window.MouseUp(Center(0), MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(["b.mov>Shot_001.mov", "a.mov>Shot_002.mov", "c.mov>Shot_003.mov"], Order());

        files.ResetRenameOrderCommand.Execute(null);
        Assert.Equal(["a.mov>Shot_001.mov", "b.mov>Shot_002.mov", "c.mov>Shot_003.mov"], Order());

        // The chosen order is what gets renamed
        files.SelectedRenameRow = files.RenamePreview[1];
        files.MoveRenameToTopCommand.Execute(null);
        files.RequestRenameCommand.Execute(null);
        files.ConfirmRenameCommand.Execute(null);
        TestHost.RunUntil(() => files.HasRenameResult);
        Assert.Contains((@"D:\M\b.mov", @"D:\M\Shot_001.mov"), host.Renamer.Renamed);
        Assert.Contains((@"D:\M\a.mov", @"D:\M\Shot_002.mov"), host.Renamer.Renamed);
    }

    [AvaloniaFact]
    public void One_file_has_no_order_controls()
    {
        var host = Sample("a.mov", "b.mov");
        var files = host.ViewModel.Files;
        Check(files, "a.mov");
        files.ShowRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(files.CanReorderRename);
        Assert.False(Find<DockPanel>(host, "RenameOrderBar").IsVisible);
    }

    [AvaloniaFact]
    public void Existing_names_are_skipped_and_reported()
    {
        var host = Sample("a.mp4", "b.mp4");
        var files = host.ViewModel.Files;
        Check(files, "a.mp4", "b.mp4");
        host.Renamer.Existing.Add(@"D:\M\x_b.mp4");

        files.ShowRenameCommand.Execute(null);
        files.RenamePrefix = "x_";
        files.RequestRenameCommand.Execute(null);
        files.ConfirmRenameCommand.Execute(null);
        TestHost.RunUntil(() => files.HasRenameResult);

        Assert.Equal("1 file renamed, 1 file not renamed.", files.RenameResultText);
        Assert.Equal(["b.mp4: \"x_b.mp4\" already exists (never overwritten)"], files.RenameFailures);
        Assert.True(files.IsRenameVisible); // a file was not renamed: the dialog stays open to show why
        Assert.True(Find<TextBlock>(host, "RenameResultTextBlock").IsEffectivelyVisible);
        Assert.Equal(["b.mp4", "x_a.mp4"], FileNames(files));
    }

    [AvaloniaFact]
    public void Problems_in_the_preview_are_not_renamed()
    {
        var host = Sample("a.mp4", "b.mp4", "c.mp4");
        var files = host.ViewModel.Files;
        Check(files, "a.mp4", "b.mp4", "c.mp4");

        files.ShowRenameCommand.Execute(null);
        files.RenameReplacements[0].Find = "a";
        files.RenameReplacements[0].ReplaceWith = "b";

        Assert.Equal("0 to rename - 2 unchanged - 1 problem", files.RenameSummary);
        Assert.True(files.RenamePreview[0].IsProblem);
        Assert.False(files.RequestRenameCommand.CanExecute(null));

        files.RenameReplacements[0].ReplaceWith = "a?";
        Assert.Equal("\"?\" is not allowed in file names", files.RenamePreview[0].StatusText);

        files.RenameUseRegex = true;
        files.RenameReplacements[0].Find = "([";
        Assert.StartsWith("The regular expression", files.RenameError, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Fix_names_suggests_a_replacement_for_each_flagged_character_of_the_checked_files_only()
    {
        var host = Sample("voice over #2.wav", "loop_A&B.mov", "caf\u00E9.mp4");
        var files = host.ViewModel.Files;
        Check(files, "voice over #2.wav", "caf\u00E9.mp4");

        files.ShowFixNamesCommand.Execute(null);
        Assert.True(files.IsRenameAdvancedOpen); // the replacements are under "Advanced"
        Assert.Equal("", files.RenameBaseName);
        Assert.StartsWith("Leave it empty", files.RenameBaseNameHint, StringComparison.Ordinal);

        Assert.Equal("Fix names of 2 checked files", files.RenameTitle);
        Assert.Equal([(" ", "_"), ("\u00E9", "e"), ("#", "_")], files.RenameReplacements.Select(r => (r.Find, r.ReplaceWith)));
        Assert.Equal(["voice_over__2.wav", "cafe.mp4"], files.RenamePreview.Select(p => p.NewName).Order(StringComparer.Ordinal).Reverse());
        Assert.True(Find<Button>(host, "FixNamesButton").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Fix_names_without_flagged_characters_says_so()
    {
        var host = Sample("ok.mp4");
        var files = host.ViewModel.Files;
        Check(files, "ok.mp4");

        files.ShowFixNamesCommand.Execute(null);

        Assert.False(files.IsRenameVisible);
        Assert.Equal("None of the checked files has characters to fix.", files.RenameNotice);
    }

    [AvaloniaFact]
    public void Rename_with_nothing_checked_asks_to_check_files_first()
    {
        var host = Sample("a.mp4");

        host.ViewModel.Files.ShowRenameCommand.Execute(null);

        Assert.False(host.ViewModel.Files.IsRenameVisible);
        Assert.Equal("Check the files to rename first.", host.ViewModel.Files.RenameNotice);
    }

    [AvaloniaFact]
    public void Only_the_checked_files_shown_by_the_filter_are_renamed()
    {
        var host = Sample("a.mp4", "b.mov");
        var files = host.ViewModel.Files;
        Check(files, "a.mp4", "b.mov");
        files.QuickSearchText = "*.mov";

        files.ShowRenameCommand.Execute(null);

        Assert.Equal("Rename 1 checked file", files.RenameTitle);
        Assert.Equal(["b.mov"], files.RenamePreview.Select(p => p.OldName));
    }

    [AvaloniaFact]
    public void A_running_rename_shows_progress_and_can_be_cancelled()
    {
        var host = Sample("a.mp4", "b.mp4");
        var files = host.ViewModel.Files;
        Check(files, "a.mp4", "b.mp4");
        using var gate = new ManualResetEventSlim(false);
        host.Renamer.Gate = gate;

        files.ShowRenameCommand.Execute(null);
        files.RenameSuffix = "_x";
        files.RequestRenameCommand.Execute(null);
        files.ConfirmRenameCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(files.IsRenaming);
        Assert.True(Find<ProgressBar>(host, "RenameBusyBar").IsEffectivelyVisible);
        Assert.Equal("Renaming 2 files...", files.RenameProgressText);
        Assert.False(Find<Button>(host, "RenameCloseButton").IsEnabled);

        files.CancelRenameRunCommand.Execute(null);
        gate.Set();
        TestHost.RunUntil(() => files.HasRenameResult && !files.IsRenaming);

        Assert.Equal("0 files renamed, 2 files not renamed (cancelled).", files.RenameResultText);
        Assert.Empty(files.RenameFailures); // cancelled files are not listed as errors
        Assert.True(files.IsRenameEditing); // the dialog stays usable
        Assert.Empty(host.Renamer.Renamed);
        Assert.False(files.IsRenaming);
    }

    [AvaloniaFact]
    public void Enter_edits_the_name_in_the_list_and_Enter_renames()
    {
        var host = Sample("old name.mp4", "z.mp4");
        var files = host.ViewModel.Files;
        var list = Find<ListBox>(host, "FileList");
        files.SelectedRow = files.Rows.Single(r => r.Name == "old name.mp4");
        Dispatcher.UIThread.RunJobs();
        list.ContainerFromIndex(files.Rows.IndexOf(files.SelectedRow!))!.Focus();

        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        host.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();

        var row = files.Rows.Single(r => r.Name == "old name.mp4");
        Assert.True(row.IsEditing);
        var box = list.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "RowEditBox" && t.IsEffectivelyVisible);
        Assert.True(box.IsFocused);
        Assert.Equal("old name", box.SelectedText); // the extension is not selected, like Explorer

        host.Window.KeyTextInput("new");
        host.Window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None); // the Space key reaches the box, it does not check the row
        host.Window.KeyTextInput(" name");
        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        TestHost.RunUntil(() => files.RenameNotice.Length > 0);

        Assert.Equal([(@"D:\M\old name.mp4", @"D:\M\new name.mp4")], host.Renamer.Renamed);
        Assert.Equal("Renamed \"old name.mp4\" to \"new name.mp4\".", files.RenameNotice);
        Assert.Contains("new name.mp4", FileNames(files));
        Assert.Equal(0, files.List.CheckedCount);
        Assert.True(files.UndoLastRenameCommand.CanExecute(null));

        // The renamed row keeps the keyboard focus, so Ctrl+Z (and the other list keys) work right away
        Assert.Equal("new name.mp4", files.SelectedRow?.Name);
        host.Window.KeyPressQwerty(PhysicalKey.Z, RawInputModifiers.Control);
        TestHost.RunUntil(() => files.RenameNotice.StartsWith("Old names", StringComparison.Ordinal));
        Assert.Equal((@"D:\M\new name.mp4", @"D:\M\old name.mp4"), host.Renamer.Renamed[^1]);
    }

    [AvaloniaFact]
    public void Arrow_keys_at_the_ends_of_the_name_keep_the_edit_open()
    {
        var host = Sample("b.mp4", "old.mp4", "z.mp4");
        var files = host.ViewModel.Files;
        var list = Find<ListBox>(host, "FileList");
        files.SelectedRow = files.Rows.Single(r => r.Name == "old.mp4");
        Dispatcher.UIThread.RunJobs();
        list.ContainerFromIndex(files.Rows.IndexOf(files.SelectedRow!))!.Focus();
        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        host.Window.KeyReleaseQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        var row = files.Rows.Single(r => r.Name == "old.mp4");
        var box = list.GetVisualDescendants().OfType<TextBox>().Single(t => t.Name == "RowEditBox" && t.IsEffectivelyVisible);

        foreach (var key in new[] { PhysicalKey.ArrowLeft, PhysicalKey.ArrowLeft, PhysicalKey.ArrowLeft, PhysicalKey.ArrowLeft, PhysicalKey.ArrowLeft,
                     PhysicalKey.Home, PhysicalKey.ArrowUp, PhysicalKey.End, PhysicalKey.ArrowRight, PhysicalKey.ArrowRight, PhysicalKey.ArrowDown })
        {
            host.Window.KeyPressQwerty(key, RawInputModifiers.None);
            Dispatcher.UIThread.RunJobs();
            Assert.True(row.IsEditing, $"edit closed by {key}");
            Assert.True(box.IsFocused, $"focus lost by {key}");
        }

        host.Window.KeyPressQwerty(PhysicalKey.Home, RawInputModifiers.None);
        host.Window.KeyTextInput("x");
        Assert.Equal("xold.mp4", box.Text);
        Assert.Empty(host.Renamer.Renamed);
        Assert.Same(row, files.SelectedRow);
    }

    [AvaloniaFact]
    public void Escape_cancels_the_edit_and_a_bad_name_is_refused()
    {
        var host = Sample("a.mp4");
        var files = host.ViewModel.Files;
        var row = files.Rows.Single(r => r.Name == "a.mp4");
        files.SelectedRow = row;

        files.RenameSelectedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.True(row.IsEditing);
        host.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.False(row.IsEditing);

        files.BeginEditSelected();
        row.EditName = "a:b.mp4";
        files.CommitEditAsync(row).GetAwaiter().GetResult(); // refused before any I/O: completes at once

        Assert.Equal("Not renamed: \":\" is not allowed in file names.", files.RenameNotice);
        Assert.Empty(host.Renamer.Renamed);
    }

    [AvaloniaFact]
    public void Edit_menu_has_the_rename_commands()
    {
        var host = Sample("a.mp4");
        var items = Find<MenuItem>(host, "EditMenu").Items.OfType<MenuItem>().Where(m => m.Name is not null).ToDictionary(m => m.Name!, m => m);

        Assert.Equal(Avalonia.Input.Key.Enter, items["RenameSelectedMenuItem"].InputGesture?.Key);
        Assert.Equal("Ctrl+Z", items["UndoRenameMenuItem"].InputGesture?.ToString());
        Assert.NotNull(items["RenameCheckedMenuItem"].Command);
        Assert.NotNull(items["FixNamesMenuItem"].Command);
    }
}
