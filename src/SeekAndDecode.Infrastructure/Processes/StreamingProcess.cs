using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace SeekAndDecode.Infrastructure.Processes;

/// <summary>
/// A tool that keeps running while its output is read as it comes: binary stdout (raw frames) or stdout lines, stderr lines to a callback.
/// It joins the app's kill-on-close job (spec/70: no ffmpeg outlives the app) and Dispose ends the whole tree. Never throws for a tool failure:
/// <see cref="TryStart"/> gives null with the reason.
/// </summary>
public sealed partial class StreamingProcess : IDisposable
{
    private readonly Process _process;
    private readonly Task _stderr;

    /// <summary>
    /// The one wait on the process' exit, started with it. The Process object is disposed only after this completes (or after the drain
    /// limit): disposing it while another wait is pending would leave that wait without an answer.
    /// </summary>
    private readonly Task<int?> _exit;
    private int _disposed;

    private StreamingProcess(Process process, Action<string>? onErrorLine)
    {
        _process = process;
        _stderr = PumpLinesAsync(process.StandardError, onErrorLine);
        _exit = WatchExitAsync(process);
    }

    /// <summary>The raw standard output.</summary>
    public Stream Output => _process.StandardOutput.BaseStream;

    /// <summary>Completes when stderr has closed: the process is ending.</summary>
    public Task ErrorClosed => _stderr;

    public int Id { get; private set; }

    /// <summary>
    /// Freezes (true) or thaws (false) the process: the Render Queue pause (decision M5-9). Windows keeps a suspend count, so the caller pairs
    /// the calls. False when the process has ended or Windows refused.
    /// </summary>
    public bool SetSuspended(bool suspended)
    {
        try
        {
            if (_process.HasExited)
            {
                return false;
            }

            var handle = _process.SafeHandle;
            return (suspended ? NtSuspendProcess(handle) : NtResumeProcess(handle)) == 0;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            return false;
        }
    }

    /// <summary>Starts the tool with an argument array. <paramref name="onErrorLine"/> runs on a background thread for every stderr line.</summary>
    public static StreamingProcess? TryStart(string fileName, IReadOnlyList<string> arguments, Action<string>? onErrorLine, out string? error)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        var startInfo = new ProcessStartInfo(fileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(fileName) ?? string.Empty,
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        var process = new Process { StartInfo = startInfo };
        try
        {
            if (!process.Start())
            {
                process.Dispose();
                error = "The process did not start.";
                return null;
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            process.Dispose();
            error = BlockedStart.Describe(ex, fileName);
            return null;
        }

        ProcessRunner.ChildProcesses?.TryAdd(process);
        process.StandardInput.Close();
        error = null;
        return new StreamingProcess(process, onErrorLine) { Id = process.Id };
    }

    /// <summary>Reads stdout as text lines until it closes. Cancellation ends the process.</summary>
    public async IAsyncEnumerable<string> ReadLinesAsync([System.Runtime.CompilerServices.EnumeratorCancellation] CancellationToken cancellationToken)
    {
        using var stop = cancellationToken.Register(Dispose);
        var reader = _process.StandardOutput;
        while (true)
        {
            string? line;
            try
            {
                line = await reader.ReadLineAsync(cancellationToken).ConfigureAwait(false);
            }
            catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
            {
                line = null;
            }

            if (line is null)
            {
                break;
            }

            yield return line;
        }

        cancellationToken.ThrowIfCancellationRequested();
    }

    /// <summary>Fills the buffer from stdout; false when the output ended first. Cancellation ends the process.</summary>
    public async Task<bool> ReadExactlyAsync(Memory<byte> buffer, CancellationToken cancellationToken)
    {
        using var stop = cancellationToken.Register(Dispose);
        try
        {
            await Output.ReadExactlyAsync(buffer, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (EndOfStreamException)
        {
            return false;
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            cancellationToken.ThrowIfCancellationRequested();
            return false;
        }
    }

    /// <summary>The exit code once the process has ended within the wait, otherwise null.</summary>
    public async Task<int?> WaitForExitAsync(TimeSpan limit)
    {
        try
        {
            return await _exit.WaitAsync(limit).ConfigureAwait(false);
        }
        catch (TimeoutException)
        {
            return null;
        }
    }

    private static async Task<int?> WatchExitAsync(Process process)
    {
        try
        {
            await process.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
            return process.ExitCode;
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception)
        {
            return null;
        }
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref _disposed, 1) != 0)
        {
            return;
        }

        try
        {
            if (!_process.HasExited)
            {
                // Only the process: ffmpeg and ffprobe start no children here, and the app job ends any straggler. Listing the process tree
                // takes tens of ms, and this runs on the UI thread when a frame request is cancelled.
                _process.Kill();
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already exited.
        }

        // The pipes close with the process; disposing the object after a bounded wait frees its handles.
        _ = Task.Run(async () =>
        {
            await WaitForExitAsync(ProcessRunner.DrainTimeout).ConfigureAwait(false);
            _process.Dispose();
        });
    }

    private static async Task PumpLinesAsync(StreamReader reader, Action<string>? onLine)
    {
        try
        {
            string? line;
            while ((line = await reader.ReadLineAsync().ConfigureAwait(false)) is not null)
            {
                onLine?.Invoke(line);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // The process was ended: what was read is enough.
        }
    }

    [System.Runtime.InteropServices.LibraryImport("ntdll.dll")]
    private static partial int NtSuspendProcess(Microsoft.Win32.SafeHandles.SafeProcessHandle process);

    [System.Runtime.InteropServices.LibraryImport("ntdll.dll")]
    private static partial int NtResumeProcess(Microsoft.Win32.SafeHandles.SafeProcessHandle process);
}
