using System.Text;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.BugReports;

/// <summary>Saves bug reports as files and reads the end of the app log for them (spec/20 "Bug Report"). Nothing is sent anywhere.</summary>
public interface IBugReportStore
{
    string Folder { get; }

    /// <summary>Creates <see cref="Folder"/> when it does not exist yet (so it can be opened).</summary>
    void EnsureFolder();

    /// <summary>Writes the report into <see cref="Folder"/> (never overwriting: a number is added) and returns its full path.</summary>
    string Save(string fileName, string content);

    /// <summary>The last <paramref name="count"/> lines of the current log file (empty when there is none).</summary>
    IReadOnlyList<string> ReadLogTail(int count);
}

public sealed class BugReportStore(AppDataLocation location) : IBugReportStore
{
    private readonly AppDataLocation _location = location ?? throw new ArgumentNullException(nameof(location));

    public string Folder => _location.BugReportsFolder;

    public void EnsureFolder() => Directory.CreateDirectory(Folder);

    public string Save(string fileName, string content)
    {
        ArgumentNullException.ThrowIfNull(content);
        Directory.CreateDirectory(Folder);
        var name = Path.GetFileName(fileName ?? "");
        if (name.Length == 0)
        {
            name = "bug.md";
        }

        var path = Path.Combine(Folder, name);
        for (var i = 2; File.Exists(path); i++)
        {
            path = Path.Combine(Folder, $"{Path.GetFileNameWithoutExtension(name)}-{i}{Path.GetExtension(name)}");
        }

        using (var stream = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None))
        using (var writer = new StreamWriter(stream, new UTF8Encoding(false)))
        {
            writer.Write(content);
        }

        return path;
    }

    public IReadOnlyList<string> ReadLogTail(int count)
    {
        var path = Path.Combine(_location.LogsFolder, FileAppLog.BaseName + ".log");
        if (count <= 0 || !File.Exists(path))
        {
            return [];
        }

        // The log is open for writing by the app itself: share read/write
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream, Encoding.UTF8);
        var lines = new Queue<string>(count);
        while (reader.ReadLine() is { } line)
        {
            if (lines.Count == count)
            {
                lines.Dequeue();
            }

            lines.Enqueue(line);
        }

        return [.. lines];
    }
}
