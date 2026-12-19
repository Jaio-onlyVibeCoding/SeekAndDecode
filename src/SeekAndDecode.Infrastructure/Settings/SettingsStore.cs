using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Settings;

public enum SettingsSource
{
    /// <summary>Loaded from settings.json.</summary>
    Main,

    /// <summary>settings.json was corrupted; loaded from settings.json.bak.</summary>
    Backup,

    /// <summary>No settings yet (first run).</summary>
    FirstRun,

    /// <summary>Both files corrupted: defaults.</summary>
    DefaultsAfterError,

    /// <summary>settings.json comes from a newer app version: defaults, and the file is never overwritten.</summary>
    DefaultsNewerFile,

    /// <summary>The settings could not be read now (locked by another program or instance): defaults for this session, files left untouched.</summary>
    DefaultsUnavailable,
}

public sealed record SettingsLoadResult(AppSettings Settings, SettingsSource Source, string? Message);

/// <summary>
/// Loads and saves settings.json (spec/10, spec/70): atomic writes (temp file + replace), the previous good file kept as .bak,
/// fall back to .bak and then to defaults. Writes from several app instances are serialised with a named mutex.
/// The last good settings are never overwritten by defaults: whenever the files cannot be read (lock timeout, file locked,
/// newer version) the store becomes read-only for the session. Never throws.
/// </summary>
public sealed class SettingsStore
{
    private const int ReadAttempts = 3;

    private readonly AppDataLocation _location;
    private readonly IFileSystem _fileSystem;
    private readonly IAppLog _log;
    private readonly TimeSpan _lockTimeout;
    private readonly object _gate = new();

