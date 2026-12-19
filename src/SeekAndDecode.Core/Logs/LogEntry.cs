using System.Text.RegularExpressions;

namespace SeekAndDecode.Core.Logs;

public enum LogSeverity
{
    Info,
    Warning,
    Error,
}

/// <summary>What the Log panel shows (spec/70 "Log panel"): everything, warnings and errors, or errors only.</summary>
public enum LogLevelFilter
{
    All,
    WarningsAndErrors,
    Errors,
}

/// <summary>One entry of the app log: its time, level and message (the lines of an exception included).</summary>
public sealed record LogEntry(string Time, LogSeverity Severity, string Message)
{
    public string LevelText => Severity switch
    {
        LogSeverity.Warning => "WARN",
        LogSeverity.Error => "ERROR",
        _ => "INFO",
    };

    public bool IsWarning => Severity == LogSeverity.Warning;

    public bool IsError => Severity == LogSeverity.Error;

    /// <summary>True when the entry passes the level filter and contains every word of <paramref name="search"/> (case-insensitive).</summary>
    public bool Matches(LogLevelFilter level, IReadOnlyList<string> search)
    {
        ArgumentNullException.ThrowIfNull(search);
        var levelOk = level switch
        {
            LogLevelFilter.Errors => Severity == LogSeverity.Error,
            LogLevelFilter.WarningsAndErrors => Severity != LogSeverity.Info,
            _ => true,
        };
        return levelOk && search.All(w => Message.Contains(w, StringComparison.OrdinalIgnoreCase)
            || LevelText.Contains(w, StringComparison.OrdinalIgnoreCase)
            || Time.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>The words of a search box: split on spaces, empty when the box is empty.</summary>
    public static IReadOnlyList<string> SearchWords(string? text) =>
        (text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
}

/// <summary>
/// Reads the text of the log file (FileAppLog format): "2026-11-04 12:00:00.123 +01:00 [INFO ] 1234 message", followed by lines indented
/// with four spaces for the rest of a long message or an exception. Lines before the first entry (a tail read from the middle of the
/// file) are dropped.
/// </summary>
public static partial class LogParser
{
    [GeneratedRegex(@"^(\d{4}-\d{2}-\d{2} \d{2}:\d{2}:\d{2}\.\d{3}) [+-]\d{2}:\d{2} \[(INFO |WARN |ERROR)\] \d+ ?(.*)$", RegexOptions.CultureInvariant)]
    private static partial Regex Header();

    public static IReadOnlyList<LogEntry> Parse(string? text)
    {
        var entries = new List<LogEntry>();
        if (string.IsNullOrEmpty(text))
        {
            return entries;
        }

        string? time = null;
        var severity = LogSeverity.Info;
        var message = new System.Text.StringBuilder();
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var match = Header().Match(line);
            if (match.Success)
            {
                Flush();
                time = match.Groups[1].Value;
                severity = match.Groups[2].Value switch
                {
                    "WARN " => LogSeverity.Warning,
                    "ERROR" => LogSeverity.Error,
                    _ => LogSeverity.Info,
                };
                message.Clear().Append(match.Groups[3].Value);
            }
            else if (time is not null && line.Length > 0)
            {
                message.Append('\n').Append(line.StartsWith("    ", StringComparison.Ordinal) ? line[4..] : line);
            }
        }

        Flush();
        return entries;

        void Flush()
        {
            if (time is not null)
            {
                entries.Add(new LogEntry(time, severity, message.ToString()));
            }
        }
    }
}
