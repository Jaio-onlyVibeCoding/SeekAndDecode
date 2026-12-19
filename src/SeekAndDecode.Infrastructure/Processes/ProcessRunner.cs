using System.ComponentModel;
using System.Diagnostics;
using System.Text;

namespace SeekAndDecode.Infrastructure.Processes;

/// <summary>
/// spec/70: stdout and stderr are read continuously (no pipe deadlock), a timeout applies, and on timeout or cancel
/// the whole process tree is killed (no orphan ffmpeg).
/// </summary>
public sealed class ProcessRunner : IProcessRunner
{
    /// <summary>Upper bound for waiting on exit after a kill and for draining the output pipes.</summary>
    public static readonly TimeSpan DrainTimeout = TimeSpan.FromSeconds(10);

    /// <summary>
    /// A process killed during a long read from a slow share dies only when the read ends, over a minute on a real one.
    /// It already counts as exited by then (its exit code is set), so only its pipes closing tell that it is gone.
    /// Waiting for them keeps its analysis slot taken: otherwise the next files start, compete for the same slow link and time out too.
    /// </summary>
    public static readonly TimeSpan TimedOutExitTimeout = TimeSpan.FromMinutes(3);

    public async Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var startInfo = new ProcessStartInfo(request.FileName)
        {
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            RedirectStandardInput = true,
            UseShellExecute = false,
            CreateNoWindow = true,
            StandardOutputEncoding = Encoding.UTF8,
            StandardErrorEncoding = Encoding.UTF8,
            WorkingDirectory = Path.GetDirectoryName(request.FileName) ?? string.Empty,
        };
        foreach (var argument in request.Arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        using var process = new Process { StartInfo = startInfo };
        var stdout = new BoundedText(request.MaxCapturedChars);
        var stderr = new BoundedText(request.MaxCapturedChars);
        try
        {
            if (!process.Start())
            {
                return new ProcessResult(-1, string.Empty, string.Empty, false, "The process did not start.");
            }
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException or IOException or UnauthorizedAccessException)
        {
            return new ProcessResult(-1, string.Empty, string.Empty, false, BlockedStart.Describe(ex, request.FileName));
        }

        ChildProcesses?.TryAdd(process);
        request.OnStarted?.Invoke(process.Id);
        process.StandardInput.Close();
        var readOut = PumpAsync(process.StandardOutput, stdout);
        var readErr = PumpAsync(process.StandardError, stderr);

        using var timeout = new CancellationTokenSource(request.Timeout);
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, timeout.Token);
        var timedOut = false;
        try
        {
            await process.WaitForExitAsync(linked.Token).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            timedOut = timeout.IsCancellationRequested && !cancellationToken.IsCancellationRequested;
            KillTree(process);
            if (!await WaitBoundedAsync(process.WaitForExitAsync(CancellationToken.None), DrainTimeout, CancellationToken.None).ConfigureAwait(false))
            {
                cancellationToken.ThrowIfCancellationRequested();
                return new ProcessResult(-1, stdout.ToString(), stderr.ToString(), timedOut, "The process could not be stopped.");
            }
        }

        // A surviving grandchild can keep the pipes open after the process exited: never wait for it forever.
        await WaitBoundedAsync(Task.WhenAll(readOut, readErr), timedOut ? TimedOutExitTimeout : DrainTimeout, timedOut ? cancellationToken : CancellationToken.None).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        return new ProcessResult(process.ExitCode, stdout.ToString(), stderr.ToString(), timedOut, null);
    }

    private static async Task<bool> WaitBoundedAsync(Task task, TimeSpan limit, CancellationToken cancellationToken)
    {
        try
        {
            await task.WaitAsync(limit, cancellationToken).ConfigureAwait(false);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    /// <summary>Lives as long as the app: Windows ends whatever is still running in it when the app ends, however it ends.</summary>
    internal static readonly KillOnCloseJob? ChildProcesses = KillOnCloseJob.TryCreate();

    private static void KillTree(Process process)
    {
        try
        {
            process.Kill(entireProcessTree: true);
        }
        catch (Exception ex) when (ex is InvalidOperationException or Win32Exception or NotSupportedException)
        {
            // Already exited.
        }
    }

    private static async Task PumpAsync(StreamReader reader, BoundedText target)
    {
        var buffer = new char[4096];
        try
        {
            int read;
            while ((read = await reader.ReadAsync(buffer).ConfigureAwait(false)) > 0)
            {
                target.Append(buffer.AsSpan(0, read));
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException or InvalidOperationException)
        {
            // Pipe closed or the process object disposed after a bounded wait: the captured text so far is kept.
        }
    }

    /// <summary>Keeps the last <c>max</c> characters.</summary>
    private sealed class BoundedText(int max)
    {
        private readonly StringBuilder _text = new();

        public void Append(ReadOnlySpan<char> chunk)
        {
            lock (_text)
            {
                _text.Append(chunk);
                if (_text.Length > max)
                {
                    _text.Remove(0, _text.Length - max);
                }
            }
        }

        public override string ToString()
        {
            lock (_text)
            {
                return _text.ToString();
            }
        }
    }
}
