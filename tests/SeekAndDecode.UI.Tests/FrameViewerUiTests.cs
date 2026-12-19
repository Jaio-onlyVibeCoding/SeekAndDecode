using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.App.Views;
using SeekAndDecode.Core.Frames;
using PixelSize = SeekAndDecode.Core.Frames.PixelSize;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Frame viewer window (spec/50, M4b) with synthetic frames: navigation, Go to, view modes, A/B, export, the place kept.</summary>
public class FrameViewerUiTests
{
    private static TestHost Sample(params string[] files)
    {
        var host = new TestHost();
        host.Window.Show();
        foreach (var file in files.Length > 0 ? files : [@"D:\M\a.mp4", @"D:\M\b.mov", @"D:\M\alpha.mov", @"D:\M\song.mp3"])
        {
            host.Lister.File(file, 1000);
        }

        host.Import(@"D:\M");
        host.Settle();
        return host;
    }

    private static FileRowViewModel Row(TestHost host, string name) => host.ViewModel.Files.Rows.First(r => r.Name == name);

    private static FrameViewerViewModel Inspect(TestHost host, string name)
    {
        host.ViewModel.Files.InspectRowFramesCommand.Execute(Row(host, name));
        var viewer = host.ViewModel.Files.FrameViewer!;
        Idle(viewer);
        return viewer;
    }

    /// <summary>Everything asked has arrived and been drawn (the work runs on the thread pool, its end on the UI thread).</summary>
    private static void Idle(FrameViewerViewModel viewer)
    {
        for (var i = 0; i < 4; i++)
        {
            var idle = viewer.WhenIdleAsync();
            TestHost.RunUntil(() => idle.IsCompleted);
            Dispatcher.UIThread.RunJobs();
        }
    }

    private static Window Viewer(TestHost host) => host.FramePresenter.Window ?? throw new InvalidOperationException("The Frame viewer is not open.");

    private static T Find<T>(Window window, string name) where T : Control =>
        window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void Key(Window window, PhysicalKey key, RawInputModifiers modifiers = RawInputModifiers.None)
    {
        window.KeyPressQwerty(key, modifiers);
        window.KeyReleaseQwerty(key, modifiers);
        Dispatcher.UIThread.RunJobs();
    }

    private static byte[] Pixels(Bitmap bitmap)
    {
        var size = bitmap.PixelSize;
        var bytes = new byte[size.Width * size.Height * 4];
        var handle = GCHandle.Alloc(bytes, GCHandleType.Pinned);
        try
        {
            bitmap.CopyPixels(new PixelRect(size), handle.AddrOfPinnedObject(), bytes.Length, size.Width * 4);
            return bytes;
        }
        finally
        {
            handle.Free();
        }
    }

    [AvaloniaFact]
    public void The_row_icon_opens_the_viewer_on_the_first_frame_and_buttons_and_keys_step()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        var window = Viewer(host);

        Assert.Equal("Frame viewer - a.mp4", window.Title);
        Assert.Equal("F 1/50", viewer.A.FrameText);
        Assert.Equal("00:00:00.000", viewer.A.TimecodeText);
        Assert.NotNull(viewer.A.Image);

        viewer.NextCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 2/50", viewer.A.FrameText);
        Assert.Equal("00:00:00.040", viewer.A.TimecodeText);

