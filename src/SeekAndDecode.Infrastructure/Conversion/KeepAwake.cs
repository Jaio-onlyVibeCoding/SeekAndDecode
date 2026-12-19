using System.Runtime.InteropServices;

namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>Keeps Windows from sleeping while jobs run (spec/70), behind an interface so tests do not touch the power settings.</summary>
public interface IKeepAwake
{
    void SetActive(bool active);
}

/// <summary>
/// Calls SetThreadExecutionState(ES_SYSTEM_REQUIRED) every 30 s while active: each call resets the sleep timer from any thread, so
/// nothing depends on the thread that started the queue; stopping the calls lets Windows sleep again as usual. The display may still turn off.
/// </summary>
public sealed partial class WindowsKeepAwake : IKeepAwake, IDisposable
{
    private const uint SystemRequired = 0x00000001;
    private static readonly TimeSpan Interval = TimeSpan.FromSeconds(30);

    private readonly Lock _gate = new();
    private Timer? _timer;

    public void SetActive(bool active)
    {
        lock (_gate)
        {
            if (active && _timer is null)
            {
                _timer = new Timer(_ => _ = SetThreadExecutionState(SystemRequired), null, TimeSpan.Zero, Interval);
            }
            else if (!active && _timer is not null)
            {
                _timer.Dispose();
                _timer = null;
            }
        }
    }

    public void Dispose() => SetActive(false);

    [LibraryImport("kernel32.dll")]
    private static partial uint SetThreadExecutionState(uint flags);
}
