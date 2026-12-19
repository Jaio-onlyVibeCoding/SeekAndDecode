using SeekAndDecode.Core.Queue;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tests.Settings;

/// <summary>Completion sounds of the Render Queue (spec/60).</summary>
public class CompletionSoundsTests
{
    [Fact]
    public void By_default_the_end_of_the_queue_plays_success_or_error_and_nothing_after_each_file()
    {
        var settings = new NotificationSettings();

        Assert.Equal(new SoundRequest(SoundKind.Success, null), CompletionSounds.ForQueueEnd(QueueOutcome.Success, settings));
        Assert.Equal(new SoundRequest(SoundKind.Error, null), CompletionSounds.ForQueueEnd(QueueOutcome.Failed, settings));
        Assert.Null(CompletionSounds.ForJobEnd(JobStatus.Done, settings));
        Assert.Null(CompletionSounds.ForJobEnd(JobStatus.Failed, settings));
    }

    [Fact]
    public void A_run_the_user_only_cancelled_plays_nothing()
    {
        var settings = new NotificationSettings { PlayAfterEachFile = true };

        Assert.Null(CompletionSounds.ForQueueEnd(QueueOutcome.None, settings));
        Assert.Null(CompletionSounds.ForJobEnd(JobStatus.Cancelled, settings));
    }

    [Fact]
    public void Each_file_and_the_custom_files_follow_the_settings()
    {
        var settings = new NotificationSettings
        {
            PlayWhenQueueFinishes = false,
            PlayAfterEachFile = true,
            SuccessSound = @"D:\Sounds\done.wav",
            ErrorSound = @"D:\Sounds\oops.wav",
        };

        Assert.Null(CompletionSounds.ForQueueEnd(QueueOutcome.Success, settings));
        Assert.Equal(new SoundRequest(SoundKind.Success, @"D:\Sounds\done.wav"), CompletionSounds.ForJobEnd(JobStatus.Done, settings));
        Assert.Equal(new SoundRequest(SoundKind.Error, @"D:\Sounds\oops.wav"), CompletionSounds.ForJobEnd(JobStatus.Failed, settings));
        Assert.Equal(new SoundRequest(SoundKind.Error, @"D:\Sounds\oops.wav"), CompletionSounds.Test(SoundKind.Error, settings));
        Assert.Equal("Windows Proximity Notification.wav", CompletionSounds.DefaultFile(SoundKind.Success));
        Assert.Equal("Windows Critical Stop.wav", CompletionSounds.DefaultFile(SoundKind.Error));
    }

    [Fact]
    public void The_settings_are_saved_and_blank_paths_mean_the_default_sound()
    {
        var settings = new AppSettings { Notifications = new NotificationSettings { PlayAfterEachFile = true, SuccessSound = @"D:\a.wav", ErrorSound = "  " } };

        var decoded = SettingsCodec.Decode(SettingsCodec.Encode(settings)).Settings!;

        Assert.True(decoded.Notifications.PlayWhenQueueFinishes);
        Assert.True(decoded.Notifications.PlayAfterEachFile);
        Assert.Equal(@"D:\a.wav", decoded.Notifications.SuccessSound);
        Assert.Null(decoded.Notifications.ErrorSound);

        var old = SettingsCodec.Decode("""{"version": 1, "notifications": null}""").Settings!;
        Assert.True(old.Notifications.PlayWhenQueueFinishes);
    }
}
