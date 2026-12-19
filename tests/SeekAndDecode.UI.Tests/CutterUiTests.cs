using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Cutter;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Media;
using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.UI.Tests;

/// <summary>
/// The Cutter page (spec/59, decisions M5f-1 .. M5f-9): a file from the page or the Files list, its frames and waveform, In/Out marks, the parts
/// table, Remove mode, joins, the output folder and name, Add to queue and the result as a "Cut" row under its source.
/// </summary>
public class CutterUiTests
{
    private const string Media = @"D:\M";
    private const string Folder = @"D:\Out";

    private static readonly (string Name, MediaInfo Info)[] Files =
    [
        // 50 frames at 25 fps in the frame fake
        ("clip.mov", new MediaInfo
        {
            Kind = MediaKind.Video, Width = 160, Height = 90, DurationSeconds = 2, FrameRate = 25, FrameRateFraction = "25/1", HasAudio = true,
            VideoCodec = "H.264", AudioCodec = "AAC", SampleRate = 48_000,
        }),
        ("song.wav", new MediaInfo { Kind = MediaKind.Audio, DurationSeconds = 10, HasAudio = true, AudioCodec = "PCM 16 bit", SampleRate = 48_000 }),
        ("still.png", new MediaInfo { Kind = MediaKind.Image, Width = 64, Height = 64 }),
    ];

    private static string M(string name) => Path.Combine(Media, name);

