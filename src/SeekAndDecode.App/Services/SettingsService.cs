using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Settings;

namespace SeekAndDecode.App.Services;

/// <summary>
/// The current settings for the UI. Changes apply immediately in memory and are saved in the background, in order,
/// so the UI thread never waits for the disk (spec/70).
/// </summary>
public sealed class SettingsService
{
    private readonly SettingsStore _store;
    private readonly object _gate = new();
    private Task _saveChain = Task.CompletedTask;

    public SettingsService(SettingsStore store)
    {
        _store = store ?? throw new ArgumentNullException(nameof(store));
        LoadResult = new SettingsLoadResult(AppSettings.Defaults, SettingsSource.FirstRun, null);
    }

    public AppSettings Current { get; private set; } = AppSettings.Defaults;

    public SettingsLoadResult LoadResult { get; private set; }

    public bool IsReadOnly => _store.IsReadOnly;

    /// <summary>Raised after <see cref="ResetToDefaults"/> or <see cref="ReplaceAll"/> so pages can reload their values.</summary>
    public event EventHandler? Reset;

    /// <summary>Raised on the calling thread after any change of <see cref="Current"/> (update or reset).</summary>
    public event EventHandler? Changed;

    public SettingsLoadResult Load()
    {
        LoadResult = _store.Load();
        Current = LoadResult.Settings;
        return LoadResult;
    }

    public void Update(Func<AppSettings, AppSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        AppSettings snapshot;
        lock (_gate)
        {
            var updated = SettingsCodec.Normalize(change(Current));
            if (updated == Current)
            {
                return;
            }

            Current = updated;
            snapshot = updated;
        }

        QueueSave(snapshot);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public void ResetToDefaults()
    {
        lock (_gate)
        {
            Current = AppSettings.Defaults;
        }

        QueueSave(AppSettings.Defaults);
        Reset?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// Replaces every setting at once (File > Import settings and its Undo, spec/10) and raises <see cref="Reset"/> so pages reload their
    /// values, as after a reset.
    /// </summary>
    public void ReplaceAll(AppSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        var normalized = SettingsCodec.Normalize(settings);
        lock (_gate)
        {
            Current = normalized;
        }

        QueueSave(normalized);
        Reset?.Invoke(this, EventArgs.Empty);
        Changed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>Waits for pending saves (app exit, tests).</summary>
    public Task FlushAsync()
    {
        lock (_gate)
        {
            return _saveChain;
        }
    }

    private void QueueSave(AppSettings snapshot)
    {
        lock (_gate)
        {
            _saveChain = _saveChain.ContinueWith(_ => _store.Save(snapshot), CancellationToken.None,
                TaskContinuationOptions.None, TaskScheduler.Default);
        }
    }
}
