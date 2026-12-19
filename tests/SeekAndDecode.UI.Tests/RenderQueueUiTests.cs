using Avalonia;
using Avalonia.Automation;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Render Queue panel (spec/60): Convert from the list, options, Add to queue, the shared queue, conflicts, closing while jobs run.</summary>
public class RenderQueueUiTests
{
    private static TestHost Sample(params string[] files)
    {
        var host = new TestHost();
        host.Window.Show();
        foreach (var file in files.Length > 0 ? files : [@"D:\M\a.mp4", @"D:\M\b.mp4", @"D:\M\c.mp4"])
        {
            host.Lister.File(file, 1000);
        }

        host.Import(Path.GetDirectoryName(files.Length > 0 ? files[0] : @"D:\M\a.mp4")!);
        host.Settle();
        return host;
    }

    private static RenderQueueViewModel Panel(TestHost host) => host.ViewModel.Files.RenderQueue!;

    private static FileRowViewModel Row(TestHost host, string name) => host.ViewModel.Files.Rows.First(r => r.Name == name);

    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static Control RowPart(TestHost host, string rowName, string partName)
    {
        var list = Find<ListBox>(host, "FileList");
        var item = list.GetVisualDescendants().OfType<ListBoxItem>().First(i => i.DataContext is FileRowViewModel r && r.Name == rowName);
        return item.GetVisualDescendants().OfType<Control>().First(c => c.Name == partName);
    }

    private static void Click(TestHost host, Control control)
    {
        host.Window.UpdateLayout();
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(center, MouseButton.Left);
        host.Window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Add to queue, then Start (the button), and waits until the runner has started <paramref name="running"/> jobs.</summary>
    private static void AddToQueue(TestHost host, int running)
    {
        var panel = Panel(host);
        Assert.True(panel.CanAddToQueue);
        panel.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
        Refresh(host);
        if (!panel.IsRunning)
        {
            Click(host, Find<Button>(host, "StartPauseButton"));
        }

        TestHost.RunUntil(() => host.Runner.Started.Count >= running);
        Refresh(host);
    }

    private static void Refresh(TestHost host)
    {
        Panel(host).Tick();
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
    }

    private static void WaitForStatus(TestHost host, string name, JobStatus status)
    {
        TestHost.RunUntil(() =>
        {
            Panel(host).Tick();
            return Panel(host).Jobs.Any(j => j.Name == name && j.Status == status);
        });
        Refresh(host);
    }

    [AvaloniaFact]
    public void Convert_on_a_row_opens_the_panel_with_the_file_and_Start_runs_it_and_Pause_freezes_it()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.IsConversionPanelExpanded = false;

        Click(host, RowPart(host, "a.mp4", "ConvertAction"));

        Assert.True(files.IsConversionPanelExpanded);
        var panel = Panel(host);
        Assert.True(panel.HasFiles);
        var planned = Assert.Single(panel.Planned);
        Assert.Equal("a.mp4", planned.SourceName);
        Assert.False(planned.IsProblem);
        Assert.Equal("hap", panel.VideoTarget?.Id);
        Assert.True(Find<ComboBox>(host, "VideoTargetBox").IsEffectivelyVisible);
        Assert.False(Find<ComboBox>(host, "ImageTargetBox").IsEffectivelyVisible);

        // Add to queue keeps the list; the job waits for Start
        panel.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
        Refresh(host);
        Assert.Single(panel.Planned);
        Assert.Equal(JobStatus.Queued, Assert.Single(panel.Jobs).Status);
        Assert.Empty(host.Runner.Started);
        Assert.Equal("1 waiting for Start", panel.Summary);
        Assert.False(panel.IsRunning);

        Click(host, Find<Button>(host, "StartPauseButton"));
        TestHost.RunUntil(() => host.Runner.Started.Count == 1);
        Refresh(host);

        Assert.Equal(@"D:\M\a.mov", Assert.Single(host.Runner.Started));
        Assert.True(Row(host, "a.mp4").IsInRenderQueue);
        Assert.False(Row(host, "b.mp4").IsInRenderQueue);
        var job = Assert.Single(panel.Jobs);
        Assert.Equal(JobStatus.Running, job.Status);
        Assert.StartsWith("1 running", panel.Summary, StringComparison.Ordinal);
        Assert.Equal(panel.Summary, files.ConversionSummary);
        Assert.True(files.ShowConversionProgress);
        Assert.Equal(25, files.ConversionPercent, 0.5);
        Assert.True(Find<ProgressBar>(host, "ConversionOverallBar").IsEffectivelyVisible);
        Assert.Single(Find<ListBox>(host, "JobList").GetVisualDescendants().OfType<ListBoxItem>());

        // Pause freezes the running job, Start goes on
        Assert.True(panel.IsRunning);
        Click(host, Find<Button>(host, "StartPauseButton"));
        Refresh(host);
        Assert.True(panel.IsPaused);
        Assert.False(panel.IsRunning);
        Assert.True(host.Runner.Frozen[@"D:\M\a.mov"]);
        Assert.Equal("Paused", job.StatusText);
        Assert.StartsWith("Paused", panel.Summary, StringComparison.Ordinal);
        Click(host, Find<Button>(host, "StartPauseButton"));
        Refresh(host);
        Assert.False(panel.IsPaused);
        Assert.False(host.Runner.Frozen[@"D:\M\a.mov"]);
        Assert.Equal("Running", job.StatusText);

        host.Runner.Finish(@"D:\M\a.mov");
        WaitForStatus(host, "a.mov", JobStatus.Done);

        Assert.False(Row(host, "a.mp4").IsInRenderQueue);
        Assert.False(panel.IsActive);
        Assert.False(files.ShowConversionProgress);
    }

