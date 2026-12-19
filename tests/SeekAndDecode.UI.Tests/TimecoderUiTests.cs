using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// The Timecoder page (spec/58, decisions M5d-3 .. M5d-7): fields and their reasons, the proposed name, the batch, Add to queue into the
/// shared Render Queue, the panel shared with the Files page, the name-taken question and Show in folder.
/// </summary>
public class TimecoderUiTests
{
    private const string Folder = @"D:\LTC";

    private static TestHost Open(string? folder = Folder)
    {
        var host = new TestHost();
        host.Lister.Dir(Folder);
        host.Window.Show();
        var vm = host.ViewModel;
        vm.NavigateCommand.Execute(vm.Timecoder);
        if (folder is not null)
        {
            vm.Timecoder.OutputFolder = folder;
        }

        Dispatcher.UIThread.RunJobs();
        if (folder == Folder)
        {
            TestHost.RunUntil(() => vm.Timecoder.CanAddToQueue);
        }

        return host;
    }

    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void AddAndWait(TestHost host, int jobs)
    {
        var page = host.ViewModel.Timecoder;
        page.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !page.AddToQueueCommand.IsRunning && host.ViewModel.Files.RenderQueue!.Jobs.Count == jobs);
    }

    [AvaloniaFact]
    public void The_page_starts_with_the_defaults_and_waits_for_an_output_folder()
    {
        var host = Open(folder: null);
        var page = host.ViewModel.Timecoder;
        host.Window.UpdateLayout();

        Assert.Equal("Timecoder", host.ViewModel.CurrentPage.Title);
        Assert.Equal("25", page.SelectedRate.Label);
        Assert.Equal("00:09:59:24", Find<TextBox>(host, "ComputedEndBox").Text);
        Assert.Equal("LTC_25fps_00-00-00-00_10m00s.wav", Find<TextBox>(host, "FileNameBox").Text);
        Assert.False(Find<Button>(host, "TimecoderAddButton").IsEnabled);
        Assert.Equal(TimecoderPageViewModel.ChooseFolderHint, page.AddTip);
        Assert.Equal(TimecoderPageViewModel.ChooseFolderHint, Find<TextBlock>(host, "FolderErrorText").Text);
        Assert.Equal("Duration 00:10:00:00  ·  End 00:09:59:24  ·  15,000 frames  ·  about 83 MB", page.Summary);
        Assert.False(Find<Expander>(host, "AdvancedExpander").IsExpanded);
        Assert.False(Find<Expander>(host, "BatchExpander").IsExpanded);
    }

    [AvaloniaFact]
    public void Every_wrong_field_says_why_and_blocks_add_to_queue()
    {
        var host = Open();
        var page = host.ViewModel.Timecoder;

        page.StartText = "25:00:00:00";
        page.SelectedRate = LtcRateInfo.Of(LtcFrameRate.Fps29_97Df);
        page.DurationText = "00:01:00;00";
        page.UserBitsText = "12G";
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        Assert.Equal("Hours go from 00 to 23", Find<TextBlock>(host, "StartErrorText").Text);
        Assert.Contains("does not exist in drop-frame", Find<TextBlock>(host, "LengthErrorText").Text, StringComparison.Ordinal);
        Assert.Equal("Write 8 hex digits (0-9, A-F)", page.UserBitsError);
        Assert.Contains("invalid", Find<TextBox>(host, "StartBox").Classes);
        Assert.False(page.CanAddToQueue);
        Assert.Equal("Hours go from 00 to 23", page.AddTip);
    }

    [AvaloniaFact]
    public void Digits_become_the_full_form_and_the_proposed_name_follows_until_typed_by_hand()
    {
        var host = Open();
        var page = host.ViewModel.Timecoder;

        page.StartText = "1000000";
        page.TidyTimecodeFields();
        Assert.Equal("01:00:00:00", page.StartText);
        Assert.Equal("LTC_25fps_01-00-00-00_10m00s.wav", page.FileName);

        page.FileName = "show";
        page.DurationText = "00:05:00:00";
        Assert.Equal("show", page.FileName);
        Assert.True(page.IsNameEdited);
        Assert.Equal(["show.wav"], page.PlannedNames);

        page.ResetNameCommand.Execute(null);
        Assert.Equal("LTC_25fps_01-00-00-00_05m00s.wav", page.FileName);
        Assert.False(page.IsNameEdited);
    }

    [AvaloniaFact]
    public void End_mode_types_the_last_frame_and_shows_the_duration()
    {
        var host = Open();
        var page = host.ViewModel.Timecoder;

        page.IsEndMode = true;
        Assert.Equal("00:09:59:24", page.EndText);
        page.EndText = "00:00:59:24";
        host.Window.UpdateLayout();

        Assert.Equal("00:01:00:00", Find<TextBox>(host, "ComputedDurationBox").Text);
        Assert.True(Find<TextBox>(host, "EndBox").IsEffectivelyVisible);
        Assert.False(Find<TextBox>(host, "DurationBox").IsEffectivelyVisible);
        Assert.Equal("LTC_25fps_00-00-00-00_01m00s.wav", page.FileName);
    }

    [AvaloniaFact]
    public void A_folder_that_is_not_there_is_flagged()
    {
        var host = Open(@"D:\Nope");
        var page = host.ViewModel.Timecoder;

        TestHost.RunUntil(() => page.FolderError is not null);

        Assert.Equal(TimecoderPageViewModel.FolderNotFound, page.FolderError);
        Assert.False(page.CanAddToQueue);
    }

    [AvaloniaFact]
    public void Add_to_queue_puts_a_timecode_job_in_the_queue_shown_on_both_pages()
    {
        var host = Open();
        var vm = host.ViewModel;
        var page = vm.Timecoder;
        vm.Files.IsConversionPanelExpanded = false;
        page.StartText = "01:00:00:00";
        page.UserBitsText = "00000012";

        AddAndWait(host, 1);
        host.Window.UpdateLayout();

        var job = Assert.IsType<TimecodeJob>(vm.Files.RenderQueue!.Jobs.Count == 1 ? host.Queue.State.Snapshot()[0].Job : null);
        Assert.Equal(Path.Combine(Folder, "LTC_25fps_01-00-00-00_10m00s.wav"), job.OutputPath);
        Assert.Equal((90_000L, 15_000L, 0x12u, -6), (job.StartFrame, job.FrameCount, job.UserBits, job.LevelDbfs));
        Assert.Equal(new WaveFormat(48000, 24, 1), job.Format);
        Assert.True(vm.Files.IsConversionPanelExpanded);
        Assert.True(Find<ListBox>(host, "JobList").IsEffectivelyVisible);
        Assert.Equal("Timecode", vm.Files.RenderQueue.Jobs[0].KindLabel);

        // The panel is the same on Files: shown with the job; hidden there, hidden here too (spec/20)
        vm.NavigateCommand.Execute(vm.Files);
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Assert.Single(Find<ListBox>(host, "JobList").GetVisualDescendants().OfType<ListBoxItem>());
        vm.Files.ToggleConversionPanelCommand.Execute(null);
        vm.Files.ConversionPanelHeight = 300;
        vm.NavigateCommand.Execute(vm.Timecoder);
        Dispatcher.UIThread.RunJobs();
        Assert.False(Find<Border>(host, "ConversionBody").IsVisible);
        vm.ToggleConversionPanelCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Same(page, vm.CurrentPage);
        Assert.True(Find<Border>(host, "ConversionBody").IsVisible);
        Assert.Equal(300, Find<Border>(host, "ConversionBody").Height);
    }

    [AvaloniaFact]
    public void An_open_batch_adds_one_job_per_file_and_a_closed_one_makes_one_file()
    {
        var host = Open();
        var page = host.ViewModel.Timecoder;
        page.StartText = "01:00:00:00";
        page.BatchFiles = 10;
        Assert.Equal(1, page.FileCount);

        page.IsBatchOpen = true;
        Assert.Equal(10, page.FileCount);
        Assert.Equal("Add 10 to queue", page.AddText);
        Assert.Equal("Batch: 10 files, every 01:00:00:00", page.BatchTitle);
        Assert.Equal("and 9 more", page.MoreFilesText);
        Assert.StartsWith("10 files of 00:10:00:00 (15,000 frames)  ·  last 10:00:00:00 to 10:09:59:24", page.Summary, StringComparison.Ordinal);

        AddAndWait(host, 10);

        var jobs = host.Queue.State.Snapshot().Select(e => (TimecodeJob)e.Job).ToList();
        Assert.Equal(Enumerable.Range(1, 10).Select(h => Path.Combine(Folder, $"LTC_25fps_{h:00}-00-00-00_10m00s.wav")), jobs.Select(j => j.OutputPath));

        page.BatchOffsetText = "00:05:00:00";
        Assert.Equal("The offset is shorter than the length: the files overlap", page.BatchWarning);
        page.IsBatchOpen = false;
        Assert.Equal(1, page.FileCount);
        Assert.Equal("Add to queue", page.AddText);
        Assert.Equal(10, host.Settings.Current.Timecoder.BatchFiles);
        Assert.False(host.Settings.Current.Timecoder.BatchOpen);
    }

    [AvaloniaFact]
    public void A_name_already_taken_asks_without_apply_to_all_and_skip_adds_nothing()
    {
        var temp = Path.Combine(Path.GetTempPath(), "sad-ui-ltc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var host = Open(folder: null);
            host.Lister.Dir(temp);
            var page = host.ViewModel.Timecoder;
            page.OutputFolder = temp;
            TestHost.RunUntil(() => page.CanAddToQueue);
            File.WriteAllText(Path.Combine(temp, page.FileName), "user file");
            var queue = host.ViewModel.Files.RenderQueue!;

            page.AddToQueueCommand.Execute(null);
            TestHost.RunUntil(() => queue.IsConflictVisible);
            host.Window.UpdateLayout();

            Assert.True(Find<Border>(host, "ConflictDialog").IsEffectivelyVisible);
            Assert.False(Find<CheckBox>(host, "ConflictApplyToAllCheck").IsVisible);
            Assert.Equal(RenderQueueViewModel.SkipJobTip, ToolTip.GetTip(Find<Button>(host, "ConflictSkipButton")));
            queue.ConflictSkipCommand.Execute(null);
            TestHost.RunUntil(() => !page.AddToQueueCommand.IsRunning);
            Assert.Empty(queue.Jobs);

            page.AddToQueueCommand.Execute(null);
            TestHost.RunUntil(() => queue.IsConflictVisible);
            queue.ConflictRenameCommand.Execute(null);
            TestHost.RunUntil(() => queue.Jobs.Count == 1);
            Assert.EndsWith("_10m00s_2.wav", host.Queue.State.Snapshot()[0].Job.OutputPath, StringComparison.Ordinal);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }

    [AvaloniaFact]
    public void A_done_timecode_job_shows_its_file_in_the_folder()
    {
        var host = Open();
        var vm = host.ViewModel;
        AddAndWait(host, 1);
        var queue = vm.Files.RenderQueue!;
        queue.StartPauseCommand.Execute(null);
        TestHost.RunUntil(() => host.Runner.Started.Count == 1);
        var output = host.Runner.Started.First();
        host.Runner.Finish(output);
        TestHost.RunUntil(() =>
        {
            queue.Tick();
            return queue.Jobs[0].CanReveal;
        });
        host.Window.UpdateLayout();

        Assert.Equal("Show in folder", queue.Jobs[0].RevealTip);
        Assert.Equal("Show in folder", ToolTip.GetTip(Find<Button>(host, "RevealJobButton")));
        queue.RevealJobCommand.Execute(queue.Jobs[0]);
        TestHost.RunUntil(() => host.Shell.Launches.Contains("select " + output));
        Assert.Same(vm.Timecoder, vm.CurrentPage);
    }

    [AvaloniaFact]
    public void A_folder_not_found_is_asked_again_when_the_page_is_shown_or_browse_picks_it()
    {
        var host = Open(@"D:\Later");
        var vm = host.ViewModel;
        var page = vm.Timecoder;
        TestHost.RunUntil(() => page.FolderError == TimecoderPageViewModel.FolderNotFound);

        // Created in Explorer meanwhile: the same text, so only a new question clears it
        host.Lister.Dir(@"D:\Later");
        vm.NavigateCommand.Execute(vm.Files);
        vm.NavigateCommand.Execute(vm.Timecoder);
        TestHost.RunUntil(() => page.CanAddToQueue);
        Assert.Null(page.FolderError);

        // Browse picking the same text again asks again too
        page.OutputFolder = @"D:\Later2";
        TestHost.RunUntil(() => page.FolderError == TimecoderPageViewModel.FolderNotFound);
        host.Lister.Dir(@"D:\Later2");
        host.Picker.BrowseResult = new TaskCompletionSource<string?>();
        host.Picker.BrowseResult.SetResult(@"D:\Later2");
        page.BrowseFolderCommand.Execute(null);
        TestHost.RunUntil(() => page.CanAddToQueue);
        Assert.Null(page.FolderError);
    }

    [AvaloniaFact]
    public void While_a_timecode_add_asks_the_files_add_waits_and_the_question_never_hangs()
    {
        var temp = Path.Combine(Path.GetTempPath(), "sad-ui-ltc-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(temp);
        try
        {
            var host = Open(folder: null);
            host.Lister.Dir(temp);
            var page = host.ViewModel.Timecoder;
            page.OutputFolder = temp;
            TestHost.RunUntil(() => page.CanAddToQueue);
            File.WriteAllText(Path.Combine(temp, page.FileName), "user file");
            var queue = host.ViewModel.Files.RenderQueue!;

            page.AddToQueueCommand.Execute(null);
            TestHost.RunUntil(() => queue.IsConflictVisible);

            Assert.False(queue.CanAddNow);
            Assert.False(page.CanAddToQueue);
            queue.ConflictSkipCommand.Execute(null);
            TestHost.RunUntil(() => !page.AddToQueueCommand.IsRunning && !queue.IsAdding);
            Assert.True(page.CanAddToQueue);
        }
        finally
        {
            Directory.Delete(temp, recursive: true);
        }
    }
}
