using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Ltc;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Ltc;

namespace SeekAndDecode.UI.Tests;

/// <summary>The Timecoder Read tab (spec/58 "Read tab", decisions M5d2-1, M5d2-2) with a fake reader.</summary>
public class TimecodeReadUiTests
{
    private const string Clip = @"D:\Show\camera A.mov";

    private static TestHost OpenRead()
    {
        var host = new TestHost();
        host.Window.Show();
        var vm = host.ViewModel;
        vm.NavigateCommand.Execute(vm.Timecoder);
        vm.Timecoder.SelectedTool = TimecoderTool.Read;
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        return host;
    }

    private static T Find<T>(TestHost host, string name) where T : Control =>
        host.Window.GetVisualDescendants().OfType<T>().First(c => c.Name == name);

    private static void Browse(TestHost host, string path = Clip)
    {
        var read = host.ViewModel.Timecoder.Read;
        host.Picker.MediaFile = path;
        read.BrowseCommand.Execute(null);
        TestHost.RunUntil(() => !read.IsProbing && read.FilePath == path);
        host.Window.UpdateLayout();
    }

    private static void ReadNow(TestHost host)
    {
        var read = host.ViewModel.Timecoder.Read;
        read.ReadCommand.Execute(null);
        TestHost.RunUntil(() => !read.ReadCommand.IsRunning);
        host.Window.UpdateLayout();
    }

    [AvaloniaFact]
    public void Generate_and_read_are_sidebar_sub_items_and_the_last_one_is_remembered()
    {
        var host = new TestHost();
        host.Window.Show();
        var vm = host.ViewModel;
        vm.NavigateCommand.Execute(vm.Timecoder);
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        Assert.Equal(["Generate", "Read"], vm.TopItems.Single(i => i.Title == "Timecoder").SubItems.Select(s => s.Title));
        Assert.Empty(host.Window.GetVisualDescendants().OfType<TabControl>());
        Assert.Contains("active", host.SidebarTool("Generate").Classes);

        host.SidebarTool("Read").Command!.Execute(null);
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Assert.True(Find<Panel>(host, "ReadTool").IsEffectivelyVisible);
        Assert.False(Find<Panel>(host, "GenerateTool").IsEffectivelyVisible);
        Assert.Contains("active", host.SidebarTool("Read").Classes);
        Assert.DoesNotContain("active", host.SidebarTool("Generate").Classes);
        Assert.Equal(TimecoderTool.Read, host.Settings.Current.Timecoder.LastTool);

        // Another page hides the sub-items; the next start opens on Read
        vm.NavigateCommand.Execute(vm.Files);
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();
        Assert.DoesNotContain(host.Window.GetVisualDescendants().OfType<Button>(),
            b => b.Classes.Contains("navSub") && b.IsEffectivelyVisible && Equals(b.GetValue(Avalonia.Automation.AutomationProperties.NameProperty), "Read"));
        var saved = host.Settings.Current;
        var next = new TestHost(savedSettings: _ => saved);
        Assert.Equal(TimecoderTool.Read, next.ViewModel.Timecoder.SelectedTool);
    }

    [AvaloniaFact]
    public void The_page_opens_on_generate_and_the_read_tab_waits_for_a_file()
    {
        var host = new TestHost();
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Timecoder);
        Dispatcher.UIThread.RunJobs();
        Assert.True(Find<Panel>(host, "GenerateTool").IsEffectivelyVisible);
        Assert.False(Find<Panel>(host, "ReadTool").IsEffectivelyVisible);

        host.ViewModel.Timecoder.SelectedTool = TimecoderTool.Read;
        Dispatcher.UIThread.RunJobs();
        host.Window.UpdateLayout();

