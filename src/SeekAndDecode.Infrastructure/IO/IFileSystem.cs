namespace SeekAndDecode.Infrastructure.IO;

/// <summary>The file operations the app needs, behind an interface so tests can fake failures (spec/10).</summary>
public interface IFileSystem
{
    bool FileExists(string path);

    bool DirectoryExists(string path);

    long GetFileSize(string path);

    DateTime GetLastWriteTimeUtc(string path);

    void SetLastWriteTimeUtc(string path, DateTime lastWriteUtc);

    string ReadAllText(string path);

    /// <summary>Writes UTF-8 text and flushes it to disk before returning.</summary>
    void WriteAllTextDurable(string path, string contents);

    Stream OpenRead(string path);

    /// <summary>Creates (or truncates) a file for writing.</summary>
    Stream Create(string path);

    void CreateDirectory(string path);

    void MoveFile(string source, string destination, bool overwrite);

    /// <summary>Atomically replaces <paramref name="destination"/> with <paramref name="source"/>, keeping the old file as <paramref name="backup"/>.</summary>
    void ReplaceFile(string source, string destination, string backup);

    void DeleteFile(string path);

    /// <summary>
    /// The two paths name the same file on disk, also when written differently (a mapped or subst drive, \\localhost\c$, a share of this PC).
    /// False when it cannot be told or one is missing. The default compares the path text.
    /// </summary>
    bool IsSameFile(string a, string b) => Core.Paths.PathKey.Comparer.Equals(Core.Paths.PathKey.Normalize(a), Core.Paths.PathKey.Normalize(b));

    void MoveDirectory(string source, string destination);

    void DeleteDirectory(string path);

    IEnumerable<string> EnumerateDirectories(string path);
}
