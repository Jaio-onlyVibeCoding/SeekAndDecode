using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Transfers;

namespace SeekAndDecode.UI.Tests;

/// <summary>Copy to... and Move to... of the checked files (spec/35 "Copy and Move", decisions R2-1 (2), R2-8).</summary>
public class TransferUiTests
{
    private static (TestHost Host, FilesPageViewModel Files) Sample(Func<SeekAndDecode.Core.Settings.AppSettings, SeekAndDecode.Core.Settings.AppSettings>? settings = null)
    {
        var host = settings is null ? new TestHost() : new TestHost(savedSettings: settings);
        host.Window.Width = 1400;
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mov", 100).File(@"D:\M\b.mov", 200).File(@"D:\M\Out\x.mov", 5);
        host.Import(@"D:\M");
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        files.ShowFunctionsToolbar = true;
        Dispatcher.UIThread.RunJobs();
        return (host, files);
    }

    private static void Check(FilesPageViewModel files, params string[] paths)
    {
        foreach (var path in paths)
        {
            files.List.SetChecked(files.List.FindFile(path)!, true);
        }

        files.InvertCheckedCommand.Execute(null); // refresh the states through a command, then back
        files.InvertCheckedCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
    }

    private static void ChooseFolder(FilesPageViewModel files, string folder)
    {
        files.TransferFolder = folder;
        TestHost.RunUntil(() => !files.IsTransferChecking && files.TransferPreview.Count > 0 && files.TransferSummary.Length > 0);
    }

    private static void Run(FilesPageViewModel files)
    {
        Assert.True(files.RequestTransferCommand.CanExecute(null));
        files.RequestTransferCommand.Execute(null);
        Assert.True(files.IsTransferConfirmVisible);
        files.ConfirmTransferCommand.Execute(null);
        TestHost.RunUntil(() => !files.IsTransferring && files.HasTransferResult && !files.IsTransferChecking);
    }

    [AvaloniaFact]
    public void The_toolbar_buttons_need_checked_files_and_open_the_dialog()
    {
        var (host, files) = Sample();
        var copy = host.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "CopyCheckedButton");
        var move = host.Window.GetVisualDescendants().OfType<Button>().Single(b => b.Name == "MoveCheckedButton");
        Assert.False(copy.IsEffectivelyEnabled);
        Assert.False(move.IsEffectivelyEnabled);

