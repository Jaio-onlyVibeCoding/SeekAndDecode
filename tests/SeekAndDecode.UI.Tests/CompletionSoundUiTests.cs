using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using Avalonia.VisualTree;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.UI.Tests;

/// <summary>Completion sounds and Settings > Notifications (spec/60).</summary>
public class CompletionSoundUiTests
{
    private static TestHost Queued(Func<AppSettings, AppSettings>? settings = null)
    {
        var host = new TestHost(savedSettings: settings);
        host.Window.Show();
        host.Lister.File(@"D:\M\a.mp4", 1000).File(@"D:\M\b.mp4", 1000);
        host.Import(@"D:\M");
        host.Settle();
        var files = host.ViewModel.Files;
        foreach (var row in files.Rows.Where(r => r.IsFile))
        {
            row.CheckBoxValue = true;
        }

        Dispatcher.UIThread.RunJobs();
        files.ConvertCheckedCommand.Execute(null);
        var queue = files.RenderQueue!;
        queue.AddToQueueCommand.Execute(null);
        TestHost.RunUntil(() => !queue.AddToQueueCommand.IsRunning);
        queue.StartPauseCommand.Execute(null);
        TestHost.RunUntil(() => host.Runner.Started.Count == 1);
        return host;
    }

    private static void WaitIdle(TestHost host)
    {
        TestHost.RunUntil(() =>
        {
            host.ViewModel.Files.RenderQueue!.Tick();
            return !host.ViewModel.Files.RenderQueue.IsActive;
        });
        TestHost.RunUntil(() => !host.Queue.State.IsActive);
        Thread.Sleep(50);
        Dispatcher.UIThread.RunJobs();
    }

    [AvaloniaFact]
    public void The_end_of_the_queue_plays_the_success_sound_once()
    {
        var host = Queued();

        host.Runner.Finish(@"D:\M\a.mov");
        host.Runner.Finish(@"D:\M\b.mov");
        TestHost.RunUntil(() => !host.Sounds.Played.IsEmpty);
        WaitIdle(host);

        Assert.Equal([new SoundRequest(SoundKind.Success, null)], host.Sounds.Played);
    }

    [AvaloniaFact]
    public void A_failed_job_gives_the_error_sound_and_each_file_can_have_its_own()
    {
        var host = Queued(s => s with { Notifications = new NotificationSettings { PlayAfterEachFile = true, ErrorSound = @"D:\S\oops.wav" } });

        host.Runner.Finish(@"D:\M\a.mov");
        TestHost.RunUntil(() => host.Sounds.Played.Count == 1);
        host.Runner.Fail(@"D:\M\b.mov", "broken");
        TestHost.RunUntil(() => host.Sounds.Played.Count == 3);
        WaitIdle(host);

        Assert.Equal(
            [new SoundRequest(SoundKind.Success, null), new SoundRequest(SoundKind.Error, @"D:\S\oops.wav"), new SoundRequest(SoundKind.Error, @"D:\S\oops.wav")],
            host.Sounds.Played);
    }

    [AvaloniaFact]
    public void Cancelling_everything_plays_nothing()
    {
        var host = Queued();

        host.ViewModel.Files.RenderQueue!.CancelAllCommand.Execute(null);
        Assert.True(host.ViewModel.Files.RenderQueue.IsConfirmVisible);
        host.ViewModel.Files.RenderQueue.ConfirmCommand.Execute(null);
        WaitIdle(host);

        Assert.Empty(host.Sounds.Played);
    }

    [AvaloniaFact]
    public void Settings_notifications_choose_test_and_reset_a_custom_sound()
    {
        var host = new TestHost();
        host.Window.Show();
        host.ViewModel.NavigateCommand.Execute(host.ViewModel.Settings);
        Dispatcher.UIThread.RunJobs();
        var section = host.ViewModel.Settings.Notifications;
        Assert.True(section.PlayWhenQueueFinishes);
        Assert.False(section.PlayAfterEachFile);
        Assert.Equal("Windows sound (Windows Proximity Notification)", section.SuccessSoundText);
        Assert.False(section.HasCustomSuccess);
        host.Window.UpdateLayout();
        Assert.True(host.Window.GetVisualDescendants().OfType<Expander>().First(e => e.Name == "NotificationsSection").IsEffectivelyVisible);

        host.Picker.Sound = @"D:\S\done.wav";
        section.BrowseSuccessCommand.Execute(null);
        TestHost.RunUntil(() => section.HasCustomSuccess);
        section.PlayAfterEachFile = true;

        Assert.Equal(@"D:\S\done.wav", host.Settings.Current.Notifications.SuccessSound);
        Assert.True(host.Settings.Current.Notifications.PlayAfterEachFile);
        Assert.Equal(@"D:\S\done.wav", section.SuccessSoundText);

        section.TestSuccessCommand.Execute(null);
        section.TestErrorCommand.Execute(null);
        TestHost.RunUntil(() => host.Sounds.Played.Count == 2);
        Assert.Contains(new SoundRequest(SoundKind.Success, @"D:\S\done.wav"), host.Sounds.Played);
        Assert.Contains(new SoundRequest(SoundKind.Error, null), host.Sounds.Played);

        section.UseDefaultSuccessCommand.Execute(null);
        Assert.Null(host.Settings.Current.Notifications.SuccessSound);
        Assert.False(section.HasCustomSuccess);

        // Reset to defaults reads the section again
        section.PlayWhenQueueFinishes = false;
        host.ViewModel.Settings.AskResetCommand.Execute(null);
        host.ViewModel.Settings.ConfirmResetCommand.Execute(null);
        Assert.True(section.PlayWhenQueueFinishes);
        Assert.False(section.PlayAfterEachFile);
    }
}
