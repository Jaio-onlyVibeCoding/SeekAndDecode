using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Settings;

namespace SeekAndDecode.Integration.Tests;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly TempFolder _temp = new();
    private readonly AppDataLocation _location;
    private readonly MemoryLog _log = new();
    private readonly FailingFileSystem _fileSystem = new();

    public SettingsStoreTests() => _location = new AppDataLocation(_temp.Combine("data"));

    private SettingsStore NewStore() => new(_location, _fileSystem, _log);

    private static AppSettings Custom(double height) => AppSettings.Defaults with { Ui = new UiSettings { ConversionPanelHeight = height } };

    public void Dispose() => _temp.Dispose();

    [Fact]
    public void First_run_returns_defaults_without_warnings()
    {
        var result = NewStore().Load();

        Assert.Equal(SettingsSource.FirstRun, result.Source);
        Assert.Equal(AppSettings.Defaults, result.Settings);
        Assert.Empty(_log.Entries);
    }

    [Fact]
    public void Saved_settings_load_back_and_previous_file_becomes_bak()
    {
        var store = NewStore();
        Assert.True(store.Save(Custom(300)));
        Assert.True(store.Save(Custom(400)));

        var result = NewStore().Load();

        Assert.Equal(SettingsSource.Main, result.Source);
        Assert.Equal(400, result.Settings.Ui.ConversionPanelHeight);
        Assert.Equal(300, SettingsCodec.Decode(File.ReadAllText(_location.SettingsBackupFile)).Settings!.Ui.ConversionPanelHeight);
        Assert.False(File.Exists(_location.SettingsTempFile));
    }

    [Theory]
    [InlineData("")]
    [InlineData("{ \"version\": 1, \"ui\": ")]
    [InlineData("\0\0\0\0")]
    public void Corrupted_main_falls_back_to_bak_and_keeps_it(string garbage)
    {
        var store = NewStore();
        store.Save(Custom(300));
        store.Save(Custom(400)); // bak = 300
        File.WriteAllText(_location.SettingsFile, garbage);

        var result = NewStore().Load();

        Assert.Equal(SettingsSource.Backup, result.Source);
        Assert.Equal(300, result.Settings.Ui.ConversionPanelHeight);
        Assert.True(_log.Contains(LogLevel.Warning, "settings.json.bak"));
        Assert.Single(Directory.GetFiles(_location.Root, "settings.corrupt-*.json"));

        // Restored main is good again, and the next save must not overwrite the good .bak with the corrupted file.
        Assert.Equal(SettingsSource.Main, NewStore().Load().Source);
        NewStore().Save(Custom(500));
        Assert.Equal(300, SettingsCodec.Decode(File.ReadAllText(_location.SettingsBackupFile)).Settings!.Ui.ConversionPanelHeight);
    }

    [Fact]
    public void Corrupted_main_and_bak_fall_back_to_defaults()
    {
        Directory.CreateDirectory(_location.Root);
        File.WriteAllText(_location.SettingsFile, "garbage");
        File.WriteAllText(_location.SettingsBackupFile, "more garbage");

        var result = NewStore().Load();

        Assert.Equal(SettingsSource.DefaultsAfterError, result.Source);
        Assert.Equal(AppSettings.Defaults, result.Settings);
        Assert.NotNull(result.Message);
        Assert.True(_log.Contains(LogLevel.Warning, "Default settings are used"));
    }

    [Fact]
    public void Missing_main_with_good_bak_restores_bak()
    {
        var store = NewStore();
        store.Save(Custom(300));
        store.Save(Custom(400));
        File.Delete(_location.SettingsFile);

        var result = NewStore().Load();

        Assert.Equal(SettingsSource.Backup, result.Source);
        Assert.True(File.Exists(_location.SettingsFile));
    }

    [Fact]
    public void Newer_file_is_never_overwritten()
    {
        Directory.CreateDirectory(_location.Root);
        const string newer = "{\"version\": 99, \"somethingNew\": true}";
        File.WriteAllText(_location.SettingsFile, newer);
        var store = NewStore();

        var result = store.Load();
        var saved = store.Save(Custom(300));

        Assert.Equal(SettingsSource.DefaultsNewerFile, result.Source);
        Assert.True(store.IsReadOnly);
        Assert.False(saved);
        Assert.Equal(newer, File.ReadAllText(_location.SettingsFile));
    }

    [Fact]
    public void Failed_replace_keeps_the_old_file_and_reports_false()
    {
        var store = NewStore();
        store.Save(Custom(300));
        _fileSystem.OnReplace = _ => new IOException("disk on fire");

        var saved = store.Save(Custom(400));

        Assert.False(saved);
        Assert.Equal(300, NewStore().Load().Settings.Ui.ConversionPanelHeight);
        Assert.False(File.Exists(_location.SettingsTempFile));
        Assert.True(_log.Contains(LogLevel.Error, "Could not save settings"));
    }

    [Fact]
    public void Reset_to_defaults_saves_defaults_and_keeps_previous_as_bak()
    {
        var store = NewStore();
        store.Save(Custom(300));

        Assert.True(store.ResetToDefaults());

        Assert.Equal(AppSettings.Defaults, NewStore().Load().Settings);
        Assert.Equal(300, SettingsCodec.Decode(File.ReadAllText(_location.SettingsBackupFile)).Settings!.Ui.ConversionPanelHeight);
    }

    [Fact]
    public async Task Parallel_saves_from_two_instances_leave_a_valid_file()
    {
        var a = NewStore();
        var b = new SettingsStore(_location, new FailingFileSystem(), new MemoryLog());

        await Task.WhenAll(
            Task.Run(() => { for (var i = 0; i < 25; i++) { Assert.True(a.Save(Custom(200 + i))); } }, TestContext.Current.CancellationToken),
            Task.Run(() => { for (var i = 0; i < 25; i++) { Assert.True(b.Save(Custom(600 + i))); } }, TestContext.Current.CancellationToken));

        Assert.Equal(SettingsSource.Main, NewStore().Load().Source);
        Assert.Equal(SettingsDecodeStatus.Ok, SettingsCodec.Decode(File.ReadAllText(_location.SettingsBackupFile)).Status);
    }

    [Fact]
    public void Lock_timeout_gives_read_only_defaults_and_never_overwrites_the_good_file()
    {
        NewStore().Save(Custom(300));
        var good = File.ReadAllText(_location.SettingsFile);
        var store = new SettingsStore(_location, _fileSystem, _log, lockTimeout: TimeSpan.FromMilliseconds(200));

        // Another "instance" holds the settings lock on another thread for the whole load.
        using var held = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        var holder = new Thread(() =>
        {
            using var mutex = new Mutex(initiallyOwned: false, store.MutexName);
            mutex.WaitOne();
            held.Set();
            release.Wait();
            mutex.ReleaseMutex();
        });
        holder.Start();
        held.Wait(TestContext.Current.CancellationToken);

        var result = store.Load();
        release.Set();
        holder.Join();
        var saved = store.Save(Custom(999));

        Assert.Equal(SettingsSource.DefaultsUnavailable, result.Source);
        Assert.True(store.IsReadOnly);
        Assert.False(saved);
        Assert.Equal(good, File.ReadAllText(_location.SettingsFile));
    }

    [Fact]
    public void Locked_but_valid_file_is_not_treated_as_corrupt()
    {
        var store = NewStore();
        store.Save(Custom(300));
        store.Save(Custom(400));
        var good = File.ReadAllText(_location.SettingsFile);

        SettingsLoadResult result;
        bool saved;
        using (new FileStream(_location.SettingsFile, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            var locked = NewStore();
            result = locked.Load();
            saved = locked.Save(Custom(999));
        }

        Assert.Equal(SettingsSource.DefaultsUnavailable, result.Source);
        Assert.False(saved);
        Assert.Empty(Directory.GetFiles(_location.Root, "settings.corrupt-*.json"));
        Assert.Equal(good, File.ReadAllText(_location.SettingsFile));
        Assert.Equal(400, NewStore().Load().Settings.Ui.ConversionPanelHeight);
    }

    [Fact]
    public void Each_corrupted_file_is_kept_with_its_own_name()
    {
        var store = NewStore();
        store.Save(Custom(300));
        store.Save(Custom(400));

        File.WriteAllText(_location.SettingsFile, "first garbage");
        NewStore().Load();
        Thread.Sleep(20);
        File.WriteAllText(_location.SettingsFile, "second garbage");
        NewStore().Load();

        Assert.Equal(2, Directory.GetFiles(_location.Root, "settings.corrupt-*.json").Length);
    }
}