    private static TestHost Open()
    {
        var host = new TestHost();
        host.Lister.Dir(Folder);
        foreach (var (name, info) in Files)
        {
            host.Lister.File(M(name));
            host.Prober.Results[M(name)] = info;
        }

        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Cutter);
        Dispatcher.UIThread.RunJobs();
        return host;
    }

    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    /// <summary>Opens a file on the page and waits for its analysis, its frame index and its first frame (or its waveform).</summary>
    private static CutterPageViewModel OpenFile(TestHost host, string name)
    {
        var page = host.ViewModel.Cutter;
        page.OpenPath(M(name));
        host.WaitForImport();
        host.SettleAnalysis();
        TestHost.RunUntil(() => page.IsReady);
        if (page.IsVideo)
        {
            TestHost.RunUntil(() => page.Frames.Index.IsComplete && page.Frames.Image is not null);
        }
        else
        {
            TestHost.RunUntil(() => page.Waveform is not null);
        }

        host.Window.UpdateLayout();
        return page;
    }

    private static void ShowFrame(CutterPageViewModel page, int frame)
    {
        page.Frames.ShowFrame(frame, backFill: false);
        TestHost.RunUntil(() => page.Frames.Current == frame && Math.Abs(page.Position - (frame / 25.0)) < 1e-6);
    }

    private static void Mark(CutterPageViewModel page, int inFrame, int outFrame)
    {
        ShowFrame(page, inFrame);
        page.SetInCommand.Execute(null);
        ShowFrame(page, outFrame);
        page.SetOutCommand.Execute(null);
    }

    [AvaloniaFact]
    public void The_page_starts_empty_with_the_defaults()
    {
        var host = Open();
        var page = host.ViewModel.Cutter;
        host.Window.UpdateLayout();

        Assert.Equal("Cutter", host.ViewModel.CurrentPage.Title);
        Assert.True(Find<TextBlock>(host, "CutterEmptyText").IsEffectivelyVisible);
        Assert.False(Find<Button>(host, "CutterAddButton").IsEnabled);
        Assert.Equal(CutterPageViewModel.OpenFirst, page.AddTip);
        Assert.True(page.SameAsSource);
        Assert.True(page.SaveInSourceFolder);
        Assert.Equal("_cut", page.Suffix);
        Assert.Equal("Cut", page.SelectedJoin.Label);
    }

    [AvaloniaFact]
    public void A_video_opens_with_its_frame_and_I_and_O_keep_a_part()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");

        Assert.NotNull(host.ViewModel.Files.List.FindFile(M("clip.mov")));
        Assert.Equal("clip.mov", page.FileTitle);
        Assert.Equal("clip_cut", page.FileName);
        Assert.Equal(".mp4", page.Extension);
        Assert.False(Find<TextBlock>(host, "CutterEmptyText").IsEffectivelyVisible);
        Assert.Equal(CutTimelineBuilder.NoPart, page.AddTip);

        Mark(page, 10, 29);

        var row = Assert.Single(page.Rows);
        Assert.Equal("00:00:00:10", row.StartText);
        Assert.Equal("00:00:01:05", row.EndText);
        Assert.Equal("00:00:00:20", row.LengthText);
        Assert.Null(page.MarkIn);
        Assert.Equal("1 part  ·  total 00:00:00:20", page.Summary.Split("  ·  about")[0]);
        Assert.True(page.CanAddToQueue, page.AddTip);
    }

    [AvaloniaFact]
    public void The_page_keys_move_the_cursor_and_mark()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        host.ViewModel.Cutter.Frames.ShowFrame(0, false);
        host.Window.GetVisualDescendants().OfType<App.Views.CutterPageView>().First().Focus();

        host.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        TestHost.RunUntil(() => page.Frames.Current == 1);
        host.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.Shift);
        TestHost.RunUntil(() => page.Frames.Current == 26);
        host.Window.KeyPressQwerty(PhysicalKey.I, RawInputModifiers.None);
        Assert.NotNull(page.MarkIn);
        host.Window.KeyPressQwerty(PhysicalKey.End, RawInputModifiers.None);
        TestHost.RunUntil(() => page.Frames.Current == 49);
        host.Window.KeyPressQwerty(PhysicalKey.O, RawInputModifiers.None);

        var part = Assert.Single(page.Parts);
        Assert.Equal(26 / 25.0, part.Start, 6);
        Assert.Equal(2, part.End, 6);
    }

    [AvaloniaFact]
    public void Parts_go_in_time_order_overlaps_are_noted_and_rows_move_and_delete()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Mark(page, 30, 39);
        Mark(page, 0, 9);
        Mark(page, 5, 14);

        Assert.Equal([0, 5 / 25.0, 30 / 25.0], page.Parts.Select(p => Math.Round(p.Start, 6)));
        Assert.Contains("Overlaps part 1", page.Rows[1].NoteText, StringComparison.Ordinal);
        Assert.False(page.Rows[1].HasProblem);

        page.SelectedRow = page.Rows[2];
        page.MoveUpCommand.Execute(null);
        Assert.Equal(30 / 25.0, page.Parts[1].Start, 6);
        Assert.Same(page.Rows[1], page.SelectedRow);

        page.DeletePartCommand.Execute(page.Rows[0]);
        Assert.Equal(2, page.Rows.Count);
        Assert.Equal("1", page.Rows[0].Number);
    }

    [AvaloniaFact]
    public void Remove_mode_cuts_a_middle_section_out_of_the_whole_file()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        page.IsRemoveMode = true;
        Mark(page, 10, 19);

        Assert.Equal(2, page.Parts.Count);
        Assert.Equal(0, page.Parts[0].Start);
        Assert.Equal(10 / 25.0, page.Parts[0].End, 6);
        Assert.Equal(20 / 25.0, page.Parts[1].Start, 6);
        Assert.Equal(2, page.Parts[1].End, 6);
    }

    [AvaloniaFact]
    public void A_join_override_in_the_table_and_a_transition_too_long_block_the_queue()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Mark(page, 0, 9);
        Mark(page, 20, 29);
        Assert.True(page.Rows[0].HasJoin);
        Assert.False(page.Rows[1].HasJoin);

        page.Rows[0].SelectedJoin = CutterPartRowViewModel.JoinChoices.First(c => c.Label == "Crossfade");
        page.Rows[0].CrossfadeSeconds = 5;

        Assert.True(page.Rows[0].HasProblem);
        Assert.False(page.CanAddToQueue);
        Assert.StartsWith("Part 1:", page.AddTip, StringComparison.Ordinal);

        page.Rows[0].CrossfadeSeconds = 0.2m;
        Assert.True(page.CanAddToQueue, page.AddTip);
        Assert.Equal(CutJoinKind.Crossfade, page.Parts[0].JoinAfter!.Kind);
        Assert.Equal("2 parts  ·  total 00:00:00:15", page.Summary.Split("  ·  about")[0]);
    }

    [AvaloniaFact]
    public void Add_to_queue_puts_a_cut_job_in_the_shared_queue_and_the_result_is_a_cut_row_under_the_file()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Mark(page, 10, 29);

        page.AddToQueueCommand.Execute(null);
        var queue = host.ViewModel.Files.RenderQueue!;
        TestHost.RunUntil(() => !page.AddToQueueCommand.IsRunning && queue.Jobs.Count == 1);
        Assert.True(host.ViewModel.Files.IsConversionPanelExpanded);
        Assert.Equal("clip_cut.mp4", queue.Jobs[0].Name);
        Assert.Equal("Cut", queue.Jobs[0].KindLabel);
        Assert.True(queue.Jobs[0].IsCut);
        Assert.Equal("Select in the list", queue.Jobs[0].RevealTip);

        queue.StartPauseCommand.Execute(null);
        TestHost.RunUntil(() => host.Runner.Started.Count == 1);
        var job = Assert.IsType<CutJob>(Assert.Single(host.Runner.Jobs));
        Assert.True(job.Export.SameAsSource);
        Assert.Equal(M("clip_cut.mp4"), job.OutputPath);

        host.Lister.File(M("clip_cut.mp4"));
        host.Runner.Finish(M("clip_cut.mp4"));
        TestHost.RunUntil(() => host.ViewModel.Files.List.FindFile(M("clip_cut.mp4")) is { Source: not null });
        var row = host.ViewModel.Files.List.FindFile(M("clip_cut.mp4"))!;
        Assert.Equal(M("clip.mov"), row.Source!.Path);
        Assert.Equal(CutJob.RowTag, row.ConversionTag);
    }

    [AvaloniaFact]
    public void Each_part_queues_one_numbered_job_per_part()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Mark(page, 0, 9);
        Mark(page, 20, 29);
        page.EachPart = true;
        Assert.Equal("Adds 2 Cut jobs to the Render Queue, one per part", page.AddTip);
        Assert.Equal("2 files  ·  00:00:00:20 in all", page.Summary.Split("  ·  about")[0]);
        Assert.False(page.Rows[0].HasJoin);

        page.AddToQueueCommand.Execute(null);
        var queue = host.ViewModel.Files.RenderQueue!;
        TestHost.RunUntil(() => !page.AddToQueueCommand.IsRunning && queue.Jobs.Count == 2);
        Assert.Equal(["clip_cut_part01.mp4", "clip_cut_part02.mp4"], queue.Jobs.Select(j => j.Name));
    }

    [AvaloniaFact]
    public void Output_folder_suffix_and_name_follow_the_fields_and_the_source_is_never_replaced()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        page.SameAsSource = false;
        page.SelectedCodec = CutterPageViewModel.Codecs.First(c => c.Value == Core.Conversion.Mp4Function.H264);
        Assert.Equal(".mp4", page.Extension);
        Mark(page, 0, 9);

        page.Suffix = "_short";
        Assert.Equal("clip_short", page.FileName);
        page.FileName = "clip";
        page.SelectedCodec = CutterPageViewModel.Codecs.First(c => c.Value == Core.Conversion.ProResFunction.ProRes);
        Assert.Equal(".mov", page.Extension);
        Assert.Equal(CutterPage.ReplacesSource, page.AddTip);

        page.SaveInSourceFolder = false;
        page.OutputFolder = "";
        Assert.Equal("Choose an output folder, or tick Source folder", page.FolderError);
        page.OutputFolder = Folder;
        TestHost.RunUntil(() => page.CanAddToQueue);
        Assert.Equal("_short", host.Settings.Current.Cutter.Suffix);
        Assert.Equal(Folder, host.Settings.Current.Cutter.OutputFolder);
    }

    [AvaloniaFact]
    public void A_sound_file_shows_its_waveform_while_it_is_drawn_and_steps_by_10_ms()
    {
        var host = Open();
        host.Waveform.Hold = true;
        var page = host.ViewModel.Cutter;
        page.OpenPath(M("song.wav"));
        host.WaitForImport();
        host.SettleAnalysis();
        TestHost.RunUntil(() => page.IsReady && page.IsWaveformLoading);
        host.Window.UpdateLayout();
        Assert.True(page.WantsWaveform);
        Assert.False(page.ShowFrame);

        host.Waveform.Release();
        TestHost.RunUntil(() => page.Waveform is not null && !page.IsWaveformLoading);
        page.Step(FrameStep.Next);
        page.Step(FrameStep.Next);
        Assert.Equal(0.02, page.Position, 9);
        page.Step(FrameStep.Next, shift: true);
        Assert.Equal(1.02, page.Position, 9);
        Assert.Equal("00:00:01:02", page.PositionText);

        page.SetInCommand.Execute(null);
        page.Step(FrameStep.Last);
        page.SetOutCommand.Execute(null);
        Assert.Equal(".wav", page.Extension);
        Assert.Equal("1 part  ·  total 00:00:08:98", page.Summary.Split("  ·  about")[0]);
    }

    [AvaloniaFact]
    public void A_video_shows_the_waveform_only_with_the_check_box()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Assert.True(page.CanShowVideoWaveform);
        Assert.False(page.WantsWaveform);
        Assert.Empty(host.Waveform.Read);

        page.ShowVideoWaveform = true;
        TestHost.RunUntil(() => page.Waveform is not null);
        Assert.Single(host.Waveform.Read);
    }

    [AvaloniaFact]
    public void A_file_that_is_not_video_or_audio_says_why()
    {
        var host = Open();
        var page = host.ViewModel.Cutter;
        page.OpenPath(M("still.png"));
        host.WaitForImport();
        host.SettleAnalysis();
        TestHost.RunUntil(() => page.FileStateIsError);

        Assert.Equal(CutterPage.NotReadable, page.FileState);
        Assert.False(page.CanAddToQueue);
    }

    [AvaloniaFact]
    public void Holding_an_arrow_on_a_sound_file_plays_it_and_the_cursor_follows_until_release()
    {
        App.Views.CutterPageView.HoldDelay = TimeSpan.FromMilliseconds(30);
        try
        {
            var host = Open();
            var page = OpenFile(host, "song.wav");
            page.SeekTo(5, final: true);
            host.Window.GetVisualDescendants().OfType<App.Views.CutterPageView>().First().Focus();

            host.Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.Equal(4.99, page.Position, 9);
            host.Window.KeyPressQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.Equal(4.99, page.Position, 9);
            TestHost.RunUntil(() => page.IsScrubbing);
            var (path, from, direction) = Assert.Single(host.Scrubber.Starts);
            Assert.Equal(M("song.wav"), path);
            Assert.Equal(4.99, from, 9);
            Assert.Equal(-1, direction);

            host.Scrubber.Play(1.5);
            TestHost.RunUntil(() => Math.Abs(page.Position - 3.49) < 1e-9);

            host.Window.KeyReleaseQwerty(PhysicalKey.ArrowLeft, RawInputModifiers.None);
            Assert.False(page.IsScrubbing);
            Assert.False(host.Scrubber.IsPlaying);
            host.Scrubber.Play(3);
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(3.49, page.Position, 9);
        }
        finally
        {
            App.Views.CutterPageView.HoldDelay = TimeSpan.FromMilliseconds(350);
        }
    }

    [AvaloniaFact]
    public void A_video_without_the_waveform_steps_frames_on_auto_repeat_and_plays_no_sound()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Assert.False(page.CanScrub);
        host.Window.GetVisualDescendants().OfType<App.Views.CutterPageView>().First().Focus();

        host.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        host.Window.KeyPressQwerty(PhysicalKey.ArrowRight, RawInputModifiers.None);
        TestHost.RunUntil(() => page.Frames.Current == 2);
        Assert.Empty(host.Scrubber.Starts);

        page.ShowVideoWaveform = true;
        TestHost.RunUntil(() => page.Waveform is not null);
        Assert.True(page.CanScrub);
    }

    [AvaloniaFact]
    public void Send_to_cutter_on_a_files_row_opens_the_file_and_keeps_the_parts_of_the_one_already_open()
    {
        var host = Open();
        host.Import(Media);
        host.SettleAnalysis();
        var files = host.ViewModel.Files;
        host.ViewModel.NavigateCommand.Execute(files);
        Dispatcher.UIThread.RunJobs();
        var clip = files.Rows.First(r => r.Name == "clip.mov");
        var still = files.Rows.First(r => r.Name == "still.png");
        Assert.True(clip.CanSendToCutter);
        Assert.True(files.Rows.First(r => r.Name == "song.wav").CanSendToCutter);
        Assert.False(still.CanSendToCutter);
        Assert.Equal(Core.Cutter.CutterPage.NoSoundOrVideoTip, still.SendToCutterTip);

        files.SendRowToCutterCommand.Execute(still);
        Assert.Same(files, host.ViewModel.CurrentPage);

        files.SendRowToCutterCommand.Execute(clip);
        var page = host.ViewModel.Cutter;
        Assert.Same(page, host.ViewModel.CurrentPage);
        TestHost.RunUntil(() => page.IsReady && page.Frames.Index.IsComplete && page.Frames.Image is not null);
        Assert.Equal(M("clip.mov"), page.SourcePath);
        Mark(page, 5, 20);
        Assert.Single(page.Rows);

        host.ViewModel.NavigateCommand.Execute(files);
        files.SendRowToCutterCommand.Execute(clip);
        Assert.Same(page, host.ViewModel.CurrentPage);
        Assert.Single(page.Rows);
    }

    [AvaloniaFact]
    public void Preview_in_player_plays_the_kept_parts_in_order_in_the_bundled_mpv_through_an_edl()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Assert.False(page.CanPreview);
        Assert.Equal(Core.Cutter.CutTimelineBuilder.NoPart, page.PreviewTip);
        Mark(page, 25, 35);
        Mark(page, 5, 10);
        page.SelectedRow = page.Rows[0];
        page.MoveDownCommand.Execute(null);
        Assert.True(page.CanPreview);
        Assert.Equal(Core.Cutter.CutterPage.PreviewTip, page.PreviewTip);
        var button = host.Window.GetVisualDescendants().OfType<Button>().First(b => b.Name == "CutterPreviewButton");
        Assert.True(button.IsEffectivelyEnabled);

        button.Command!.Execute(null);
        TestHost.RunUntil(() => !page.IsPreviewOpening);

        var mpv = @"C:\SeekAndDecodeTest\Data\bin\9.0.2-full-shared-1a2b3c4d\mpv.exe";
        var launch = Assert.Single(host.Shell.Launches);
        Assert.StartsWith(mpv + " | --no-config", launch, StringComparison.Ordinal);
        var url = launch.Split(" | ").Single(a => a.StartsWith("edl://", StringComparison.Ordinal));
        var path = M("clip.mov");
        var file = $"%{System.Text.Encoding.UTF8.GetByteCount(path)}%{path}";
        Assert.Equal($"edl://{file},start=1,length=0.44;{file},start=0.2,length=0.24", url);
        Assert.Equal("", page.PreviewProblem);
    }

    [AvaloniaFact]
    public void A_mark_set_while_the_sound_plays_goes_where_the_cursor_is_and_stops_the_sound()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        page.ShowVideoWaveform = true;
        TestHost.RunUntil(() => page.Waveform is not null);
        ShowFrame(page, 10);
        Assert.True(page.CanScrub);

        page.StartScrub(1);
        host.Scrubber.Play(0.48);
        TestHost.RunUntil(() => Math.Abs(page.Position - 0.88) < 1e-9);
        Assert.Equal(10, page.Frames.Current);
        page.SetInCommand.Execute(null);

        Assert.False(page.IsScrubbing);
        Assert.False(host.Scrubber.IsPlaying);
        Assert.Equal(0.88, page.MarkIn!.Value, 6);
        Assert.Equal(22, page.Frames.Current);
    }

    private static Panel Cell(TestHost host, CutterPartRowViewModel row, string field) =>
        host.Window.GetVisualDescendants().OfType<Panel>().First(p => p.Classes.Contains("timeCell") && Equals(p.Tag, field) && ReferenceEquals(p.DataContext, row));

    private static void Click(TestHost host, Control control)
    {
        var centre = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseDown(centre, MouseButton.Left);
        host.Window.MouseUp(centre, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    private static TextBox Editor(TestHost host, CutterPartRowViewModel row, string field) =>
        Cell(host, row, field).Children.OfType<TextBox>().Single();

    [AvaloniaFact]
    public void A_second_click_on_a_time_types_it_and_a_new_length_keeps_the_start()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Mark(page, 0, 9);
        page.SelectedRow = null;
        Dispatcher.UIThread.RunJobs();

        // First click selects the row, the second types in the field
        Click(host, Cell(host, page.Rows[0], "Start"));
        Assert.Same(page.Rows[0], page.SelectedRow);
        Assert.Equal(CutPartField.None, page.Rows[0].Editing);
        Click(host, Cell(host, page.Rows[0], "Start"));
        Assert.Equal(CutPartField.Start, page.Rows[0].Editing);
        var box = Editor(host, page.Rows[0], "Start");
        Assert.True(box.IsVisible);
        Assert.True(box.IsFocused);
        Assert.Equal("00:00:00:00", box.Text);

        // A start at the end is refused: red, nothing changes
        box.Text = "10";
        Assert.Equal("The start must come before the end of the part.", page.Rows[0].EditError);
        Assert.Contains("invalid", box.Classes);
        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Assert.Equal(CutPartField.Start, page.Rows[0].Editing);
        Assert.Equal(0, page.Parts[0].Start, 6);

        // 5 frames: the end stays
        box.Text = "5";
        Assert.Null(page.Rows[0].EditError);
        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((0.2, 0.4), (Math.Round(page.Parts[0].Start, 6), Math.Round(page.Parts[0].End, 6)));
        Assert.Equal("00:00:00:05", page.Rows[0].StartText);
        Assert.Equal(CutPartField.None, page.Rows[0].Editing);

        // The row is still selected: one click types in the length; 100 is 1 s 0 f and the start stays
        Assert.Same(page.Rows[0], page.SelectedRow);
        Click(host, Cell(host, page.Rows[0], "Length"));
        Assert.Equal(CutPartField.Length, page.Rows[0].Editing);
        Editor(host, page.Rows[0], "Length").Text = "100";
        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((0.2, 1.2), (Math.Round(page.Parts[0].Start, 6), Math.Round(page.Parts[0].End, 6)));
        Assert.Equal("00:00:01:00", page.Rows[0].LengthText);

        // Escape leaves the end as it was; frames past 24 are refused at 25 fps
        Click(host, Cell(host, page.Rows[0], "End"));
        Editor(host, page.Rows[0], "End").Text = "40";
        Assert.Equal("Frames go from 00 to 24 in this file", page.Rows[0].EditError);
        host.Window.KeyPressQwerty(PhysicalKey.Escape, RawInputModifiers.None);
        Assert.Equal(CutPartField.None, page.Rows[0].Editing);
        Assert.Equal(1.2, page.Parts[0].End, 6);

        // Clicking elsewhere applies a good time and drops a refused one
        Click(host, Cell(host, page.Rows[0], "End"));
        Editor(host, page.Rows[0], "End").Text = "00:00:01:10";
        Find<TextBox>(host, "CutterGoToBox").Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(1.4, page.Parts[0].End, 6);
        Click(host, Cell(host, page.Rows[0], "End"));
        Editor(host, page.Rows[0], "End").Text = "300";
        Assert.Equal("The part would end after the end of the file.", page.Rows[0].EditError);
        Find<TextBox>(host, "CutterGoToBox").Focus();
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(CutPartField.None, page.Rows[0].Editing);
        Assert.Equal(1.4, page.Parts[0].End, 6);
    }

    [AvaloniaFact]
    public void Every_time_of_the_page_is_hh_mm_ss_ff_and_go_to_reads_digits_from_the_right()
    {
        var host = Open();
        var page = OpenFile(host, "song.wav");

        page.GoToText = "40";
        page.GoToCommand.Execute(null);
        Assert.Equal(0.4, page.Position, 6);
        Assert.Equal("00:00:00:40", page.PositionText);

        page.GoToText = "500";
        Assert.Null(page.GoToError);
        page.GoToCommand.Execute(null);
        Assert.Equal(5, page.Position, 6);
        Assert.Equal(CutterPageViewModel.GoToHelp, page.GoToTip);

        page.GoToText = "f25";
        Assert.StartsWith("Type a time", page.GoToError, StringComparison.Ordinal);
        Assert.Equal(page.GoToError, page.GoToTip);
        Assert.Contains("invalid", Find<TextBox>(host, "CutterGoToBox").Classes);

        var video = OpenFile(host, "clip.mov");
        video.GoToText = "f26";
        Assert.Null(video.GoToError);
        video.GoToCommand.Execute(null);
        TestHost.RunUntil(() => video.PositionText == "00:00:01:00");
        video.GoToText = "12";
        video.GoToCommand.Execute(null);
        TestHost.RunUntil(() => video.PositionText == "00:00:00:12");
    }

    [AvaloniaFact]
    public void The_bar_zooms_with_the_buttons_and_ctrl_wheel_scrolls_and_follows_the_cursor()
    {
        var host = Open();
        var page = OpenFile(host, "song.wav");
        var bar = Find<CutBar>(host, "CutterSoundBar");
        var scroll = Find<ScrollBar>(host, "CutterZoomScroll");
        var scrollRow = Find<Panel>(host, "CutterZoomScrollRow");

        Assert.Equal((0.0, 10.0), (page.ViewStart, page.ViewLength));
        Assert.False(page.IsZoomed);
        Assert.False(page.ZoomOutCommand.CanExecute(null));
        Assert.False(Find<Button>(host, "CutterZoomOutButton").IsEffectivelyEnabled);

        // + doubles around the cursor
        page.ZoomInCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal((0.0, 5.0), (page.ViewStart, page.ViewLength));
        Assert.Equal((0.0, 5.0), (bar.ViewStart, bar.ViewLength));
        Assert.True(scrollRow.IsVisible);
        Assert.True(scroll.IsEffectivelyVisible);
        Assert.Equal(5, scroll.Maximum, 6);
        Assert.Equal("00:00:00:00 to 00:00:05:00", page.ViewText);

        // The cursor leaves the view: it turns a page (and stays in the file)
        page.GoToText = "800";
        page.GoToCommand.Execute(null);
        Assert.Equal((5.0, 5.0), (page.ViewStart, page.ViewLength));

        // Ctrl+wheel zooms around the pointer, the plain wheel does not zoom
        var centre = bar.TranslatePoint(new Point(bar.Bounds.Width / 2, bar.Bounds.Height / 2), host.Window)!.Value;
        host.Window.MouseWheel(centre, new Vector(0, 1), RawInputModifiers.None);
        Assert.Equal(5, page.ViewLength, 6);
        host.Window.MouseWheel(centre, new Vector(0, 1), RawInputModifiers.Control);
        Assert.Equal(4, page.ViewLength, 6);
        Assert.Equal(7.5, page.ViewStart + (page.ViewLength / 2), 2);

        // The scroll bar moves the view; Fit shows the whole file again
        scroll.Value = 1;
        Assert.Equal(1, page.ViewStart, 6);
        page.ZoomFitCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.False(page.IsZoomed);
        Assert.False(scrollRow.IsVisible);
        Assert.Equal("", page.ViewText);

        // Down to one second, no further
        for (var i = 0; i < 6; i++)
        {
            page.ZoomInCommand.Execute(null);
        }

        Assert.Equal(1, page.ViewLength, 6);
        Assert.False(page.ZoomInCommand.CanExecute(null));

        // Another file opens whole
        var video = OpenFile(host, "clip.mov");
        Assert.False(video.IsZoomed);
        Assert.Equal(2, video.ViewLength, 6);
    }

    [AvaloniaFact]
    public void Clicking_another_row_while_typing_applies_the_time_and_selects_that_row()
    {
        var host = Open();
        var page = OpenFile(host, "clip.mov");
        Mark(page, 0, 9);
        Mark(page, 20, 29);
        page.SelectedRow = page.Rows[0];
        Dispatcher.UIThread.RunJobs();
        var position = page.Position;

        // Enter applies a new end where the row is: the selection and the cursor stay
        Click(host, Cell(host, page.Rows[0], "End"));
        Editor(host, page.Rows[0], "End").Text = "15";
        host.Window.KeyPressQwerty(PhysicalKey.Enter, RawInputModifiers.None);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(0.6, page.Parts[0].End, 6);
        Assert.Same(page.Rows[0], page.SelectedRow);
        Assert.Equal(position, page.Position, 6);
        Assert.Equal(0.6, Find<CutBar>(host, "CutterBar").Parts![0].End, 6);

        // Typing, then a click on the second row: the time is applied and the second row is selected
        var first = page.Rows[0];
        Click(host, Cell(host, page.Rows[0], "End"));
        Editor(host, page.Rows[0], "End").Text = "18";
        Click(host, Cell(host, page.Rows[1], "Start"));
        Assert.Equal(0.72, page.Parts[0].End, 6);
        Assert.Same(first, page.Rows[0]);
        Assert.Same(page.Rows[1], page.SelectedRow);
        Assert.Equal(CutPartField.None, page.Rows[1].Editing);
        TestHost.RunUntil(() => Math.Abs(page.Position - 0.8) < 1e-6);
    }
}