        Key(window, PhysicalKey.End);
        Idle(viewer);
        Assert.Equal("F 50/50", viewer.A.FrameText);
        Key(window, PhysicalKey.ArrowRight);
        Idle(viewer);
        Assert.Equal("F 50/50", viewer.A.FrameText);
        Key(window, PhysicalKey.ArrowLeft);
        Idle(viewer);
        Assert.Equal("F 49/50", viewer.A.FrameText);
        Key(window, PhysicalKey.Home);
        Idle(viewer);
        Assert.Equal("F 1/50", viewer.A.FrameText);
        window.Close();
    }

    [AvaloniaFact]
    public void The_loading_state_does_not_light_up_after_the_frame_has_arrived()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");

        var until = DateTime.UtcNow + (FrameSideViewModel.LoadingDelay * 3);
        TestHost.RunUntil(() => DateTime.UtcNow > until);

        Assert.False(viewer.A.IsLoading);
        Assert.False(Find<Border>(Viewer(host), "LoadingIndicator").IsVisible);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Stepping_back_keeps_the_frames_before_it_so_the_next_steps_are_quick()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        viewer.GoToText = "f30";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);

        viewer.PreviousCommand.Execute(null);
        Idle(viewer);

        var last = host.Frames.Requests.Last();
        Assert.Equal(28 / 25.0, last.Time, 6);
        Assert.Equal(16 / 25.0, last.CacheFrom!.Value, 6);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Audio_rows_cannot_be_inspected_and_say_why()
    {
        var host = Sample();

        Assert.False(Row(host, "song.mp3").CanInspectFrames);
        Assert.Equal(FrameViewerTexts.NoPictureTip, Row(host, "song.mp3").InspectFramesTip);
        Assert.True(Row(host, "a.mp4").CanInspectFrames);
        host.ViewModel.Files.InspectRowFramesCommand.Execute(Row(host, "song.mp3"));
        Assert.Null(host.FramePresenter.Window);
    }

    [AvaloniaFact]
    public void The_toolbar_compares_two_checked_files_and_has_no_inspect_button()
    {
        var host = Sample();
        var files = host.ViewModel.Files;
        // One file is inspected from its row icon or the right click only (user 2026-11-14)
        Assert.Null(host.Window.FindControl<Button>("InspectCheckedButton"));
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<Button>(), b => b.Content as string == "Inspect frames");
        Assert.False(files.CanCompareChecked);

        Row(host, "a.mp4").CheckBoxValue = true;
        host.Settle();
        Assert.False(files.CanCompareChecked);

        Row(host, "b.mov").CheckBoxValue = true;
        host.Settle();
        Assert.True(files.CanCompareChecked);

        files.CompareCheckedCommand.Execute(null);
        var viewer = files.FrameViewer!;
        Idle(viewer);
        Assert.True(viewer.IsCompare);
        Assert.Equal("Frame viewer - a.mp4 vs b.mov", Viewer(host).Title);

        Row(host, "song.mp3").CheckBoxValue = true;
        Row(host, "a.mp4").CheckBoxValue = false;
        host.Settle();
        Assert.False(files.CanCompareChecked);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Go_to_takes_frame_numbers_and_timecodes_clamps_and_marks_invalid_input()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        var box = Find<TextBox>(Viewer(host), "GoToBox");

        viewer.GoToText = "f10";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 10/50", viewer.A.FrameText);
        Assert.Equal("", viewer.GoToText); // understood: the box empties (decision M4b-14)

        viewer.GoToText = "00:00:01.000";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 26/50", viewer.A.FrameText);
        Assert.Equal("00:00:01.000", viewer.A.TimecodeText);

        viewer.GoToText = "f999";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 50/50", viewer.A.FrameText);

        viewer.GoToText = "abc";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        Assert.True(viewer.GoToInvalid);
        Assert.Contains("invalid", box.Classes);
        Assert.Equal(GoToParser.InvalidTip, ToolTip.GetTip(box));
        Assert.Equal("abc", viewer.GoToText); // not understood: it stays to be corrected
        Assert.Equal("F 50/50", viewer.A.FrameText);

        viewer.GoToText = "1";
        Assert.False(viewer.GoToInvalid);
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 26/50", viewer.A.FrameText); // a plain number is seconds (decision M4b-5)

        viewer.GoToText = "000001.5";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("00:00:01.480", viewer.A.TimecodeText); // hhmmss with milliseconds: the frame on screen at 1.5 s
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Alpha_modes_are_disabled_without_alpha_with_a_tip_and_work_with_alpha()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        var window = Viewer(host);
        var mask = Find<ToggleButton>(window, "AlphaMaskModeButton");

        Assert.False(mask.IsEnabled);
        Assert.Equal(FrameViewerTexts.NoAlphaTip, ToolTip.GetTip(mask));
        viewer.IsAlphaMask = true;
        Assert.Equal(FrameViewMode.Normal, viewer.ViewMode);

        viewer.OpenAsync(@"D:\M\alpha.mov");
        Idle(viewer);
        Assert.True(mask.IsEnabled);
        viewer.IsAlphaMask = true;
        Idle(viewer);
        Assert.Equal(FrameViewMode.AlphaMask, viewer.ViewMode);
        var pixels = Pixels(viewer.A.Image!);
        Assert.Equal(0, pixels[(50 * 160 * 4) + 0]); // left edge: transparent, black in the mask
        Assert.True(pixels[(50 * 160 * 4) + (159 * 4)] > 250); // right edge: opaque, white
        window.Close();
    }

    [AvaloniaFact]
    public void Inspect_on_another_row_uses_the_same_window_and_keeps_frame_number_and_view_mode()
    {
        var host = Sample();
        var viewer = Inspect(host, "alpha.mov");
        var window = Viewer(host);
        viewer.GoToText = "f12";
        viewer.GoToCommand.Execute(null);
        viewer.IsCheckerboard = true;
        Idle(viewer);

        host.ViewModel.Files.InspectRowFramesCommand.Execute(Row(host, "b.mov"));
        Idle(viewer);

        Assert.Same(window, Viewer(host));
        Assert.Equal("Frame viewer - b.mov", window.Title);
        Assert.Equal("F 12/50", viewer.A.FrameText);
        Assert.Equal(FrameViewMode.Normal, viewer.ViewMode); // b.mov has no alpha: the alpha mode cannot stay
        window.Close();
    }

    [AvaloniaFact]
    public void The_view_mode_stays_when_the_next_file_has_alpha_too()
    {
        var host = Sample(@"D:\M\alpha1.mov", @"D:\M\alpha2.mov");
        var viewer = Inspect(host, "alpha1.mov");
        viewer.IsAlphaMask = true;
        Idle(viewer);

        host.ViewModel.Files.InspectRowFramesCommand.Execute(Row(host, "alpha2.mov"));
        Idle(viewer);

        Assert.Equal(FrameViewMode.AlphaMask, viewer.ViewMode);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Compare_moves_both_files_to_the_same_frame_and_shows_end_of_file()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\short.mp4");
        host.Frames.FrameCounts["short.mp4"] = 20;
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        Assert.Equal(["short.mp4"], viewer.PickChoices.Select(c => c.Name));
        viewer.PickBCommand.Execute(viewer.PickChoices[0]);
        Idle(viewer);
        var window = Viewer(host);
        Assert.Equal("Compare", Find<Button>(window, "OpenFileBButton").Content);

        viewer.NextCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 2/50", viewer.A.FrameText);
        Assert.Equal("F 2/20", viewer.B.FrameText);
        Assert.Equal("F 2/50", viewer.MainFrameText); // of the longer file

        viewer.LastCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 50/50", viewer.A.FrameText);
        Assert.Equal("F 20/20", viewer.B.FrameText);
        Assert.Equal(FrameViewerTexts.EndOfFile, viewer.B.StateText);
        Assert.True(Find<TextBlock>(window, "StateBText").IsVisible);

        // Linked, one set of controls: Main (A), A being the longer file (decisions M4b-6, M4b-13).
        Assert.False(Find<WrapPanel>(window, "ControlsB").IsVisible);
        Assert.Equal("Main (A)", Find<TextBlock>(window, "ControlsALabel").Text);
        Assert.True(Find<WrapPanel>(window, "ControlsA").IsEnabled);
        Assert.False(Find<TimelineBar>(window, "TimelineB").IsEnabled);
        Assert.True(Find<TimelineBar>(window, "Timeline").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void Comparing_from_a_frame_puts_the_main_timeline_there()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        viewer.GoToText = "f25";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);

        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.First(c => c.Name == "b.mov"));
        Idle(viewer);

        Assert.Equal("F 25/50", viewer.B.FrameText);
        Assert.Equal(24 / 25.0, viewer.TimelineValue, 6);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void When_b_is_longer_a_s_controls_go_on_to_the_end_of_b()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\long.mp4");
        host.Frames.FrameCounts["long.mp4"] = 80;
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.Single());
        Idle(viewer);

        Assert.Equal(80 / 25.0, viewer.TimelineMaximum, 6);
        Assert.Equal("Main (B)", viewer.ControlsALabel); // the controls count the frames of B, the longer file
        var window = Viewer(host);
        var barA = Find<TimelineBar>(window, "TimelineA");
        var barB = Find<TimelineBar>(window, "TimelineB");
        Assert.Equal(viewer.TimelineMaximum, barA.Scale, 6); // one scale for every bar
        Assert.Equal(50 / 25.0, barA.Length, 6); // A's timeline stops at its own end
        Assert.Equal(barB.Bounds.Width, barA.Bounds.Width, 3);
        Assert.Equal(TimelineBar.Pad + ((barB.EndX - TimelineBar.Pad) * 50 / 80), barA.EndX, 3);

        viewer.GoToText = "f70";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 70/80", viewer.MainFrameText);
        Assert.Equal("F 50/50", viewer.A.FrameText);
        Assert.Equal(FrameViewerTexts.EndOfFile, viewer.A.StateText);
        Assert.Equal("F 70/80", viewer.B.FrameText);

        viewer.LastCommand.Execute(null);
        viewer.NextCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 80/80", viewer.MainFrameText); // not past the end of B
        Assert.Equal(79 / 25.0, viewer.TimelineValue, 6);

        viewer.BeginScrub();
        viewer.CommitTimeline(2.4); // past the end of A: frame 61 of B
        Idle(viewer);
        Assert.Equal("F 61/80", viewer.MainFrameText);
        Assert.Equal("F 61/80", viewer.B.FrameText);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Linked_files_with_different_frame_rates_show_the_same_moment_and_their_cursors_line_up()
    {
        // A: 2 s at 25 fps; B: 3 s at 50 fps. The main timeline and B's cover 3 s, A's ends at 2 s on the same scale (decision M4b-10).
        var host = Sample(@"D:\M\a.mp4", @"D:\M\b 50fps.mp4");
        host.Frames.FrameCounts["b 50fps.mp4"] = 150;
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.Single());
        Idle(viewer);
        var window = Viewer(host);
        var main = Find<TimelineBar>(window, "Timeline");
        var barA = Find<TimelineBar>(window, "TimelineA");
        var barB = Find<TimelineBar>(window, "TimelineB");

        viewer.GoToText = "1";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 51/150", viewer.MainFrameText); // B's frames: the longer file
        Assert.Equal("F 51/150", viewer.B.FrameText);
        Assert.Equal("F 26/50", viewer.A.FrameText);
        Assert.Equal(main.CursorX, barA.CursorX, 3);
        Assert.Equal(main.CursorX, barB.CursorX, 3);

        viewer.NextCommand.Execute(null); // 1.02 s: A still shows the frame that started at 1.00 s
        Idle(viewer);
        Assert.Equal("F 52/150", viewer.B.FrameText);
        Assert.Equal("F 26/50", viewer.A.FrameText);

        viewer.BeginScrub();
        viewer.CommitTimeline(2.5); // between A's end and B's: A stays on its last frame
        Idle(viewer);
        Assert.Equal("F 126/150", viewer.B.FrameText);
        Assert.Equal("F 50/50", viewer.A.FrameText);
        Assert.Equal(FrameViewerTexts.EndOfFile, viewer.A.StateText);
        Assert.Equal("", viewer.B.StateText);
        Assert.Equal(main.CursorX, barB.CursorX, 3);
        Assert.Equal(TimelineBar.XFor(49 / 25.0, barA.Scale, barA.Bounds.Width), barA.CursorX, 3); // A's cursor stopped on its last frame
        Assert.True(barA.CursorX < main.CursorX);

        viewer.IsLinked = false;
        viewer.GoToText = "f10";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        viewer.IsLinked = true; // B goes to the moment A shows: 0.36 s
        Idle(viewer);
        Assert.Equal("F 10/50", viewer.A.FrameText);
        Assert.Equal("F 19/150", viewer.B.FrameText);
        Assert.Equal("", viewer.A.StateText);
        window.Close();
    }

    [AvaloniaFact]
    public void View_on_list_brings_the_main_window_forward_with_the_file_selected_not_checked()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\Sub\b.mov");
        var files = host.ViewModel.Files;
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.Single());
        Idle(viewer);
        var window = Viewer(host);
        Assert.True(Find<Button>(window, "ViewOnListBButton").IsVisible);
        files.CollapseAllCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.DoesNotContain(files.Rows, r => r.Name == "b.mov");

        viewer.ViewOnListBCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();

        Assert.Equal(1, host.FramePresenter.MainWindowShown);
        Assert.Equal("b.mov", files.SelectedRow?.Name); // the closed folders opened
        Assert.False(files.SelectedRow!.IsChecked);

        viewer.ViewOnListACommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal("a.mp4", files.SelectedRow?.Name);
        Assert.Equal(2, host.FramePresenter.MainWindowShown);
        window.Close();
    }

    [AvaloniaFact]
    public void View_on_list_says_when_the_search_hides_the_file_or_it_left_the_list()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\b.mov");
        var files = host.ViewModel.Files;
        var viewer = Inspect(host, "a.mp4");
        var window = Viewer(host);
        Assert.False(Find<Button>(window, "ViewOnListBButton").IsVisible); // only with B

        files.QuickSearchText = "b.mov";
        Dispatcher.UIThread.RunJobs();
        viewer.ViewOnListACommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        Assert.Equal(FrameViewerTexts.HiddenInList("a.mp4"), files.Notice.Text);
        Assert.Equal("b.mov", files.QuickSearchText); // the search stays

        files.QuickSearchText = "";
        Dispatcher.UIThread.RunJobs();
        files.RequestClearCommand.Execute(null);
        files.ConfirmClearCommand.Execute(null);
        Dispatcher.UIThread.RunJobs();
        viewer.ViewOnListACommand.Execute(null);
        Assert.Equal(FrameViewerTexts.NotInList, viewer.ExportNotice.Text);
        window.Close();
    }

    [AvaloniaFact]
    public void Unlinked_files_use_their_own_timelines_and_controls_and_linking_again_brings_b_to_a()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.First(c => c.Name == "b.mov"));
        Idle(viewer);
        var window = Viewer(host);

        viewer.IsLinked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<WrapPanel>(window, "ControlsB").IsVisible); // not linked: B's own controls appear and the first ones are A's (decision M4b-13)
        Assert.True(Find<WrapPanel>(window, "ControlsB").IsEnabled);
        Assert.Equal("A", viewer.ControlsALabel);
        Assert.False(Find<TimelineBar>(window, "Timeline").IsEnabled);
        Assert.False(Find<TimelineBar>(window, "Timeline").ShowCursor); // grey, without a cursor (decision M4b-10)
        Assert.True(Find<TimelineBar>(window, "TimelineA").IsEnabled);
        viewer.NextBCommand.Execute(null);
        viewer.NextBCommand.Execute(null);
        Idle(viewer);
        viewer.NextCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 2/50", viewer.A.FrameText);
        Assert.Equal("F 3/50", viewer.B.FrameText);

        viewer.GoToTextB = "f40";
        viewer.GoToBCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 40/50", viewer.B.FrameText);
        Assert.Equal(39 / 25.0, viewer.B.TimelineValue, 6);

        viewer.BeginScrubSide(viewer.B);
        viewer.ScrubSide(viewer.B, 0.8);
        Idle(viewer);
        Assert.True(viewer.B.IsPreview);
        viewer.CommitSide(viewer.B, 0.8);
        Idle(viewer);
        Assert.False(viewer.B.IsPreview);
        Assert.Equal("F 21/50", viewer.B.FrameText);
        Assert.Equal("F 2/50", viewer.A.FrameText);

        viewer.IsLinked = true;
        Idle(viewer);
        Assert.Equal("F 2/50", viewer.B.FrameText); // B goes to the moment A shows (decisions M4b-6, M4b-10)
        viewer.NextCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 3/50", viewer.A.FrameText);
        Assert.Equal("F 3/50", viewer.B.FrameText);
        window.Close();
    }

    [AvaloniaFact]
    public void An_image_in_a_comparison_has_no_timeline_and_its_own_controls_are_grey()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\still.png");
        host.Frames.FrameCounts["still.png"] = 1;
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.Single());
        Idle(viewer);
        var window = Viewer(host);

        Assert.True(viewer.B.IsImage);
        Assert.True(Find<TextBlock>(window, "ImageBText").IsVisible);
        Assert.Equal(FrameViewerTexts.ImageNoTimeline, Find<TextBlock>(window, "ImageBText").Text);
        Assert.False(Find<TimelineBar>(window, "TimelineB").IsEffectivelyVisible);

        viewer.LastCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("F 50/50", viewer.MainFrameText);
        Assert.Equal("", viewer.B.StateText); // an image is not "at its end"

        viewer.IsLinked = false;
        Dispatcher.UIThread.RunJobs();
        Assert.False(Find<WrapPanel>(window, "ControlsB").IsEnabled);
        window.Close();
    }

    [AvaloniaFact]
    public void A_click_on_the_view_button_already_on_keeps_it_on()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.First(c => c.Name == "b.mov"));
        Idle(viewer);
        var window = Viewer(host);
        var normal = Find<ToggleButton>(window, "NormalModeButton");
        var sideBySide = Find<ToggleButton>(window, "SideBySideButton");

        Click(window, normal);
        Click(window, sideBySide);

        Assert.True(normal.IsChecked);
        Assert.True(sideBySide.IsChecked);
        Assert.Equal(FrameViewMode.Normal, viewer.ViewMode);
        Assert.Equal(FrameCompareView.SideBySide, viewer.CompareView);
        window.Close();
    }

    private static void Click(Window window, Control control)
    {
        var center = control.TranslatePoint(new Point(control.Bounds.Width / 2, control.Bounds.Height / 2), window)!.Value;
        window.MouseDown(center, MouseButton.Left);
        window.MouseUp(center, MouseButton.Left);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_difference_of_a_file_with_itself_is_black()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\Copy\a.mp4");
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.Single());
        Idle(viewer);

        viewer.IsDifference = true;
        Idle(viewer);

        var pixels = Pixels(viewer.DifferenceImage!);
        Assert.True(FramePixels.IsBlack(pixels));
        Assert.False(viewer.HasNotice);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Difference_scales_b_to_a_and_different_frame_rates_are_shown()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\big 30fps.mp4");
        host.Frames.Sizes["big 30fps.mp4"] = new PixelSize(320, 180);
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.Single());
        Idle(viewer);
        Assert.Contains("Different frame rates: A 25 fps, B 30 fps", viewer.Notice, StringComparison.Ordinal);

        viewer.IsDifference = true;
        Idle(viewer);

        Assert.Contains("B scaled from 320x180", viewer.Notice, StringComparison.Ordinal);
        Assert.Equal(new PixelSize(160, 90), host.Frames.Requests.Last(r => r.Name == "big 30fps.mp4").Size);
        Assert.Equal(new Avalonia.PixelSize(160, 90), viewer.DifferenceImage!.PixelSize);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Inspecting_another_file_in_difference_brings_b_to_the_new_size_of_a()
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\b.mov", @"D:\M\wide.mp4");
        host.Frames.Sizes["wide.mp4"] = new PixelSize(200, 100);
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.First(c => c.Name == "b.mov"));
        Idle(viewer);
        viewer.IsDifference = true;
        Idle(viewer);

        Inspect(host, "wide.mp4");

        Assert.Equal(new PixelSize(200, 100), viewer.B.RequestSize);
        Assert.Equal(new Avalonia.PixelSize(200, 100), viewer.DifferenceImage!.PixelSize);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Releasing_the_timeline_on_a_keyframe_in_linked_ab_shows_the_exact_frames()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.First(c => c.Name == "b.mov"));
        Idle(viewer);

        // 0.8 s is frame 21, a keyframe of the fake: the preview already shows it.
        viewer.BeginScrub();
        viewer.Scrub(0.8);
        Idle(viewer);
        Assert.True(viewer.A.IsPreview);
        Assert.True(viewer.B.IsPreview);

        viewer.CommitTimeline(0.8);
        Idle(viewer);

        Assert.False(viewer.A.IsPreview);
        Assert.False(viewer.B.IsPreview);
        Assert.Equal("F 21/50", viewer.A.FrameText);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Export_right_after_a_step_names_the_frame_that_is_shown()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        var shown = viewer.A.Frame!;
        viewer.OpenExportCommand.Execute(null);
        Idle(viewer);

        // The next frame is asked for but has not arrived yet.
        viewer.NextCommand.Execute(null);
        viewer.ExportCommand.Execute(null);
        Idle(viewer);

        var request = host.FrameExporter.Requests.Single();
        Assert.Equal(shown.Time, request.A.FrameTime);
        Assert.Equal(1, request.A.FrameNumber);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void While_frames_are_counted_numbers_are_marked_and_last_waits_for_the_end()
    {
        var host = Sample();
        host.Frames.HoldIndex = true;
        host.ViewModel.Files.InspectRowFramesCommand.Execute(Row(host, "a.mp4"));
        var viewer = host.ViewModel.Files.FrameViewer!;
        TestHost.RunUntil(() => viewer.A.Image is not null && viewer.A.Index.Count == 10);
        Dispatcher.UIThread.RunJobs();
        var window = Viewer(host);

        Assert.False(viewer.CanGoLast);
        Assert.False(Find<Button>(window, "LastButton").IsEnabled);
        Assert.True(Find<StackPanel>(window, "IndexIndicator").IsVisible);
        Assert.Equal("F 1/~50", viewer.A.FrameText);

        viewer.GoToText = "f30";
        viewer.GoToCommand.Execute(null);
        TestHost.RunUntil(() => viewer.A.FrameText.StartsWith("F ~30", StringComparison.Ordinal));
        Assert.Equal("F ~30/~50", viewer.A.FrameText);
        Assert.StartsWith("~", viewer.A.TimecodeText, StringComparison.Ordinal);

        host.Frames.ReleaseIndex();
        Idle(viewer);
        Assert.Equal("F 30/50", viewer.A.FrameText);
        Assert.True(viewer.CanGoLast);
        Assert.False(Find<StackPanel>(window, "IndexIndicator").IsVisible);
        window.Close();
    }

    [AvaloniaFact]
    public void The_timeline_previews_while_dragged_and_lands_on_the_exact_frame()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");

        viewer.BeginScrub();
        viewer.Scrub(1.0);
        Idle(viewer);
        Assert.Equal("00:00:01.000", viewer.ScrubText);
        Assert.True(viewer.A.IsPreview);
        Assert.Equal("F 21/50", viewer.A.FrameText); // keyframe before 1 s in the fake: every 10th frame

        viewer.CommitTimeline(1.0);
        Idle(viewer);
        Assert.False(viewer.A.IsPreview);
        Assert.Equal("F 26/50", viewer.A.FrameText);
        Assert.Equal("", viewer.ScrubText);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Export_starts_in_the_source_folder_and_says_where_it_saved()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        viewer.GoToText = "f7";
        viewer.GoToCommand.Execute(null);
        Idle(viewer);
        host.FrameExporter.Existing.Add(@"D:\M\a_f000007.png");

        Key(Viewer(host), PhysicalKey.E, RawInputModifiers.Control);
        Idle(viewer);
        Assert.True(viewer.IsExportOpen);
        Assert.Equal(@"D:\M", viewer.ExportFolder);
        Assert.False(viewer.HasExportProblem);
        viewer.ExportCommand.Execute(null);
        Idle(viewer);

        var request = host.FrameExporter.Requests.Single();
        Assert.Equal(FrameExportKind.OneFile, request.Kind);
        Assert.Equal(7, request.A.FrameNumber);
        Assert.Null(request.Size);
        Assert.False(viewer.IsExportOpen);
        Assert.Equal("Saved a_f000007_2.png", viewer.ExportNotice.Text);
        Assert.True(Find<Button>(Viewer(host), "OpenExportFolderButton").IsVisible);
        viewer.OpenExportFolderCommand.Execute(null);
        Assert.Contains(@"select D:\M\a_f000007_2.png", host.Shell.Launches);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Export_with_a_custom_size_keeps_the_aspect_ratio()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenExportCommand.Execute(null);
        Idle(viewer);

        viewer.UseCustomSize = true;
        viewer.ExportWidth = 1280;
        Assert.Equal(720m, viewer.ExportHeight);
        viewer.ExportHeight = 100;
        Assert.Equal(178m, viewer.ExportWidth);
        viewer.ExportCommand.Execute(null);
        Idle(viewer);

        Assert.Equal(new PixelSize(178, 100), host.FrameExporter.Requests.Single().Size);
        viewer.ResetExportSizeCommand.Execute(null);
        Assert.Equal(160m, viewer.ExportWidth);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void A_folder_that_cannot_be_written_is_shown_and_another_can_be_chosen()
    {
        var host = Sample();
        host.FrameExporter.Unwritable.Add(@"D:\M");
        var viewer = Inspect(host, "a.mp4");
        host.Picker.BrowseResult = new TaskCompletionSource<string?>();
        host.Picker.BrowseResult.SetResult(@"E:\Stills");

        viewer.OpenExportCommand.Execute(null);
        Idle(viewer);
        Assert.Equal("This folder cannot be written to. Choose another folder.", viewer.ExportProblem);
        Assert.True(Find<TextBlock>(Viewer(host), "ExportProblemText").IsVisible);

        viewer.BrowseExportFolderCommand.Execute(null);
        Idle(viewer);
        Assert.Equal(@"E:\Stills", viewer.ExportFolder);
        Assert.Same(Viewer(host), host.Picker.ExportOwners.Single()); // the dialog belongs to the viewer, which stays in front
        Assert.False(viewer.HasExportProblem);
        viewer.ExportCommand.Execute(null);
        Idle(viewer);
        Assert.Equal(@"E:\Stills", host.FrameExporter.Requests.Single().Folder);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Export_in_alpha_mask_writes_the_mask_that_is_shown()
    {
        var host = Sample();
        var viewer = Inspect(host, "alpha.mov");
        viewer.IsAlphaMask = true;
        viewer.OpenExportCommand.Execute(null);
        Idle(viewer);
        viewer.ExportCommand.Execute(null);
        Idle(viewer);

        var request = host.FrameExporter.Requests.Single();
        Assert.True(request.AlphaMask); // decision M4b-15
        Assert.EndsWith("alpha_f000001_alpha.png", viewer.LastExportFile, StringComparison.Ordinal);

        viewer.IsCheckerboard = true; // the other view modes export the file itself
        viewer.ExportCommand.Execute(null);
        Idle(viewer);
        Assert.False(host.FrameExporter.Requests.Last().AlphaMask);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Compare_export_offers_a_b_both_and_the_composites()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        viewer.OpenFileBCommand.Execute(null);
        viewer.PickBCommand.Execute(viewer.PickChoices.First(c => c.Name == "b.mov"));
        Idle(viewer);

        viewer.OpenExportCommand.Execute(null);
        Idle(viewer);
        Assert.Equal(FrameExportTarget.SideBySide, viewer.SelectedExport!.Target);
        Assert.Equal(5, viewer.ExportChoices.Count);
        Assert.Equal(new decimal(320), viewer.ExportWidth);

        viewer.SelectedExport = viewer.ExportChoices.Single(c => c.Target == FrameExportTarget.AAndB);
        Assert.False(viewer.CanUseCustomSize);
        viewer.ExportCommand.Execute(null);
        Idle(viewer);

        Assert.Equal(2, host.FrameExporter.Requests.Count);
        Assert.Equal("Saved a_f000001.png and b_f000001.png", viewer.ExportNotice.Text);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Full_screen_with_f11_and_esc_leaves_it()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        var window = Viewer(host);

        Key(window, PhysicalKey.F11);
        Assert.True(viewer.IsFullScreen);
        Assert.Equal(WindowState.FullScreen, window.WindowState);
        Key(window, PhysicalKey.Escape);
        Assert.False(viewer.IsFullScreen);
        Assert.Equal(WindowState.Normal, window.WindowState);
        window.Close();
    }

    [AvaloniaFact]
    public void Zoom_one_to_one_and_back_to_fit()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");

        viewer.OneToOneCommand.Execute(null);
        Assert.False(viewer.Zoom.IsFit);
        Assert.Equal(1, viewer.Zoom.Scale);
        Assert.Equal(viewer.Zoom, Find<App.Views.FrameCanvas>(Viewer(host), "CanvasA").Zoom);
        viewer.FitCommand.Execute(null);
        Assert.True(viewer.Zoom.IsFit);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void A_file_that_cannot_be_read_says_so_in_the_window()
    {
        var host = Sample(@"D:\M\broken.mp4");
        var viewer = Inspect(host, "broken.mp4");

        Assert.Equal("This file cannot be read.", viewer.A.Error);
        Assert.True(Find<TextBlock>(Viewer(host), "ErrorAText").IsVisible);
        Viewer(host).Close();
    }

    [AvaloniaFact]
    public void Closing_the_window_closes_the_files_and_opening_again_starts_fresh()
    {
        var host = Sample();
        var viewer = Inspect(host, "a.mp4");
        Viewer(host).Close();
        Dispatcher.UIThread.RunJobs();

        Assert.False(viewer.A.IsOpen);
        Assert.Null(host.FramePresenter.Window);
        Inspect(host, "b.mov");
        Assert.Equal("F 1/50", viewer.A.FrameText);
        Viewer(host).Close();
    }

    // ---- Screenshots (reviewed by eye, then kept as baselines) ----

    public static TheoryData<string> Screens => new() { "viewer-normal", "viewer-checkerboard", "viewer-sbs", "viewer-difference", "viewer-export", "viewer-pick-b", "viewer-narrow" };

    [AvaloniaTheory]
    [MemberData(nameof(Screens))]
    public void Viewer_matches_baseline(string screen)
    {
        var host = Sample(@"D:\M\a.mp4", @"D:\M\alpha.mov", @"D:\M\b.mov");
        host.Frames.FrameCounts["b.mov"] = 30; // B shorter: its own timeline stops before the main one
        var viewer = Inspect(host, screen == "viewer-checkerboard" ? "alpha.mov" : "a.mp4");
        var window = Viewer(host);
        var width = screen == "viewer-narrow" ? 900 : 1280;
        window.Width = width;
        window.Height = 720;
        viewer.GoToText = "f25";
        viewer.GoToCommand.Execute(null);
        switch (screen)
        {
            case "viewer-checkerboard":
                viewer.IsCheckerboard = true;
                break;
            case "viewer-sbs":
            case "viewer-narrow":
            case "viewer-difference":
                viewer.OpenFileBCommand.Execute(null);
                viewer.PickBCommand.Execute(viewer.PickChoices.First(c => c.Name == "b.mov"));
                Idle(viewer);
                if (screen == "viewer-difference")
                {
                    viewer.IsDifference = true;
                    viewer.IsLinked = false;
                    viewer.GoToTextB = "f30";
                    viewer.GoToBCommand.Execute(null);
                }

                break;
            case "viewer-export":
                viewer.OpenExportCommand.Execute(null);
                break;
            case "viewer-pick-b":
                viewer.OpenFileBCommand.Execute(null);
                break;
        }

        Idle(viewer);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
        Dispatcher.UIThread.RunJobs();
        using var frame = window.CaptureRenderedFrame() ?? throw new InvalidOperationException("No frame rendered");
        window.Close();

        var name = $"{screen}_{width}x720@100.png";
        var actualPath = Path.Combine(ScreenshotTests.SnapshotFolder, "actual", name);
        Directory.CreateDirectory(Path.GetDirectoryName(actualPath)!);
        frame.Save(actualPath, PngBitmapEncoderOptions.Default);
        var baselinePath = Path.Combine(ScreenshotTests.SnapshotFolder, name);
        if (Environment.GetEnvironmentVariable("SAD_UPDATE_SNAPSHOTS") == "1")
        {
            File.Copy(actualPath, baselinePath, overwrite: true);
            return;
        }

        Assert.True(File.Exists(baselinePath), $"Missing baseline {baselinePath}. Review {actualPath} and run with SAD_UPDATE_SNAPSHOTS=1 to accept it.");
        using var actual = new Bitmap(actualPath);
        using var baseline = new Bitmap(baselinePath);
        var share = ScreenshotTests.DifferentShare(actual, baseline);
        Assert.True(share <= ScreenshotTests.MaxDifferentShare, $"{name}: {share:P2} of the pixels differ from the baseline. Compare {actualPath}.");
    }
}