    [AvaloniaFact]
    public void A_finished_conversion_adds_a_converted_row_under_its_source_and_a_failed_one_adds_nothing()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        Row(host, "a.mp4").CheckBoxValue = true;
        Row(host, "b.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        files.ConvertCheckedCommand.Execute(null);
        AddToQueue(host, 1);

        host.Runner.Finish(@"D:\M\a.mov");
        host.Runner.Fail(@"D:\M\b.mov", "ffmpeg failed");
        WaitForStatus(host, "b.mov", JobStatus.Failed);
        TestHost.RunUntil(() => files.Rows.Any(r => r.Name == "a.mov"));
        host.SettleAnalysis();
        host.Window.UpdateLayout();

        Assert.Equal(["D:\\M", "a.mp4", "a.mov", "b.mp4", "c.mp4"], files.Rows.Select(r => r.Name));
        var source = Row(host, "a.mp4");
        var child = Row(host, "a.mov");
        Assert.True(child.IsConverted);
        Assert.Equal("HAP", child.ConversionTag);
        Assert.Equal(source.Row.Depth + 1, child.Row.Depth);
        Assert.Contains(@"D:\M\a.mov", child.ConversionTip, StringComparison.Ordinal);
        Assert.True(source.HasConverted);
        Assert.True(source.IsExpandable);
        Assert.False(Row(host, "b.mp4").HasConverted);
        Assert.True(RowPart(host, "a.mov", "ConvertedConnector").IsEffectivelyVisible);
        Assert.True(RowPart(host, "a.mov", "ConversionTagBox").IsEffectivelyVisible);
        Assert.False(RowPart(host, "a.mp4", "ConvertedConnector").IsEffectivelyVisible);
        Assert.Contains(@"D:\M\a.mov", host.Prober.Started);

        // The arrow of the source hides and shows its converted files
        files.ToggleExpandedCommand.Execute(source);
        Assert.DoesNotContain(files.Rows, r => r.Name == "a.mov");
        files.ToggleExpandedCommand.Execute(Row(host, "a.mp4"));
        Assert.Contains(files.Rows, r => r.Name == "a.mov");

        // Removing the source asks, says the converted file goes too, and removes both
        Row(host, "a.mp4").CheckBoxValue = false;
        Row(host, "b.mp4").CheckBoxValue = false;
        Row(host, "a.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        files.RequestRemoveCheckedCommand.Execute(null);
        Assert.Contains("1 converted file under them", files.RemoveConfirmText, StringComparison.Ordinal);
        files.ConfirmRemoveCheckedCommand.Execute(null);
        Assert.Equal(["D:\\M", "b.mp4", "c.mp4"], files.Rows.Select(r => r.Name));
    }

    [AvaloniaFact]
    public void Convert_in_the_toolbar_loads_the_checked_files_and_the_options_follow_the_target()
    {
        var host = Sample();
        Row(host, "a.mp4").CheckBoxValue = true;
        Row(host, "c.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();

        Click(host, Find<Button>(host, "ConvertCheckedButton"));

        var panel = Panel(host);
        Assert.Equal(["a.mp4", "c.mp4"], panel.Planned.Select(p => p.SourceName));
        Assert.True(panel.ShowHapOptions);
        Assert.False(panel.ShowMp4Options);

        panel.VideoTarget = panel.VideoTargets.First(t => t.Id == "mp4");
        host.Window.UpdateLayout();

        Assert.False(panel.ShowHapOptions);
        Assert.True(panel.ShowMp4Options);
        Assert.True(Find<ComboBox>(host, "Mp4QualityBox").IsEffectivelyVisible);
        Assert.False(Find<WrapPanel>(host, "HapOptions").IsEffectivelyVisible);
        Assert.Equal("mp4", host.Settings.Current.Conversion.VideoFunction);
    }

    [AvaloniaFact]
    public void Convert_adds_to_the_file_list_without_duplicates_and_the_x_and_Clear_take_files_off()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        var panel = Panel(host);

        Click(host, RowPart(host, "a.mp4", "ConvertAction"));
        Click(host, RowPart(host, "b.mp4", "ConvertAction"));
        Click(host, RowPart(host, "a.mp4", "ConvertAction"));
        Assert.Equal(["a.mp4", "b.mp4"], panel.Planned.Select(p => p.SourceName));

        // The x of a row
        var list = Find<ItemsControl>(host, "PlannedList");
        host.Window.UpdateLayout();
        var x = list.GetVisualDescendants().OfType<Button>().First(b => b.DataContext is PlannedItemViewModel { SourceName: "a.mp4" });
        Click(host, x);
        Assert.Equal(["b.mp4"], panel.Planned.Select(p => p.SourceName));

        // The same files can go twice with other choices: the list stays after Add to queue
        panel.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
        Assert.Equal(["b.mp4"], panel.Planned.Select(p => p.SourceName));
        panel.VideoTarget = panel.VideoTargets.First(t => t.Id == "wav");
        panel.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
        Refresh(host);
        Assert.Equal(["b.mov", "b.wav"], panel.Jobs.Select(j => j.Name).Order(StringComparer.Ordinal));

        Click(host, Find<Button>(host, "ClearFilesButton"));
        Assert.Empty(panel.Planned);
        Assert.False(panel.HasFiles);
        Assert.Equal(2, panel.Jobs.Count);
        Assert.Contains(files.Rows, r => r.Name == "b.mp4");
    }

    [AvaloniaFact]
    public void Queued_jobs_move_up_and_keep_their_selection_and_the_running_one_stays_on_top()
    {
        var host = Sample();
        foreach (var name in new[] { "a.mp4", "b.mp4", "c.mp4" })
        {
            Row(host, name).CheckBoxValue = true;
        }

        Dispatcher.UIThread.RunJobs();
        host.ViewModel.Files.ConvertCheckedCommand.Execute(null);
        AddToQueue(host, 1);
        var panel = Panel(host);
        Assert.Equal(["a.mov", "b.mov", "c.mov"], panel.Jobs.Select(j => j.Name));

        var list = Find<ListBox>(host, "JobList");
        list.SelectedItems!.Add(panel.Jobs[2]);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("c.mov", Assert.Single(panel.SelectedJobs).Name);

        panel.MoveUpCommand.Execute(null);
        Refresh(host);
        Assert.Equal(["a.mov", "c.mov", "b.mov"], panel.Jobs.Select(j => j.Name));
        Assert.Equal("c.mov", Assert.Single(list.SelectedItems!.OfType<QueueItemViewModel>()).Name);

        panel.MoveToTopCommand.Execute(null);
        Refresh(host);
        Assert.Equal(["a.mov", "c.mov", "b.mov"], panel.Jobs.Select(j => j.Name));

        // The running job is locked: when it ends, the next of the new order starts
        host.Runner.Finish(@"D:\M\a.mov");
        TestHost.RunUntil(() => host.Runner.Started.Count == 2);
        Assert.Equal(@"D:\M\c.mov", host.Runner.Started.Last());
    }

    [AvaloniaFact]
    public void The_cancel_button_of_a_row_cancels_that_job_only_and_the_next_one_starts()
    {
        var host = Sample();
        Row(host, "a.mp4").CheckBoxValue = true;
        Row(host, "b.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        host.ViewModel.Files.ConvertCheckedCommand.Execute(null);
        AddToQueue(host, 1);

        var item = Find<ListBox>(host, "JobList").GetVisualDescendants().OfType<ListBoxItem>().First(i => i.DataContext is QueueItemViewModel { Name: "a.mov" });
        var cancel = item.GetVisualDescendants().OfType<Button>().First(b => AutomationProperties.GetName(b) == "Cancel this job");
        Click(host, cancel);
        WaitForStatus(host, "a.mov", JobStatus.Cancelled);
        WaitForStatus(host, "b.mov", JobStatus.Running);

        Assert.True(host.Runner.IsRunning(@"D:\M\b.mov"));
        Assert.Equal(JobStatus.Running, Panel(host).Jobs.First(j => j.Name == "b.mov").Status);
    }

    [Fact]
    public void The_tooltip_of_a_job_puts_each_name_apart_from_its_folder()
    {
        var n = Environment.NewLine;

        Assert.Equal($"Output   a.mov{n}Folder   D:\\Out{n}Source   a.mp4{n}Folder   D:\\M{n}Failed: disk full",
            QueueItemViewModel.JobToolTip(@"D:\Out\a.mov", [@"D:\M\a.mp4"], "Failed: disk full"));
        Assert.Equal($"Output   a.mov{n}Folder   D:\\M{n}Source   a.mp4",
            QueueItemViewModel.JobToolTip(@"D:\M\a.mov", [@"d:\m\a.mp4"], null));
    }

    [AvaloniaFact]
    public void A_name_already_on_disk_asks_and_rename_automatically_numbers_the_output()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sad-queue-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            File.WriteAllText(Path.Combine(folder, "a.mov"), "taken");
            var host = Sample(Path.Combine(folder, "a.mp4"));
            host.ViewModel.Files.ConvertRowCommand.Execute(Row(host, "a.mp4"));
            var panel = Panel(host);
            panel.AddToQueueCommand.Execute(null);
            TestHost.RunUntil(() => panel.IsConflictVisible);
            host.Window.UpdateLayout();
            Assert.True(Find<Border>(host, "ConflictDialog").IsEffectivelyVisible);

            // The name and its folder in their own labelled lines (decision R3-1)
            Assert.Equal("a.mov", panel.ConflictFileName);
            Assert.Equal(folder, panel.ConflictFolder);
            Assert.Equal("a.mov", Find<SelectableTextBlock>(host, "ConflictFileNameText").Text);
            Assert.Equal(folder, Find<SelectableTextBlock>(host, "ConflictFolderText").Text);
            Assert.DoesNotContain(folder, panel.ConflictText, StringComparison.Ordinal);

            // Allow overwriting files is off by default (decision R2-3): only Rename automatically and Skip, and the question names the setting
            Assert.False(panel.CanOverwriteConflict);
            Assert.False(Find<Button>(host, "ConflictOverwriteButton").IsEffectivelyVisible);
            Assert.True(Find<Button>(host, "ConflictSkipButton").IsEffectivelyVisible);
            Assert.DoesNotContain("Settings", panel.ConflictText, StringComparison.Ordinal);

            // Its own yellow line under the title, in the title's style (decision R3-1)
            Assert.Contains("Settings > Storage > Allow overwriting files", panel.ConflictHint, StringComparison.Ordinal);
            var hint = Find<TextBlock>(host, "ConflictHintText");
            Assert.True(hint.IsEffectivelyVisible);
            Assert.Contains("h2", hint.Classes);
            Assert.Equal(Application.Current!.FindResource("SadWarningBrush"), hint.Foreground);
            var title = hint.GetVisualParent()!.GetVisualChildren().OfType<TextBlock>().First();
            Assert.Equal("The output file already exists", title.Text);
            Assert.Equal(title.FontSize, hint.FontSize);
            Assert.Equal(title.FontWeight, hint.FontWeight);
            Assert.True(hint.TranslatePoint(default, host.Window)!.Value.Y > title.TranslatePoint(default, host.Window)!.Value.Y);

            Click(host, Find<Button>(host, "ConflictRenameButton"));
            TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
            panel.StartPauseCommand.Execute(null);
            TestHost.RunUntil(() => host.Runner.Started.Count == 1);

            Assert.False(panel.IsConflictVisible);
            Assert.Equal(Path.Combine(folder, "a_2.mov"), Assert.Single(host.Runner.Started));
            Assert.Equal("taken", File.ReadAllText(Path.Combine(folder, "a.mov")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void With_Allow_overwriting_files_on_a_listed_file_may_be_overwritten()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sad-queue-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            // a.mov is listed next to a.mp4: with the setting on (decision R2-3) the user may choose to replace it
            File.WriteAllText(Path.Combine(folder, "a.mov"), "original");
            var host = Sample(Path.Combine(folder, "a.mp4"), Path.Combine(folder, "a.mov"));
            host.Settings.Update(s => s with { AllowOverwritingFiles = true });
            host.ViewModel.Files.ConvertRowCommand.Execute(Row(host, "a.mp4"));
            var panel = Panel(host);
            panel.AddToQueueCommand.Execute(null);
            TestHost.RunUntil(() => panel.IsConflictVisible);
            host.Window.UpdateLayout();
            Assert.True(panel.CanOverwriteConflict);
            Assert.True(Find<Button>(host, "ConflictOverwriteButton").IsEffectivelyVisible);
            Assert.Contains("deletes it for good", panel.ConflictText, StringComparison.Ordinal);

            Click(host, Find<Button>(host, "ConflictOverwriteButton"));
            TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
            panel.StartPauseCommand.Execute(null);
            TestHost.RunUntil(() => host.Runner.Started.Count == 1);

            Assert.Equal(Path.Combine(folder, "a.mov"), Assert.Single(host.Runner.Started));
            var job = Assert.IsType<ConversionJob>(Assert.Single(host.Runner.Jobs));
            Assert.True(job.MayReplaceOutput);
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Even_with_Allow_overwriting_files_on_the_source_of_a_conversion_is_never_overwritten()
    {
        var folder = Path.Combine(Path.GetTempPath(), "sad-queue-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            // a.mp4 and a.mov converted together: a.mp4's output would be a.mov, a source of the same batch
            File.WriteAllText(Path.Combine(folder, "a.mov"), "original");
            var host = Sample(Path.Combine(folder, "a.mp4"), Path.Combine(folder, "a.mov"));
            host.Settings.Update(s => s with { AllowOverwritingFiles = true });
            Row(host, "a.mp4").CheckBoxValue = true;
            Row(host, "a.mov").CheckBoxValue = true;
            Dispatcher.UIThread.RunJobs();
            host.ViewModel.Files.ConvertCheckedCommand.Execute(null);
            var panel = Panel(host);
            panel.AddToQueueCommand.Execute(null);
            TestHost.RunUntil(() => panel.IsConflictVisible);
            host.Window.UpdateLayout();
            Assert.False(panel.CanOverwriteConflict);
            Assert.False(Find<Button>(host, "ConflictOverwriteButton").IsEnabled);
            Assert.Contains("used by a conversion", panel.ConflictText, StringComparison.Ordinal);

            Click(host, Find<Button>(host, "ConflictRenameButton"));
            TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
            panel.StartPauseCommand.Execute(null);
            TestHost.RunUntil(() => !host.Runner.Started.IsEmpty);

            Assert.Contains(Path.Combine(folder, "a_2.mov"), host.Runner.Started);
            Assert.Equal("original", File.ReadAllText(Path.Combine(folder, "a.mov")));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [AvaloniaFact]
    public void Remove_cancel_cancel_all_and_clear_finished_ask_first()
    {
        var host = Sample();
        foreach (var name in new[] { "a.mp4", "b.mp4", "c.mp4" })
        {
            Row(host, name).CheckBoxValue = true;
        }

        Dispatcher.UIThread.RunJobs();
        host.ViewModel.Files.ConvertCheckedCommand.Execute(null);
        var panel = Panel(host);
        panel.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
        Refresh(host);
        Find<ListBox>(host, "JobList").SelectedItems!.Add(panel.Jobs[2]);
        Dispatcher.UIThread.RunJobs();

        // No keeps everything
        Click(host, Find<Button>(host, "RemoveJobsButton"));
        Assert.True(Find<Border>(host, "ConfirmDialog").IsEffectivelyVisible);
        Assert.Equal("Remove 1 job from the queue? Nothing on disk is touched.", panel.ConfirmText);
        Click(host, Find<Button>(host, "ConfirmNoButton"));
        Refresh(host);
        Assert.False(panel.IsConfirmVisible);
        Assert.Equal(3, panel.Jobs.Count);

        // Yes removes
        Click(host, Find<Button>(host, "RemoveJobsButton"));
        Click(host, Find<Button>(host, "ConfirmYesButton"));
        Refresh(host);
        Assert.Equal(["a.mov", "b.mov"], panel.Jobs.Select(j => j.Name));

        // Nothing finished: Clear finished has nothing to ask
        Click(host, Find<Button>(host, "ClearFinishedButton"));
        Assert.False(panel.IsConfirmVisible);

        Click(host, Find<Button>(host, "CancelAllButton"));
        Assert.Equal("Cancel all 2 jobs? An unfinished file is deleted; finished files stay.", panel.ConfirmText);
        Click(host, Find<Button>(host, "ConfirmYesButton"));
        Refresh(host);
        Assert.All(panel.Jobs, j => Assert.Equal(JobStatus.Cancelled, j.Status));

        Click(host, Find<Button>(host, "ClearFinishedButton"));
        Assert.Equal("Take 2 jobs off the list? The files stay on the disk.", panel.ConfirmText);
        Click(host, Find<Button>(host, "ConfirmYesButton"));
        Refresh(host);
        Assert.Empty(panel.Jobs);
    }

    [AvaloniaFact]
    public void A_click_on_an_empty_part_of_the_queue_clears_the_selection()
    {
        var host = Sample();
        host.ViewModel.Files.ConvertRowCommand.Execute(Row(host, "a.mp4"));
        var panel = Panel(host);
        panel.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !panel.AddToQueueCommand.IsRunning);
        Refresh(host);
        var list = Find<ListBox>(host, "JobList");
        var item = list.GetVisualDescendants().OfType<ListBoxItem>().Single();

        // A click on the job selects it, a click on it again keeps something selected
        Click(host, item);
        Assert.Single(panel.SelectedJobs);

        // Below the last job, inside the list
        var below = list.TranslatePoint(new Point(list.Bounds.Width / 2, list.Bounds.Height - 6), host.Window)!.Value;
        host.Window.MouseDown(below, MouseButton.Left);
        host.Window.MouseUp(below, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();

        Assert.Empty(panel.SelectedJobs);
        Assert.Empty(list.SelectedItems!);
    }

    [AvaloniaFact]
    public void A_done_job_selects_its_converted_file_in_the_list()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        files.ConvertRowCommand.Execute(Row(host, "a.mp4"));
        AddToQueue(host, 1);
        var panel = Panel(host);
        Assert.False(panel.Jobs[0].CanReveal);

        host.Runner.Finish(@"D:\M\a.mov");
        WaitForStatus(host, "a.mov", JobStatus.Done);
        TestHost.RunUntil(() => files.Rows.Any(r => r.Name == "a.mov"));
        Assert.Equal(@"D:\M\a.mov", panel.Jobs[0].FinalPath);

        // Hidden under its source: the button opens it and selects it
        files.ToggleExpandedCommand.Execute(Row(host, "a.mp4"));
        Assert.DoesNotContain(files.Rows, r => r.Name == "a.mov");
        files.SelectedRow = Row(host, "c.mp4");
        Refresh(host);
        var item = Find<ListBox>(host, "JobList").GetVisualDescendants().OfType<ListBoxItem>().Single();
        Click(host, item.GetVisualDescendants().OfType<Button>().First(b => b.Name == "RevealJobButton"));

        Assert.Equal("a.mov", files.SelectedRow?.Name);
        Assert.Contains(files.Rows, r => r.Name == "a.mov");
    }

    [AvaloniaFact]
    public void Name_status_and_progress_of_a_job_never_overlap_in_a_narrow_window()
    {
        var host = Sample(@"D:\M\a very long name of a clip that will not fit anywhere.mp4", @"D:\M\b.mp4");
        foreach (var row in host.ViewModel.Files.Rows.Where(r => r.IsFile))
        {
            row.CheckBoxValue = true;
        }

        Dispatcher.UIThread.RunJobs();
        host.ViewModel.Files.ConvertCheckedCommand.Execute(null);
        AddToQueue(host, 1);

        foreach (var width in new[] { 1280, 900, 700 })
        {
            host.Window.Width = width;
            host.Window.UpdateLayout();
            foreach (var item in Find<ListBox>(host, "JobList").GetVisualDescendants().OfType<ListBoxItem>())
            {
                Rect Box(string name)
                {
                    var c = item.GetVisualDescendants().OfType<Control>().First(x => x.Name == name);
                    var origin = c.TranslatePoint(default, host.Window)!.Value;
                    return new Rect(origin, c.Bounds.Size);
                }

                var name = Box("JobName");
                var status = Box("JobStatus");
                var progress = Box("JobProgress");
                Assert.True(name.Right <= status.Left + 0.5, $"name and status overlap at {width}px");
                Assert.True(status.Right <= progress.Left + 0.5, $"status and progress overlap at {width}px");
            }
        }
    }

    [AvaloniaFact]
    public void Closing_while_a_job_runs_asks_first_and_cancel_and_close_ends_the_job()
    {
        var host = Sample();
        host.ViewModel.Files.ConvertRowCommand.Execute(Row(host, "a.mp4"));
        AddToQueue(host, 1);

        host.Window.Close();
        Dispatcher.UIThread.RunJobs();
        Assert.True(host.Window.IsVisible);
        Assert.True(host.ViewModel.IsCloseConfirmVisible);

        Click(host, Find<Button>(host, "KeepConvertingButton"));
        Assert.False(host.ViewModel.IsCloseConfirmVisible);
        Assert.True(host.Runner.IsRunning(@"D:\M\a.mov"));

        host.Window.Close();
        Dispatcher.UIThread.RunJobs();
        Click(host, Find<Button>(host, "CancelAndExitButton"));

        Assert.False(host.Window.IsVisible);
        TestHost.RunUntil(() => !host.Runner.IsRunning(@"D:\M\a.mov"));
    }

    [AvaloniaFact]
    public void Closing_with_nothing_running_does_not_ask()
    {
        var host = Sample();
        host.Window.Close();
        Dispatcher.UIThread.RunJobs();

        Assert.False(host.Window.IsVisible);
        Assert.False(host.ViewModel.IsCloseConfirmVisible);
    }

    [AvaloniaFact]
    public void Hap_chunks_show_the_default_when_off_the_limit_when_on_and_go_back_to_4_at_every_switch()
    {
        var host = Sample(@"D:\M\a.mp4");
        host.ViewModel.Files.ConvertRowCommand.Execute(Row(host, "a.mp4"));
        var panel = Panel(host);
        panel.VideoTarget = panel.VideoTargets.First(t => t.Id == "hap");
        Refresh(host);

        Assert.True(Find<TextBlock>(host, "HapChunksDefaultText").IsEffectivelyVisible);
        Assert.Equal("Default: 1 chunk", Find<TextBlock>(host, "HapChunksDefaultText").Text);
        Assert.False(Find<NumericUpDown>(host, "HapChunkCountBox").IsEffectivelyVisible);

        Click(host, Find<CheckBox>(host, "HapChunksCheck"));
        Refresh(host);
        var box = Find<NumericUpDown>(host, "HapChunkCountBox");
        Assert.True(box.IsEffectivelyVisible);
        Assert.False(Find<TextBlock>(host, "HapChunksDefaultText").IsEffectivelyVisible);
        Assert.Equal("Limit: 1-64", Find<TextBlock>(host, "HapChunksLimitText").Text);
        Assert.True(Find<TextBlock>(host, "HapChunksLimitText").IsEffectivelyVisible);
        Assert.Equal(4m, box.Value);
        Assert.Equal(1m, box.Minimum);
        Assert.Equal(64m, box.Maximum);

        // The number has room next to the arrows, and the up arrow changes the saved count
        var text = box.GetVisualDescendants().OfType<TextBox>().First();
        Assert.True(text.Bounds.Width >= 40, $"The number box is {text.Bounds.Width} px wide");
        Click(host, box.GetVisualDescendants().OfType<RepeatButton>().First(b => b.Name == "PART_IncreaseButton"));
        Refresh(host);
        Assert.Equal(5m, box.Value);
        Assert.Equal(5, host.Settings.Current.Conversion.Options.HapChunkCount);
        box.Value = 12;
        Refresh(host);
        Assert.Equal(12, host.Settings.Current.Conversion.Options.HapChunkCount);

        // Off and on again: back to 4
        Click(host, Find<CheckBox>(host, "HapChunksCheck"));
        Refresh(host);
        Assert.False(host.Settings.Current.Conversion.Options.HapChunksEnabled);
        Assert.Equal(4, host.Settings.Current.Conversion.Options.HapChunkCount);
        Click(host, Find<CheckBox>(host, "HapChunksCheck"));
        Refresh(host);
        Assert.Equal(4m, Find<NumericUpDown>(host, "HapChunkCountBox").Value);
        Assert.True(host.Settings.Current.Conversion.Options.HapChunksEnabled);
    }

    [AvaloniaFact]
    public void Frame_rate_of_videos_is_same_as_source_at_first_and_a_new_rate_is_saved()
    {
        var host = Sample();
        Row(host, "a.mp4").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Click(host, Find<Button>(host, "ConvertCheckedButton"));
        var panel = Panel(host);
        host.Window.UpdateLayout();

        Assert.True(panel.ShowVideoFrameRate);
        Assert.True(Find<ComboBox>(host, "VideoFrameRateBox").IsEffectivelyVisible);
        Assert.Equal(RenderQueueViewModel.SameFrameRateText, panel.VideoFrameRate);
        Assert.Equal(RenderQueueViewModel.SameFrameRateText, panel.VideoFrameRateChoices[0]);
        Assert.Equal("", host.Settings.Current.Conversion.Options.VideoFrameRate);

        panel.VideoFrameRate = "29.97";
        Assert.Null(panel.VideoFrameRateError);
        Assert.Equal("29.97", host.Settings.Current.Conversion.Options.VideoFrameRate);

        panel.VideoFrameRate = "fast";
        Assert.NotNull(panel.VideoFrameRateError);
        Assert.Equal("29.97", host.Settings.Current.Conversion.Options.VideoFrameRate);

        panel.VideoFrameRate = RenderQueueViewModel.SameFrameRateText;
        Assert.Null(panel.VideoFrameRateError);
        Assert.Equal("", host.Settings.Current.Conversion.Options.VideoFrameRate);
    }

    [AvaloniaFact]
    public void Frame_rate_of_videos_is_not_offered_for_images_or_audio()
    {
        var host = Sample(@"D:\P\logo.png", @"D:\P\song.wav");
        Row(host, "logo.png").CheckBoxValue = true;
        Row(host, "song.wav").CheckBoxValue = true;
        Dispatcher.UIThread.RunJobs();
        Click(host, Find<Button>(host, "ConvertCheckedButton"));

        Assert.False(Panel(host).ShowVideoFrameRate);
    }
}
