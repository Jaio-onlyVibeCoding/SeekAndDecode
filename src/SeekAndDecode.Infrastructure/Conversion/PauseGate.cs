namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>
/// Pause of the Render Queue (decision M5-9): a running job registers what freezes and thaws its work (ffmpeg suspended and resumed);
/// a job registered while paused is frozen at once. Listeners run under the lock, so a freeze and a thaw never cross.
/// </summary>
public sealed class PauseGate
{
    private readonly Lock _gate = new();
    private readonly List<Action<bool>> _listeners = [];
    private bool _paused;

    public bool IsPaused
    {
        get
        {
            lock (_gate)
            {
                return _paused;
            }
        }
    }

    public void Set(bool paused)
    {
        lock (_gate)
        {
            if (_paused == paused)
            {
                return;
            }

            _paused = paused;
            foreach (var listener in _listeners)
            {
                Notify(listener, paused);
            }
        }
    }

    /// <summary>Calls <paramref name="onChange"/> with true to freeze and false to thaw; dispose the result when the work has ended.</summary>
    public IDisposable Register(Action<bool> onChange)
    {
        ArgumentNullException.ThrowIfNull(onChange);
        lock (_gate)
        {
            _listeners.Add(onChange);
            if (_paused)
            {
                Notify(onChange, true);
            }
        }

        return new Registration(this, onChange);
    }

    private static void Notify(Action<bool> listener, bool paused)
    {
        try
        {
            listener(paused);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ObjectDisposedException)
        {
            // The process has just ended: nothing to freeze any more.
        }
    }

    private sealed class Registration(PauseGate owner, Action<bool> listener) : IDisposable
    {
        public void Dispose()
        {
            lock (owner._gate)
            {
                owner._listeners.Remove(listener);
            }
        }
    }
}