        Check(files, @"D:\M\a.mov");
        Assert.True(copy.IsEffectivelyEnabled);
        copy.Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.True(files.IsTransferVisible);
        Assert.True(files.IsAnyDialogOpen);
        Assert.Equal("Copy 1 checked file", files.TransferTitle);
        Assert.Equal("Choose the target folder.", files.TransferSummary);
        Assert.False(files.RequestTransferCommand.CanExecute(null));
        Assert.True(host.Window.GetVisualDescendants().OfType<Border>().Single(b => b.Name == "TransferDialog").IsEffectivelyVisible);
    }

    [AvaloniaFact]
    public void Copy_into_a_listed_folder_lists_the_copy_and_keeps_the_original()
    {
        var (host, files) = Sample();
        Check(files, @"D:\M\a.mov", @"D:\M\b.mov");
        files.ShowCopyCommand.Execute(null);
        ChooseFolder(files, @"D:\M\Out");
        Assert.Equal(["Will be copied", "Will be copied"], files.TransferPreview.Select(r => r.StatusText));
        Assert.Equal("2 files to copy", files.TransferSummary);

        Run(files);

        Assert.Equal([@"D:\M\Out\a.mov", @"D:\M\Out\b.mov"], host.Transfer.Done.Select(d => d.Target));
        Assert.All(host.Transfer.Done, d => Assert.False(d.Move));
        Assert.Equal("2 files copied.", files.TransferResultText);
        Assert.NotNull(files.List.FindFile(@"D:\M\a.mov"));
        Assert.NotNull(files.List.FindFile(@"D:\M\Out\a.mov"));
        Assert.False(files.CanUndoMove);
        // The dialog stays open; copying again would meet the names just copied
        Assert.True(files.IsTransferVisible);
        Assert.All(files.TransferPreview, r => Assert.True(r.IsProblem));
    }

    [AvaloniaFact]
    public void Copy_to_a_folder_not_in_the_list_does_not_list_the_copies()
    {
        var (host, files) = Sample();
        Check(files, @"D:\M\a.mov");
        files.ShowCopyCommand.Execute(null);
        ChooseFolder(files, @"E:\Delivery");
        Run(files);

        Assert.Single(host.Transfer.Done);
        Assert.Null(files.List.FindFile(@"E:\Delivery\a.mov"));
        Assert.Equal(3, files.List.FileCount);
    }

    [AvaloniaFact]
    public void Move_follows_the_files_in_the_list_and_Undo_brings_them_back()
    {
        var (host, files) = Sample();
        Check(files, @"D:\M\a.mov");
        files.ShowMoveCommand.Execute(null);
        Assert.Equal("Move 1 checked file", files.TransferTitle);
        ChooseFolder(files, @"E:\Delivery");
        Assert.Equal("Will be moved", files.TransferPreview[0].StatusText);

        Run(files);

        var item = Assert.Single(host.Transfer.Done);
        Assert.True(item.Move);
        Assert.Equal("1 file moved.", files.TransferResultText);
        Assert.Null(files.List.FindFile(@"D:\M\a.mov"));
        Assert.True(files.List.FindFile(@"E:\Delivery\a.mov")!.IsChecked);
        Assert.True(files.CanUndoMove);
        Assert.Equal("Already in this folder", files.TransferPreview[0].StatusText);

        files.UndoLastMoveCommand.Execute(null);
        TestHost.RunUntil(() => !files.IsTransferring && files.TransferResultText.StartsWith("Undo", StringComparison.Ordinal));

        Assert.Equal(new TransferItemShape(@"E:\Delivery\a.mov", @"D:\M\a.mov", true, false), Shape(host.Transfer.Done[^1]));
        Assert.NotNull(files.List.FindFile(@"D:\M\a.mov"));
        Assert.Null(files.List.FindFile(@"E:\Delivery\a.mov"));
        Assert.Equal("Undo: 1 file moved back.", files.TransferResultText);
        Assert.False(files.CanUndoMove);
    }

    [AvaloniaFact]
    public void A_taken_name_is_left_out_or_numbered_and_Replace_is_offered_only_with_the_overwrite_setting()
    {
        var (host, files) = Sample();
        host.Transfer.Existing.Add(@"E:\Delivery\a.mov");
        Check(files, @"D:\M\a.mov");
        files.ShowCopyCommand.Execute(null);
        ChooseFolder(files, @"E:\Delivery");

        Assert.Equal("Name taken in that folder: left out", files.TransferPreview[0].StatusText);
        Assert.False(files.RequestTransferCommand.CanExecute(null));
        Assert.DoesNotContain(files.TransferNameChoices, c => c.Value == NameTakenChoice.Replace);
        Assert.Contains("Allow overwriting files", files.TransferNameChoiceHint, StringComparison.Ordinal);

        files.SelectedTransferNameChoice = files.TransferNameChoices.Single(c => c.Value == NameTakenChoice.Number);
        TestHost.RunUntil(() => !files.IsTransferChecking && files.TransferPreview[0].TargetName == "a_2.mov");
        Run(files);
        Assert.Equal(@"E:\Delivery\a_2.mov", Assert.Single(host.Transfer.Done).Target);

        var (_, allowed) = Sample(s => s with { AllowOverwritingFiles = true });
        Check(allowed, @"D:\M\a.mov");
        allowed.ShowCopyCommand.Execute(null);
        Assert.Contains(allowed.TransferNameChoices, c => c.Value == NameTakenChoice.Replace);
    }

    [AvaloniaFact]
    public void A_missing_folder_and_a_file_open_in_a_program_say_why()
    {
        var (host, files) = Sample();
        host.Transfer.MissingFolders.Add(@"E:\Gone");
        host.Transfer.InUse[@"D:\M\a.mov"] = ["Adobe Premiere Pro (Premiere.exe)"];
        Check(files, @"D:\M\a.mov");
        files.ShowMoveCommand.Execute(null);

        ChooseFolder(files, @"E:\Gone");
        Assert.Equal("The folder is not there or cannot be reached.", files.TransferSummary);
        Assert.False(files.RequestTransferCommand.CanExecute(null));

        ChooseFolder(files, @"E:\Delivery");
        Run(files);
        Assert.Equal("0 files moved, 1 not moved.", files.TransferResultText);
        Assert.Contains("Premiere", Assert.Single(files.TransferFailures), StringComparison.Ordinal);
        Assert.True(files.IsTransferFileInUse);
        Assert.NotNull(files.List.FindFile(@"D:\M\a.mov"));
    }

    private sealed record TransferItemShape(string Source, string Target, bool Move, bool Replace);

    /// <summary>Puts a conversion of the file in the queue, waiting (the queue waits for Start).</summary>
    private static void Queue(TestHost host, string path)
    {
        var source = new SeekAndDecode.Core.Conversion.ConversionSource(path, new SeekAndDecode.Core.Media.MediaInfo { Kind = SeekAndDecode.Core.Listing.MediaKind.Video });
        host.Queue.Add([new SeekAndDecode.Core.Queue.ConversionJob(new([source]), "mp4", new(), new(), @"F:\Out\" + Path.GetFileNameWithoutExtension(path) + ".mp4")]);
        Assert.False(host.Queue.State.Snapshot().Single().IsFinished);
    }

    [AvaloniaFact]
    public void A_file_queued_after_the_preview_is_not_moved()
    {
        var (host, files) = Sample();
        Check(files, @"D:\M\a.mov");
        files.ShowMoveCommand.Execute(null);
        ChooseFolder(files, @"E:\Delivery");
        Assert.Equal("Will be moved", files.TransferPreview[0].StatusText);

        Queue(host, @"D:\M\a.mov");
        Run(files);

        Assert.Empty(host.Transfer.Done);
        Assert.NotNull(files.List.FindFile(@"D:\M\a.mov"));
        Assert.Contains("a.mov: Used by a conversion in the Render Queue", files.TransferFailures);
        Assert.False(files.CanUndoMove);
    }

    [AvaloniaFact]
    public void Undo_from_the_menu_shows_its_progress_and_keeps_a_queued_file_for_another_Undo()
    {
        var (host, files) = Sample();
        Check(files, @"D:\M\a.mov", @"D:\M\b.mov");
        files.ShowMoveCommand.Execute(null);
        ChooseFolder(files, @"E:\Delivery");
        Run(files);
        Assert.Equal(2, host.Transfer.Done.Count);
        files.CloseTransferCommand.Execute(null);
        Queue(host, @"E:\Delivery\a.mov");

        files.UndoLastMoveCommand.Execute(null);
        Assert.True(files.IsTransferVisible);
        Assert.Equal("Undo last move", files.TransferTitle);
        TestHost.RunUntil(() => !files.IsTransferring && files.TransferResultText.StartsWith("Undo", StringComparison.Ordinal));

        Assert.Equal("Undo: 1 file moved back, 1 file not moved back (Undo again to retry).", files.TransferResultText);
        Assert.Contains("a.mov: Used by a conversion in the Render Queue", files.TransferFailures);
        Assert.NotNull(files.List.FindFile(@"D:\M\b.mov"));
        Assert.NotNull(files.List.FindFile(@"E:\Delivery\a.mov"));
        Assert.True(files.CanUndoMove);
        Assert.Equal(3, host.Transfer.Done.Count);
        Assert.Equal(new TransferItemShape(@"E:\Delivery\b.mov", @"D:\M\b.mov", true, false), Shape(host.Transfer.Done[^1]));
    }

    private static TransferItemShape Shape(SeekAndDecode.Infrastructure.IO.TransferItem item) => new(item.Source, item.Target, item.Move, item.Replace);
}
