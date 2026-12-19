namespace SeekAndDecode.Infrastructure.Logging;

public enum LogLevel
{
    Info,
    Warning,
    Error,
}

/// <summary>Application log (spec/70). Implementations never throw.</summary>
public interface IAppLog
{
    void Write(LogLevel level, string message, Exception? exception = null);
}

public static class AppLogExtensions
{
    public static void Info(this IAppLog log, string message) => log?.Write(LogLevel.Info, message);

    public static void Warn(this IAppLog log, string message, Exception? exception = null) => log?.Write(LogLevel.Warning, message, exception);

    public static void Error(this IAppLog log, string message, Exception? exception = null) => log?.Write(LogLevel.Error, message, exception);
}

/// <summary>
/// Lets the Log panel follow the log while it is open (spec/70 "Log panel"): <c>Follow</c> first passes the end of the current log file
/// (at most tailBytes), then the text of every new entry as it is written, in order. Dispose to stop. The callback
/// runs on the writing thread and must be quick (queue the text); it must not write to the log.
/// </summary>
public interface ILogFeed
{
    IDisposable Follow(int tailBytes, Action<string> onText);
}
