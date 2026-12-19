using System.IO.Compression;
using System.Text;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Media;

/// <summary>
/// Analysis results kept between sessions when the user asks for it (spec/40, Settings > Storage). Holds the raw ffprobe answer, compressed,
/// so a better parser also applies to what is saved. A result counts only for the same path, size, date and ffprobe. Losing this file costs
/// a new analysis and nothing else, so problems are logged and never reach the user. Thread-safe.
/// </summary>
public sealed class AnalysisCache
{
    public const long DefaultMaxBytes = 200_000_000;

    private const int Magic = 0x43444153;
    private const int FormatVersion = 1;
    private const int MaxEntryBytes = 16_000_000;

    private readonly string _file;
    private readonly IAppLog _log;
    private readonly Func<bool> _enabled;
    private readonly long _maxBytes;
    private readonly TimeSpan _saveDelay;
    private readonly object _gate = new();
    private readonly object _diskGate = new();
    private readonly Dictionary<string, Entry> _entries = new(PathKey.Comparer);
    private Task? _load;
    private bool _loaded;
    private string? _toolId;
    private long _bytes;
    private long _useCounter;
    private bool _dirty;
    private bool _saveScheduled;

    /// <param name="file">Where the results are saved.</param>
    /// <param name="log">Problems with the file go here.</param>
    /// <param name="enabled">The user's choice, read at each use.</param>
    /// <param name="maxBytes">Above this the results not used for the longest time are dropped.</param>
    /// <param name="saveDelay">How long new results wait in memory, so a large import is saved in one go.</param>
    public AnalysisCache(string file, IAppLog log, Func<bool> enabled, long maxBytes = DefaultMaxBytes, TimeSpan? saveDelay = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(file);
        _file = file;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _enabled = enabled ?? throw new ArgumentNullException(nameof(enabled));
        _maxBytes = maxBytes;
        _saveDelay = saveDelay ?? TimeSpan.FromSeconds(5);
    }

    /// <summary>Raised on a background thread when <see cref="SizeBytes"/> may have changed.</summary>
    public event EventHandler? Changed;

    public bool IsEnabled => _enabled();

    /// <summary>What Delete Cache would free: results in memory once they are loaded, otherwise the file.</summary>
    public long SizeBytes
    {
        get
        {
            lock (_gate)
            {
                if (_loaded)
                {
                    return _bytes;
                }
            }

            try
            {
                return File.Exists(_file) ? new FileInfo(_file).Length : 0;
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return 0;
            }
        }
    }

    /// <summary>The saved ffprobe answer for this exact state of the file, or null.</summary>
    public async Task<string?> TryGetAsync(string path, long size, DateTime lastWriteUtc, string toolId, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(path);
        if (!IsEnabled)
        {
            return null;
        }

        await EnsureLoadedAsync(toolId).WaitAsync(cancellationToken).ConfigureAwait(false);
        byte[] data;
        lock (_gate)
        {
            if (_toolId != toolId)
            {
                // Another ffprobe may answer differently: nothing saved holds any more
                ForgetEntries();
                _toolId = toolId;
                return null;
            }

            if (!_entries.TryGetValue(path, out var entry) || entry.Size != size || entry.LastWriteTicks != lastWriteUtc.Ticks)
            {
                return null;
            }

            entry.LastUsed = ++_useCounter;
            data = entry.Data;
        }

        return Decompress(data);
    }

    public void Store(string path, long size, DateTime lastWriteUtc, string toolId, string ffprobeJson)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(ffprobeJson);
        if (!IsEnabled)
        {
            return;
        }

        var data = Compress(ffprobeJson);
        if (data.Length > MaxEntryBytes)
        {
            return;
        }

