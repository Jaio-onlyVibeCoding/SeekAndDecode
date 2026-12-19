using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Sound;

namespace SeekAndDecode.App.ViewModels;

/// <summary>Settings > Notifications (spec/60 "Completion sound"): saved at every change, like the other sections.</summary>
public sealed partial class NotificationsViewModel : ObservableObject
{
    private readonly SettingsService _settings;
    private readonly IImportPicker _picker;
    private readonly ISoundPlayer? _player;
    private readonly IAppLog? _log;
    private bool _loading;

    public NotificationsViewModel(SettingsService settings, IImportPicker picker, ISoundPlayer? player, IAppLog? log)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _picker = picker ?? throw new ArgumentNullException(nameof(picker));
        _log = log;
        _player = player;
        Load();
    }

    [ObservableProperty]
    public partial bool PlayWhenQueueFinishes { get; set; }

    [ObservableProperty]
    public partial bool PlayAfterEachFile { get; set; }

    /// <summary>The New files sound when new files arrive in a watched folder (spec/30); off by default.</summary>
    [ObservableProperty]
    public partial bool PlayForWatchedNewFiles { get; set; }

    [ObservableProperty]
    public partial string SuccessSoundText { get; private set; } = "";

    [ObservableProperty]
    public partial string ErrorSoundText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasCustomSuccess { get; private set; }

    [ObservableProperty]
    public partial bool HasCustomError { get; private set; }

    /// <summary>New files in watched folders (decision R2-6): the Windows Foreground sound or the user's WAV.</summary>
    [ObservableProperty]
    public partial string WatchSoundText { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasCustomWatch { get; private set; }

    public bool CanTest => _player is not null;

    public const string DefaultTip = "The Windows sound is used when no file is chosen, or when the chosen file is missing or cannot be played.";

    /// <summary>Reads the saved values (at start and after Reset to defaults).</summary>
    public void Load()
    {
        _loading = true;
        try
        {
            var n = _settings.Current.Notifications;
            PlayWhenQueueFinishes = n.PlayWhenQueueFinishes;
            PlayAfterEachFile = n.PlayAfterEachFile;
            PlayForWatchedNewFiles = n.PlayForWatchedNewFiles;
            RefreshSounds(n);
        }
        finally
        {
            _loading = false;
        }
    }

    partial void OnPlayWhenQueueFinishesChanged(bool value) => Save(n => n with { PlayWhenQueueFinishes = value });

    partial void OnPlayAfterEachFileChanged(bool value) => Save(n => n with { PlayAfterEachFile = value });

    partial void OnPlayForWatchedNewFilesChanged(bool value) => Save(n => n with { PlayForWatchedNewFiles = value });

    [RelayCommand]
    private Task BrowseSuccessAsync() => BrowseAsync(SoundKind.Success);

    [RelayCommand]
    private Task BrowseErrorAsync() => BrowseAsync(SoundKind.Error);

    [RelayCommand]
    private void UseDefaultSuccess() => Save(n => n with { SuccessSound = null });

    [RelayCommand]
    private void UseDefaultError() => Save(n => n with { ErrorSound = null });

    [RelayCommand]
    private Task BrowseWatchAsync() => BrowseAsync(SoundKind.WatchNewFiles);

    [RelayCommand]
    private void UseDefaultWatch() => Save(n => n with { WatchSound = null });

    [RelayCommand]
    private void TestWatch() => Test(SoundKind.WatchNewFiles);

    [RelayCommand]
    private void TestSuccess() => Test(SoundKind.Success);

    [RelayCommand]
    private void TestError() => Test(SoundKind.Error);

    private async Task BrowseAsync(SoundKind kind)
    {
        try
        {
            var path = await _picker.PickSoundAsync();
            if (!string.IsNullOrWhiteSpace(path))
            {
                Save(n => kind switch
                {
                    SoundKind.Error => n with { ErrorSound = path },
                    SoundKind.WatchNewFiles => n with { WatchSound = path },
                    _ => n with { SuccessSound = path },
                });
            }
        }
        catch (Exception ex)
        {
            _log?.Warn("The sound file dialog failed", ex);
        }
    }

    private void Test(SoundKind kind)
    {
        if (_player is { } player)
        {
            var request = CompletionSounds.Test(kind, _settings.Current.Notifications);
            _ = Task.Run(() => player.Play(request));
        }
    }

    private void Save(Func<NotificationSettings, NotificationSettings> change)
    {
        if (_loading)
        {
            return;
        }

        _settings.Update(s => s with { Notifications = change(s.Notifications).Normalized() });
        RefreshSounds(_settings.Current.Notifications);
    }

    private void RefreshSounds(NotificationSettings n)
    {
        SuccessSoundText = n.SuccessSound ?? "Windows sound (" + Path.GetFileNameWithoutExtension(CompletionSounds.DefaultSuccessFile) + ")";
        ErrorSoundText = n.ErrorSound ?? "Windows sound (" + Path.GetFileNameWithoutExtension(CompletionSounds.DefaultErrorFile) + ")";
        HasCustomSuccess = n.SuccessSound is not null;
        HasCustomError = n.ErrorSound is not null;
        WatchSoundText = n.WatchSound ?? "Windows sound (" + Path.GetFileNameWithoutExtension(CompletionSounds.DefaultWatchFile) + ")";
        HasCustomWatch = n.WatchSound is not null;
    }
}
