using System.Collections.Concurrent;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Integration.Tests;

internal sealed class MemoryLog : IAppLog
{
    public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

    public void Write(LogLevel level, string message, Exception? exception = null) => Entries.Enqueue((level, message, exception));

    public bool Contains(LogLevel level, string text) =>
        Entries.Any(e => e.Level == level && e.Message.Contains(text, StringComparison.OrdinalIgnoreCase));
}

internal sealed class FixedClock(DateTimeOffset now) : IClock
{
    public DateTimeOffset Now { get; set; } = now;
}

/// <summary>Real file system with an injectable failure for one operation.</summary>
internal sealed class FailingFileSystem : IFileSystem
{
    private readonly PhysicalFileSystem _inner = new();

    public Func<string, Exception?> OnReplace { get; set; } = _ => null;

    public Func<string, Exception?> OnCreate { get; set; } = _ => null;

    public bool FileExists(string path) => _inner.FileExists(path);

    /// <summary>Runs before DirectoryExists, e.g. to make a folder answer slowly like a share that is off.</summary>
    public Action<string> BeforeDirectoryExists { get; set; } = _ => { };

    public Func<string, Exception?> OnMove { get; set; } = _ => null;

    public bool DirectoryExists(string path)
    {
        BeforeDirectoryExists(path);
        return _inner.DirectoryExists(path);
    }

    public long GetFileSize(string path) => SizeOverride(path) ?? _inner.GetFileSize(path);

    public DateTime GetLastWriteTimeUtc(string path) => _inner.GetLastWriteTimeUtc(path);

    public void SetLastWriteTimeUtc(string path, DateTime lastWriteUtc)
    {
        if (OnSetDate(path) is { } ex)
        {
            throw ex;
        }

        _inner.SetLastWriteTimeUtc(path, lastWriteUtc);
    }

    public string ReadAllText(string path) => _inner.ReadAllText(path);

    public void WriteAllTextDurable(string path, string contents) => _inner.WriteAllTextDurable(path, contents);

    public Stream OpenRead(string path) => _inner.OpenRead(path);

    public Stream Create(string path) => OnCreate(path) is { } ex ? throw ex : _inner.Create(path);

    public void CreateDirectory(string path) => _inner.CreateDirectory(path);

    public void MoveFile(string source, string destination, bool overwrite)
    {
        if (OnMove(destination) is { } ex)
        {
            throw ex;
        }

        _inner.MoveFile(source, destination, overwrite);
    }

    public void ReplaceFile(string source, string destination, string backup)
    {
        if (OnReplace(destination) is { } ex)
        {
            throw ex;
        }

        _inner.ReplaceFile(source, destination, backup);
    }

    public Func<string, Exception?> OnDelete { get; set; } = _ => null;

    public Func<string, Exception?> OnSetDate { get; set; } = _ => null;

    public Func<string, long?> SizeOverride { get; set; } = _ => null;

    public void DeleteFile(string path)
    {
        if (OnDelete(path) is { } ex)
        {
            throw ex;
        }

        _inner.DeleteFile(path);
    }

    public bool IsSameFile(string a, string b) => _inner.IsSameFile(a, b);

    public void MoveDirectory(string source, string destination) => _inner.MoveDirectory(source, destination);

    public void DeleteDirectory(string path) => _inner.DeleteDirectory(path);

    public IEnumerable<string> EnumerateDirectories(string path) => _inner.EnumerateDirectories(path);
}