        lock (_gate)
        {
            if (!_loaded || _toolId != toolId)
            {
                return;
            }

            if (_entries.TryGetValue(path, out var old))
            {
                _bytes -= EntryBytes(path, old);
            }

            var entry = new Entry(size, lastWriteUtc.Ticks, data) { LastUsed = ++_useCounter };
            _entries[path] = entry;
            _bytes += EntryBytes(path, entry);
            DropOldestAboveLimit();
            _dirty = true;
            if (!_saveScheduled)
            {
                _saveScheduled = true;
                _ = SaveLaterAsync();
            }
        }
    }

    /// <summary>Deletes everything saved, in memory and on disk. Does not touch the user's choice to keep results.</summary>
    public Task ClearAsync()
    {
        lock (_gate)
        {
            ForgetEntries();
            _loaded = true;
            _load ??= Task.CompletedTask;
            _dirty = false;
        }

        return Task.Run(() =>
        {
            lock (_diskGate)
            {
                try
                {
                    File.Delete(_file);
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    _log.Warn($"Cannot delete the analysis cache \"{_file}\": {ex.Message}");
                }
            }

            Changed?.Invoke(this, EventArgs.Empty);
        });
    }

    /// <summary>Writes what is still only in memory (at exit).</summary>
    public Task FlushAsync() => Task.Run(Save);

    private static long EntryBytes(string path, Entry entry) => entry.Data.Length + (path.Length * 2) + 32;

    private static byte[] Compress(string text)
    {
        using var output = new MemoryStream();
        using (var deflate = new DeflateStream(output, CompressionLevel.Fastest, leaveOpen: true))
        {
            deflate.Write(Encoding.UTF8.GetBytes(text));
        }

        return output.ToArray();
    }

    private string? Decompress(byte[] data)
    {
        try
        {
            using var input = new MemoryStream(data);
            using var deflate = new DeflateStream(input, CompressionMode.Decompress);
            using var reader = new StreamReader(deflate, Encoding.UTF8);
            return reader.ReadToEnd();
        }
        catch (InvalidDataException ex)
        {
            _log.Warn("A saved analysis result is damaged: " + ex.Message);
            return null;
        }
    }

    private Task EnsureLoadedAsync(string toolId)
    {
        lock (_gate)
        {
            return _load ??= Task.Run(() => Load(toolId));
        }
    }

    private void Load(string toolId)
    {
        var loaded = new Dictionary<string, Entry>(PathKey.Comparer);
        long bytes = 0;
        try
        {
            if (File.Exists(_file))
            {
                using var stream = new FileStream(_file, FileMode.Open, FileAccess.Read, FileShare.Read);
                using var reader = new BinaryReader(stream, Encoding.UTF8);
                if (reader.ReadInt32() != Magic || reader.ReadInt32() != FormatVersion)
                {
                    throw new InvalidDataException("unknown format");
                }

                if (reader.ReadString() == toolId)
                {
                    var count = reader.ReadInt32();
                    for (var i = 0; i < count; i++)
                    {
                        var path = reader.ReadString();
                        var size = reader.ReadInt64();
                        var ticks = reader.ReadInt64();
                        var used = reader.ReadInt64();
                        var length = reader.ReadInt32();
                        if (length < 0 || length > stream.Length - stream.Position)
                        {
                            throw new InvalidDataException("an entry is longer than the file");
                        }

                        var entry = new Entry(size, ticks, reader.ReadBytes(length)) { LastUsed = used };
                        loaded[path] = entry;
                        bytes += EntryBytes(path, entry);
                    }
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or ArgumentException or FormatException)
        {
            _log.Warn($"The analysis cache \"{_file}\" cannot be read and starts again empty: {ex.Message}");
            loaded.Clear();
            bytes = 0;
        }

        lock (_gate)
        {
            // A delete that came meanwhile wins
            if (_loaded)
            {
                return;
            }

            foreach (var (path, entry) in loaded)
            {
                _entries[path] = entry;
                _useCounter = Math.Max(_useCounter, entry.LastUsed);
            }

            _bytes = bytes;
            _toolId = toolId;
            _loaded = true;
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private async Task SaveLaterAsync()
    {
        await Task.Delay(_saveDelay).ConfigureAwait(false);
        await Task.Run(Save).ConfigureAwait(false);
    }

    private void Save()
    {
        lock (_diskGate)
        {
            List<KeyValuePair<string, Entry>> snapshot;
            string toolId;
            lock (_gate)
            {
                _saveScheduled = false;
                if (!_dirty || _toolId is null)
                {
                    return;
                }

                _dirty = false;
                snapshot = _entries.ToList();
                toolId = _toolId;
            }

            try
            {
                WriteFile(snapshot, toolId);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"Cannot save the analysis cache \"{_file}\": {ex.Message}");
                return;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private void WriteFile(List<KeyValuePair<string, Entry>> entries, string toolId)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_file)!);
        var temporary = _file + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            using (var writer = new BinaryWriter(stream, Encoding.UTF8))
            {
                writer.Write(Magic);
                writer.Write(FormatVersion);
                writer.Write(toolId);
                writer.Write(entries.Count);
                foreach (var (path, entry) in entries)
                {
                    writer.Write(path);
                    writer.Write(entry.Size);
                    writer.Write(entry.LastWriteTicks);
                    writer.Write(entry.LastUsed);
                    writer.Write(entry.Data.Length);
                    writer.Write(entry.Data);
                }
            }

            File.Move(temporary, _file, overwrite: true);
        }
        finally
        {
            File.Delete(temporary);
        }
    }

    private void ForgetEntries()
    {
        _entries.Clear();
        _bytes = 0;
    }

    private void DropOldestAboveLimit()
    {
        if (_bytes <= _maxBytes)
        {
            return;
        }

        // Down to 90 %, so this does not run again at every new file
        var target = _maxBytes / 10 * 9;
        foreach (var (path, entry) in _entries.OrderBy(e => e.Value.LastUsed).ToList())
        {
            if (_bytes <= target)
            {
                return;
            }

            _entries.Remove(path);
            _bytes -= EntryBytes(path, entry);
        }
    }

    private sealed class Entry(long size, long lastWriteTicks, byte[] data)
    {
        public long Size { get; } = size;

        public long LastWriteTicks { get; } = lastWriteTicks;

        public byte[] Data { get; } = data;

        public long LastUsed { get; set; }
    }
}
