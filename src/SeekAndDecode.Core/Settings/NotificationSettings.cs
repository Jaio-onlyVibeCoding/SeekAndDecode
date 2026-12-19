using SeekAndDecode.Core.Queue;

namespace SeekAndDecode.Core.Settings;

/// <summary>Settings > Notifications (spec/60 "Completion sound").</summary>
public sealed record NotificationSettings
{
    /// <summary>A sound when the whole Render Queue has finished (default on).</summary>
    public bool PlayWhenQueueFinishes { get; init; } = true;

    /// <summary>A sound after each job as well (default off).</summary>
    public bool PlayAfterEachFile { get; init; }

    /// <summary>A sound when new files arrive in watched folders (decisions R1-7, R2-6; off by default).</summary>
    public bool PlayForWatchedNewFiles { get; init; }

    /// <summary>The user's own WAV for success; null = the Windows sound.</summary>
    public string? SuccessSound { get; init; }

    /// <summary>The user's own WAV when a job failed; null = the Windows sound.</summary>
    public string? ErrorSound { get; init; }

    /// <summary>The user's own WAV for new files in watched folders; null = the Windows sound (decision R2-6).</summary>
    public string? WatchSound { get; init; }

    /// <summary>Blank custom paths mean the default sound.</summary>
    public NotificationSettings Normalized() => this with
    {
        SuccessSound = string.IsNullOrWhiteSpace(SuccessSound) ? null : SuccessSound.Trim(),
        ErrorSound = string.IsNullOrWhiteSpace(ErrorSound) ? null : ErrorSound.Trim(),
        WatchSound = string.IsNullOrWhiteSpace(WatchSound) ? null : WatchSound.Trim(),
    };
}

public enum SoundKind
{
    Success,
    Error,

    /// <summary>New files in a watched folder.</summary>
    WatchNewFiles,
}

/// <summary>A sound to play: the user's file when set (missing or unreadable at playback: the default one), else the Windows sound.</summary>
public readonly record struct SoundRequest(SoundKind Kind, string? CustomPath);

/// <summary>Which sound a run of the Render Queue plays (spec/60): pure, the player only plays it.</summary>
public static class CompletionSounds
{
    /// <summary>Windows sounds in %WINDIR%\Media used by default (user 2026-11-05 for success).</summary>
    public const string DefaultSuccessFile = "Windows Proximity Notification.wav";

    public const string DefaultErrorFile = "Windows Critical Stop.wav";

    /// <summary>New files in watched folders (user 2026-11-15, decision R2-1).</summary>
    public const string DefaultWatchFile = "Windows Foreground.wav";

    public static string DefaultFile(SoundKind kind) => kind switch
    {
        SoundKind.Error => DefaultErrorFile,
        SoundKind.WatchNewFiles => DefaultWatchFile,
        _ => DefaultSuccessFile,
    };

    /// <summary>The queue has nothing left to do. A run where the user only cancelled plays nothing; a failed job gives the error sound.</summary>
    public static SoundRequest? ForQueueEnd(QueueOutcome outcome, NotificationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return !settings.PlayWhenQueueFinishes ? null : For(outcome, settings);
    }

    /// <summary>One job ended ("Play sound after each file"). A cancelled job plays nothing.</summary>
    public static SoundRequest? ForJobEnd(JobStatus status, NotificationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (!settings.PlayAfterEachFile)
        {
            return null;
        }

        return status switch
        {
            JobStatus.Done => For(QueueOutcome.Success, settings),
            JobStatus.Failed => For(QueueOutcome.Failed, settings),
            _ => null,
        };
    }

    /// <summary>New files arrived in a watched folder (decisions R1-7, R2-6): its own sound, only when the user turned it on.</summary>
    public static SoundRequest? ForWatchedNewFiles(NotificationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.PlayForWatchedNewFiles ? new SoundRequest(SoundKind.WatchNewFiles, settings.WatchSound) : null;
    }

    /// <summary>The Test button of a sound.</summary>
    public static SoundRequest Test(SoundKind kind, NotificationSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return new SoundRequest(kind, kind switch
        {
            SoundKind.Error => settings.ErrorSound,
            SoundKind.WatchNewFiles => settings.WatchSound,
            _ => settings.SuccessSound,
        });
    }

    private static SoundRequest? For(QueueOutcome outcome, NotificationSettings settings) => outcome switch
    {
        QueueOutcome.Success => new SoundRequest(SoundKind.Success, settings.SuccessSound),
        QueueOutcome.Failed => new SoundRequest(SoundKind.Error, settings.ErrorSound),
        _ => null,
    };
}
