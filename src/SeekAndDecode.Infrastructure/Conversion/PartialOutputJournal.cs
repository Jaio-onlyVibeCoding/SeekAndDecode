using System.Diagnostics;
using System.Globalization;
using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Conversion;

/// <summary>
/// The temporary outputs the app has started and not yet finished (spec/70: partial files are always cleaned up, also after a crash).
/// One line per file: the process id of the instance that writes it, a tab, the path. At start, files of instances no longer running are
/// deleted; only names ending in .part are ever deleted, and only those listed here, so nothing the app did not create is touched.
/// </summary>
public sealed class PartialOutputJournal
{
    private readonly string _journalPath;
    private readonly IFileSystem _files;
    private readonly IAppLog _log;
    private readonly Func<int, bool> _isRunning;
    private readonly Lock _gate = new();
    private readonly int _processId = Environment.ProcessId;

    public PartialOutputJournal(string journalPath, IFileSystem files, IAppLog log, Func<int, bool>? isRunning = null)
    {
        _journalPath = journalPath ?? throw new ArgumentNullException(nameof(journalPath));
        _files = files ?? throw new ArgumentNullException(nameof(files));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _isRunning = isRunning ?? IsProcessRunning;
    }

    public void Add(string path) => Change(entries => entries.Add((_processId, path)));

    public void Remove(string path) => Change(entries => entries.RemoveAll(e => e.ProcessId == _processId && string.Equals(e.Path, path, StringComparison.OrdinalIgnoreCase)));

    /// <summary>Deletes the leftovers of instances that ended without cleaning up; returns how many files were deleted.</summary>
    public int CleanLeftovers()
    {
        var deleted = 0;
        Change(entries =>
        {
            var keep = new List<(int ProcessId, string Path)>();
            foreach (var entry in entries)
            {
                if (entry.ProcessId == _processId || _isRunning(entry.ProcessId))
                {
                    keep.Add(entry);
                    continue;
                }

                if (!entry.Path.EndsWith(OutputNaming.PartExtension, StringComparison.OrdinalIgnoreCase))
                {
                    continue;
                }

                try
                {
                    if (_files.FileExists(entry.Path))
                    {
                        _files.DeleteFile(entry.Path);
                        deleted++;
                        _log.Info($"Deleted the partial output left by an earlier run: {entry.Path}");
                    }
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
                {
                    // Still in use or the disk is gone: try again at the next start.
                    keep.Add((_processId, entry.Path));
                    _log.Warn($"Could not delete the partial output {entry.Path}: {ex.Message}");
                }
            }

            entries.Clear();
            entries.AddRange(keep);
        });
        return deleted;
    }

    private void Change(Action<List<(int ProcessId, string Path)>> change)
    {
        lock (_gate)
        {
            try
            {
                var entries = Read();
                change(entries);
                var folder = Path.GetDirectoryName(_journalPath);
                if (!string.IsNullOrEmpty(folder))
                {
                    _files.CreateDirectory(folder);
                }

                _files.WriteAllTextDurable(_journalPath, string.Concat(entries.Select(e => string.Create(CultureInfo.InvariantCulture, $"{e.ProcessId}\t{e.Path}\n"))));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                _log.Warn($"The list of partial outputs could not be updated: {ex.Message}");
            }
        }
    }

    private List<(int ProcessId, string Path)> Read()
    {
        if (!_files.FileExists(_journalPath))
        {
            return [];
        }

        var entries = new List<(int, string)>();
        foreach (var line in _files.ReadAllText(_journalPath).Split('\n', StringSplitOptions.RemoveEmptyEntries))
        {
            var tab = line.IndexOf('\t', StringComparison.Ordinal);
            if (tab > 0 && int.TryParse(line[..tab], NumberStyles.None, CultureInfo.InvariantCulture, out var pid))
            {
                entries.Add((pid, line[(tab + 1)..].TrimEnd('\r')));
            }
        }

        return entries;
    }

    private static bool IsProcessRunning(int processId)
    {
        try
        {
            using var process = Process.GetProcessById(processId);
            return !process.HasExited;
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }
}
