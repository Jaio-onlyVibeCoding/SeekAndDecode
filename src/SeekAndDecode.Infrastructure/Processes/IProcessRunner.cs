namespace SeekAndDecode.Infrastructure.Processes;

public sealed record ProcessRequest(string FileName, IReadOnlyList<string> Arguments, TimeSpan Timeout)
{
    /// <summary>Keep at most this many characters of each stream (the last ones are kept for stderr; spec/70 "cap log buffers").</summary>
    public int MaxCapturedChars { get; init; } = 1_000_000;

    /// <summary>Called with the process id right after start (logging, tests).</summary>
    public Action<int>? OnStarted { get; init; }
}

public sealed record ProcessResult(int ExitCode, string StandardOutput, string StandardError, bool TimedOut, string? StartError)
{
    public bool Succeeded => StartError is null && !TimedOut && ExitCode == 0;
}

/// <summary>Runs an external tool with an argument array (never a shell string). Never throws for tool failures.</summary>
public interface IProcessRunner
{
    Task<ProcessResult> RunAsync(ProcessRequest request, CancellationToken cancellationToken);
}