        Assert.Equal(TimecodeReadViewModel.DropHint, Find<TextBlock>(host, "ReadFileDetails").Text);
        Assert.False(Find<Button>(host, "ReadButton").IsEnabled);
        Assert.False(Find<Border>(host, "ReadResultCard").IsVisible);
    }

    [AvaloniaFact]
    public void A_file_shows_its_details_and_channels_and_a_read_shows_start_segments_and_declared_timecode()
    {
        var host = OpenRead();
        host.LtcReader.Result = FakeLtcReader.TenMinutes();
        host.Settings.Update(s => s with { Timecoder = s.Timecoder with { ReadFolder = @"D:\Old" } });

        Browse(host);

        var read = host.ViewModel.Timecoder.Read;
        Assert.Equal(@"D:\Old", host.Picker.MediaStarts[0]);
        Assert.Equal(@"D:\Show", host.Settings.Current.Timecoder.ReadFolder);
        Assert.Equal("MOV  ·  10:00.000  ·  1 audio track", Find<TextBlock>(host, "ReadFileDetails").Text);
        Assert.Equal("#1  PCM 48 kHz stereo", Find<TextBlock>(host, "ReadTrackText").Text);
        Assert.False(Find<ComboBox>(host, "ReadTrackBox").IsVisible);
        Assert.True(Find<RadioButton>(host, "ReadLeftRadio").IsChecked);

        read.IsRight = true;
        ReadNow(host);

        Assert.Equal(LtcChannel.Right, Assert.Single(host.LtcReader.Reads).Channel);
        Assert.Equal("01:00:00:00 +20.0 ms (960 samples at 48 kHz)", Find<SelectableTextBlock>(host, "ReadStartText").Text);
        Assert.Equal("01:00:00:01  at 00:00.020", read.FirstText);
        Assert.Equal("05:00:00:00  at 10:20.020", read.LastText);
        Assert.Equal("25", read.RateText);
        Assert.Equal("20261208", read.UserBitsText);
        Assert.Equal("-6.0 dBFS peak", read.LevelText);
        Assert.Equal("01:00:00:00  (timecode track (stream 2)),  difference -1 frame (-20.0 ms)", read.DeclaredText);
        Assert.Equal("3 segments", Find<TextBlock>(host, "ReadSegmentsTitle").Text);
        Assert.Equal(["Jump", "Direction change", "End of file"], read.Segments.Select(s => s.End));
        Assert.True(read.Segments[2].IsBackward);
        Assert.Equal(3, Find<ItemsControl>(host, "ReadSegmentsList").GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().Count(p => p.Content is LtcSegmentRow));
        Assert.Contains("Start of file: 01:00:00:00 +20.0 ms (960 samples at 48 kHz)\r\n", read.ReportText, StringComparison.Ordinal);
        Assert.Contains("Channel: Right\r\n", read.ReportText, StringComparison.Ordinal);
    }

    [AvaloniaFact]
    public void Another_channel_or_track_clears_the_result_and_the_channel_is_remembered()
    {
        var host = OpenRead();
        host.LtcReader.Info = FakeLtcReader.Stereo(Clip, new LtcAudioTrack(1, 2, "AAC", 44100, 1));
        host.LtcReader.Result = FakeLtcReader.TenMinutes();
        Browse(host);
        var read = host.ViewModel.Timecoder.Read;
        Assert.True(Find<ComboBox>(host, "ReadTrackBox").IsVisible);
        ReadNow(host);
        Assert.True(read.HasResult);

        read.IsMix = true;
        Assert.False(read.HasResult);
        Assert.Equal(LtcChannel.Mix, host.Settings.Current.Timecoder.ReadChannel);

        ReadNow(host);
        read.SelectedTrack = read.Tracks[1];
        host.Window.UpdateLayout();
        Assert.False(read.HasResult);
        Assert.False(Find<RadioButton>(host, "ReadMixRadio").IsEffectivelyVisible);
        Assert.True(read.IsMono);
    }

    [AvaloniaFact]
    public void Reading_shows_progress_and_cancel_stops_it()
    {
        var host = OpenRead();
        host.LtcReader.Gate = new TaskCompletionSource();
        Browse(host);
        var read = host.ViewModel.Timecoder.Read;

        read.ReadCommand.Execute(null);
        TestHost.RunUntil(() => read.Percent == 40);
        host.Window.UpdateLayout();

        Assert.True(Find<Button>(host, "ReadCancelButton").IsVisible);
        Assert.True(Find<ProgressBar>(host, "ReadProgress").IsVisible);
        Assert.Equal("Reading the audio... 40 %", Find<TextBlock>(host, "ReadStatusText").Text);
        Assert.False(Find<Button>(host, "ReadBrowseButton").IsEnabled);

        read.CancelCommand.Execute(null);
        TestHost.RunUntil(() => !read.ReadCommand.IsRunning);
        host.Window.UpdateLayout();

        Assert.Equal("Cancelled", read.Status);
        Assert.False(read.IsBusy);
        Assert.False(read.HasResult);
        Assert.False(Find<Button>(host, "ReadCancelButton").IsVisible);
    }

    [AvaloniaFact]
    public void Nothing_found_suggests_the_other_channel_and_a_file_without_audio_cannot_be_read()
    {
        var host = OpenRead();
        Browse(host);
        ReadNow(host);

        Assert.Equal("No LTC found on Left. Try the other channel.", Find<TextBlock>(host, "ReadNotFoundText").Text);
        Assert.False(Find<Border>(host, "ReadSegmentsCard").IsVisible);

        host.LtcReader.Info = new LtcFileInfo(@"D:\silent.mp4", "mov", 1, [], null, LtcFileInfo.NoAudio);
        Browse(host, @"D:\silent.mp4");

        Assert.Equal(LtcFileInfo.NoAudio, Find<TextBlock>(host, "ReadFileError").Text);
        Assert.False(Find<Button>(host, "ReadButton").IsEnabled);
        Assert.False(host.ViewModel.Timecoder.Read.HasResult);
    }

    [AvaloniaFact]
    public void Reset_to_defaults_puts_the_channel_back_to_left()
    {
        var host = OpenRead();
        var read = host.ViewModel.Timecoder.Read;
        read.IsRight = true;
        Assert.Equal(LtcChannel.Right, host.Settings.Current.Timecoder.ReadChannel);

        host.Settings.ResetToDefaults();
        Dispatcher.UIThread.RunJobs();

        Assert.True(read.IsLeft);
        Assert.True(Find<RadioButton>(host, "ReadLeftRadio").IsChecked);
    }
}
