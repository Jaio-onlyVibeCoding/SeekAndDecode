using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Infrastructure.Logging;

/// <summary>
/// Text log in the logs folder with size-based rotation: SeekAndDecode.log, SeekAndDecode.1.log ... SeekAndDecode.N.log (oldest).
/// Several app instances may write at the same time: a named mutex (per logs folder) serialises writes and rotation.
/// Logging is best effort: I/O errors are swallowed so logging can never crash the app.
/// </summary>
public sealed class FileAppLog : IAppLog, ILogFeed, IDisposable
{
    public const string BaseName = "SeekAndDecode";
    public const long DefaultMaxFileBytes = 5 * 1024 * 1024;
    public const int DefaultArchiveCount = 5;

    private static readonly UTF8Encoding _utf8NoBom = new(encoderShouldEmitUTF8Identifier: false);

    private readonly IClock _clock;
    private readonly long _maxFileBytes;
    private readonly int _archiveCount;
    private readonly Mutex _mutex;
    private readonly object _gate = new();
    private readonly int _processId = Environment.ProcessId;
    private readonly List<Follower> _followers = [];
    private bool _disposed;

    public FileAppLog(string folder, IClock clock, long maxFileBytes = DefaultMaxFileBytes, int archiveCount = DefaultArchiveCount)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        ArgumentOutOfRangeException.ThrowIfLessThan(maxFileBytes, 1024);
        ArgumentOutOfRangeException.ThrowIfLessThan(archiveCount, 1);
        Folder = Path.GetFullPath(folder);
        _clock = clock ?? throw new ArgumentNullException(nameof(clock));
        _maxFileBytes = maxFileBytes;
        _archiveCount = archiveCount;
        var folderHash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Folder.ToUpperInvariant())))[..16];
        _mutex = new Mutex(initiallyOwned: false, $@"Local\SeekAndDecode.Log.{folderHash}");
    }

    public string Folder { get; }

    public string CurrentFile => Path.Combine(Folder, BaseName + ".log");

    /// <summary>Last I/O error while writing, for Help > Diagnostics. Null when logging works.</summary>
    public string? LastError { get; private set; }

    public string ArchiveFile(int index) => Path.Combine(Folder, $"{BaseName}.{index}.log");

    public void Write(LogLevel level, string message, Exception? exception = null)
    {
        var line = Format(level, message, exception);
        lock (_gate)
        {
            if (_disposed)
            {
                return; // late writes from background work during shutdown are dropped, never thrown
            }

            var owned = false;
            try
            {
                owned = Acquire();
                Directory.CreateDirectory(Folder);
                var rotationError = TryRotate();
                using var stream = new FileStream(CurrentFile, FileMode.Append, FileAccess.Write, FileShare.ReadWrite | FileShare.Delete);
                stream.Write(_utf8NoBom.GetBytes(line));
                LastError = rotationError;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
            {
                LastError = ex.Message;
            }
            finally
            {
                if (owned)
                {
                    _mutex.ReleaseMutex();
                }
            }

            // The Log panel sees the entry even when the file could not be written
            foreach (var follower in _followers)
            {
                Notify(follower.OnText, line);
            }
        }
    }

    /// <summary>Log panel feed: the end of the current file, then every new entry (spec/70 "Log panel").</summary>
    public IDisposable Follow(int tailBytes, Action<string> onText)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(tailBytes);
        ArgumentNullException.ThrowIfNull(onText);
        var follower = new Follower(this, onText);
        lock (_gate)
        {
            // Under the lock: no entry can be written between the tail and the first live entry, so nothing is lost or repeated
            Notify(onText, ReadTail(tailBytes));
            _followers.Add(follower);
        }

        return follower;
    }

    private string ReadTail(int tailBytes)
    {
        try
        {
            using var stream = new FileStream(CurrentFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            var start = Math.Max(0, stream.Length - tailBytes);
            stream.Seek(start, SeekOrigin.Begin);
            var buffer = new byte[stream.Length - start];
            stream.ReadExactly(buffer);
            return _utf8NoBom.GetString(buffer);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Security.SecurityException)
        {
            return ""; // no file yet, or it cannot be read: the panel still shows the new entries
        }
    }

    private static void Notify(Action<string> onText, string text)
    {
        try
        {
            onText(text);
        }
#pragma warning disable CA1031 // A failing viewer must never break logging (spec/70)
        catch (Exception)
#pragma warning restore CA1031
        {
        }
    }

    private sealed class Follower(FileAppLog log, Action<string> onText) : IDisposable
    {
        public Action<string> OnText { get; } = onText;

        public void Dispose()
        {
            lock (log._gate)
            {
                log._followers.Remove(this);
            }
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            _disposed = true;
            _mutex.Dispose();
        }
    }

    /// <summary>A failed rotation (e.g. a viewer holds the file without delete sharing) must not stop logging: keep appending.</summary>
    private string? TryRotate()
    {
        try
        {
            RotateIfNeeded();
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return $"Log rotation failed: {ex.Message}";
        }
    }

    private bool Acquire()
    {
        try
        {
            // A hung writer in another instance must not freeze this one: give up after a short wait and write anyway.
            return _mutex.WaitOne(TimeSpan.FromSeconds(2));
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    private void RotateIfNeeded()
    {
        var current = new FileInfo(CurrentFile);
        if (!current.Exists || current.Length < _maxFileBytes)
        {
            return;
        }

        var oldest = ArchiveFile(_archiveCount);
        if (File.Exists(oldest))
        {
            File.Delete(oldest);
        }

        for (var index = _archiveCount - 1; index >= 1; index--)
        {
            var source = ArchiveFile(index);
            if (File.Exists(source))
            {
                File.Move(source, ArchiveFile(index + 1));
            }
        }

        File.Move(CurrentFile, ArchiveFile(1));
    }

    private string Format(LogLevel level, string message, Exception? exception)
    {
        var builder = new StringBuilder(256);
        builder.Append(_clock.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz", CultureInfo.InvariantCulture))
            .Append(" [").Append(level switch { LogLevel.Warning => "WARN ", LogLevel.Error => "ERROR", _ => "INFO " }).Append("] ")
            .Append(_processId.ToString(CultureInfo.InvariantCulture)).Append(' ')
            .Append(message?.Replace("\r\n", "\n", StringComparison.Ordinal).Replace("\n", Environment.NewLine + "    ", StringComparison.Ordinal))
            .AppendLine();
        if (exception is not null)
        {
            foreach (var exceptionLine in exception.ToString().Split(["\r\n", "\n"], StringSplitOptions.None))
            {
                builder.Append("    ").AppendLine(exceptionLine);
            }
        }

        return builder.ToString();
    }
}