    public SettingsStore(AppDataLocation location, IFileSystem fileSystem, IAppLog log, TimeSpan? lockTimeout = null)
    {
        _location = location ?? throw new ArgumentNullException(nameof(location));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _lockTimeout = lockTimeout ?? TimeSpan.FromSeconds(3);
        var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(location.SettingsFile.ToUpperInvariant())))[..16];
        MutexName = $@"Local\SeekAndDecode.Settings.{hash}";
    }

    /// <summary>Named mutex shared by every instance using the same settings file.</summary>
    public string MutexName { get; }

    /// <summary>True when saving is disabled for this session (see <see cref="SettingsSource"/>).</summary>
    public bool IsReadOnly { get; private set; }

    public SettingsLoadResult Load()
    {
        lock (_gate)
        {
            if (TryWithMutex(LoadCore, out var result))
            {
                return result;
            }

            IsReadOnly = true;
            const string message = "The settings are locked by another instance of the app. Default settings are used for this session and nothing is saved.";
            _log.Warn(message);
            return new SettingsLoadResult(AppSettings.Defaults, SettingsSource.DefaultsUnavailable, message);
        }
    }

    /// <summary>Saves atomically. Returns false (and logs) on failure or when read-only.</summary>
    public bool Save(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        lock (_gate)
        {
            if (IsReadOnly)
            {
                _log.Warn("Settings not saved: the settings file could not be used safely at startup (see the earlier warning).");
                return false;
            }

            return TryWithMutex(() => SaveCore(settings), out var saved) && saved;
        }
    }

    public bool ResetToDefaults()
    {
        _log.Info("Settings reset to defaults.");
        return Save(AppSettings.Defaults);
    }

    private SettingsLoadResult LoadCore()
    {
        IsReadOnly = false;
        var mainExists = SafeExists(_location.SettingsFile);
        var backupExists = SafeExists(_location.SettingsBackupFile);
        if (!mainExists && !backupExists)
        {
            return new SettingsLoadResult(AppSettings.Defaults, SettingsSource.FirstRun, null);
        }

        var main = mainExists ? Read(_location.SettingsFile) : null;
        if (main?.Decoded.Status == SettingsDecodeStatus.Ok)
        {
            return new SettingsLoadResult(main.Decoded.Settings!, SettingsSource.Main, null);
        }

        if (main?.Decoded.Status == SettingsDecodeStatus.TooNew)
        {
            return ReadOnlyDefaults(SettingsSource.DefaultsNewerFile, $"{main.Decoded.Error} Default settings are used for this session and the file is left untouched.");
        }

        if (main?.Unreadable == true)
        {
            // Locked or access denied, not necessarily damaged: never move it aside or replace it.
            return ReadOnlyDefaults(SettingsSource.DefaultsUnavailable,
                $"settings.json could not be read ({main.Decoded.Error}). Default settings are used for this session and nothing is saved.");
        }

        var mainProblem = mainExists ? main!.Decoded.Error : "settings.json is missing.";
        var backup = backupExists ? Read(_location.SettingsBackupFile) : null;
        if (backup?.Decoded.Status == SettingsDecodeStatus.Ok)
        {
            if (mainExists)
            {
                Quarantine();
            }

            var message = $"settings.json could not be used ({mainProblem}). The last good copy (settings.json.bak) was restored.";
            _log.Warn(message);
            SaveCore(backup.Decoded.Settings!, keepBackup: false);
            return new SettingsLoadResult(backup.Decoded.Settings!, SettingsSource.Backup, message);
        }

        if (backup?.Unreadable == true || backup?.Decoded.Status == SettingsDecodeStatus.TooNew)
        {
            return ReadOnlyDefaults(SettingsSource.DefaultsUnavailable,
                $"settings.json could not be used ({mainProblem}) and the backup could not be read ({backup.Decoded.Error}). Default settings are used for this session and nothing is saved.");
        }

        if (mainExists)
        {
            Quarantine();
        }

        var failure = $"settings.json could not be used ({mainProblem}) and no good backup exists ({backup?.Decoded.Error ?? "settings.json.bak is missing."}). Default settings are used.";
        _log.Warn(failure);
        return new SettingsLoadResult(AppSettings.Defaults, SettingsSource.DefaultsAfterError, failure);
    }

    private SettingsLoadResult ReadOnlyDefaults(SettingsSource source, string message)
    {
        IsReadOnly = true;
        _log.Warn(message);
        return new SettingsLoadResult(AppSettings.Defaults, source, message);
    }

    private bool SaveCore(AppSettings settings, bool keepBackup = true)
    {
        try
        {
            _fileSystem.CreateDirectory(_location.Root);
            _fileSystem.WriteAllTextDurable(_location.SettingsTempFile, SettingsCodec.Encode(settings));
            if (keepBackup && _fileSystem.FileExists(_location.SettingsFile))
            {
                _fileSystem.ReplaceFile(_location.SettingsTempFile, _location.SettingsFile, _location.SettingsBackupFile);
            }
            else
            {
                _fileSystem.MoveFile(_location.SettingsTempFile, _location.SettingsFile, overwrite: true);
            }

            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            _log.Error($"Could not save settings to {_location.SettingsFile}.", ex);
            TryDelete(_location.SettingsTempFile);
            return false;
        }
    }

    /// <summary>Reads and decodes; I/O errors (e.g. a sharing violation from antivirus software) are retried briefly and reported as unreadable, not corrupt.</summary>
    private ReadOutcome Read(string path)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return new ReadOutcome(SettingsCodec.Decode(_fileSystem.ReadAllText(path)), Unreadable: false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                if (attempt >= ReadAttempts || ex is FileNotFoundException or DirectoryNotFoundException)
                {
                    return new ReadOutcome(SettingsDecodeResult.Corrupt($"cannot read {Path.GetFileName(path)}: {ex.Message}"), Unreadable: true);
                }

                Thread.Sleep(150 * attempt);
            }
        }
    }

    /// <summary>Moves a corrupted settings.json aside (timestamped, kept for diagnosis) so the next save cannot turn it into the .bak.</summary>
    private void Quarantine()
    {
        var target = Path.Combine(_location.Root,
            $"settings.corrupt-{DateTime.Now.ToString("yyyyMMdd-HHmmss-fff", CultureInfo.InvariantCulture)}.json");
        try
        {
            _fileSystem.MoveFile(_location.SettingsFile, target, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("Could not move the corrupted settings file aside.", ex);
        }
    }

    private bool SafeExists(string path)
    {
        try
        {
            return _fileSystem.FileExists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            if (_fileSystem.FileExists(path))
            {
                _fileSystem.DeleteFile(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Could not delete {path}.", ex);
        }
    }

    private bool TryWithMutex<T>(Func<T> action, out T result)
    {
        result = default!;
        Mutex mutex;
        try
        {
            mutex = new Mutex(initiallyOwned: false, MutexName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            _log.Warn("Could not open the settings lock.", ex);
            return false;
        }

        using (mutex)
        {
            var owned = false;
            try
            {
                try
                {
                    owned = mutex.WaitOne(_lockTimeout);
                }
                catch (AbandonedMutexException)
                {
                    owned = true;
                }

                if (!owned)
                {
                    _log.Warn("Timed out waiting for the settings lock held by another instance.");
                    return false;
                }

                result = action();
                return true;
            }
            finally
            {
                if (owned)
                {
                    mutex.ReleaseMutex();
                }
            }
        }
    }

    private sealed record ReadOutcome(SettingsDecodeResult Decoded, bool Unreadable);
}
