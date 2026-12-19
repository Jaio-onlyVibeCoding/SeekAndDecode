using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Integration.Tests;

/// <summary>
/// In-memory directory tree for scanner tests: files with sizes and attributes, links with targets, and injected failures
/// (a folder that fails at once, or after N entries like a share that drops mid-listing), plus an optional blocking gate.
/// </summary>
internal sealed class FakeDirectoryLister : IDirectoryLister
{
    private readonly Dictionary<string, List<DirEntry>> _dirs = new(PathKey.Comparer);
    private readonly Dictionary<string, DirEntry> _entries = new(PathKey.Comparer);
    private readonly Dictionary<string, string?> _links = new(PathKey.Comparer);
    private readonly Dictionary<string, (int After, IoFailure Failure)> _failures = new(PathKey.Comparer);
    private readonly Dictionary<string, IoFailure> _missing = new(PathKey.Comparer);

    public List<string> Listed { get; } = [];

    /// <summary>Called at the start of every listing (tests use it to cancel mid-scan).</summary>
    public Action<string>? OnList { get; set; }

    /// <summary>When set, listing this folder blocks until the gate is released (simulates a server that does not answer).</summary>
    public (string Path, ManualResetEventSlim Gate)? Blocking { get; set; }

    public FakeDirectoryLister Dir(string path, FileAttributes attributes = FileAttributes.Directory)
    {
        var key = PathKey.Normalize(path);
        if (!_dirs.ContainsKey(key))
        {
            _dirs[key] = [];
            var entry = new DirEntry(key, Name(key), true, 0, attributes | FileAttributes.Directory);
            _entries[key] = entry;
            var parent = Parent(key);
            if (parent is not null)
            {
                Dir(parent);
                _dirs[parent].Add(entry);
            }
        }

        return this;
    }

    public FakeDirectoryLister File(string path, long size = 1000, FileAttributes attributes = FileAttributes.Normal, DateTime modifiedUtc = default,
        DateTime createdUtc = default)
    {
        var key = PathKey.Normalize(path);
        Dir(Parent(key)!);
        var entry = new DirEntry(key, Name(key), false, size, attributes, modifiedUtc, createdUtc);
        _entries[key] = entry;
        _dirs[Parent(key)!].Add(entry);
        return this;
    }

    /// <summary>The file is deleted (watch folder tests).</summary>
    public FakeDirectoryLister Delete(string path)
    {
        var key = PathKey.Normalize(path);
        if (_entries.Remove(key, out var entry) && Parent(key) is { } parent && _dirs.TryGetValue(parent, out var list))
        {
            list.Remove(entry);
        }

        return this;
    }

    /// <summary>A junction/symlink folder; <paramref name="target"/> null = cannot be resolved.</summary>
    public FakeDirectoryLister Link(string path, string? target)
    {
        Dir(path, FileAttributes.Directory | FileAttributes.ReparsePoint);
        _links[PathKey.Normalize(path)] = target;
        return this;
    }

    public FakeDirectoryLister Fail(string path, SkipReason reason, int afterEntries = 0)
    {
        _failures[PathKey.Normalize(path)] = (afterEntries, new IoFailure(reason, $"fake {reason}"));
        return this;
    }

    /// <summary>Makes a path reachable again (e.g. after a successful login).</summary>
    public void Unlock(string path)
    {
        _missing.Remove(PathKey.Normalize(path));
        _failures.Remove(PathKey.Normalize(path));
    }

    public FakeDirectoryLister Missing(string path, SkipReason reason)
    {
        _missing[PathKey.Normalize(path)] = new IoFailure(reason, $"fake {reason}");
        return this;
    }

    /// <summary>Runs before every answer of <see cref="GetEntry"/>: a test can make a disk slow or dead.</summary>
    public Action<string>? BeforeGetEntry { get; set; }

    public (DirEntry? Entry, IoFailure? Failure) GetEntry(string path)
    {
        BeforeGetEntry?.Invoke(path);
        var key = PathKey.Normalize(path);
        if (_missing.TryGetValue(key, out var failure))
        {
            return (null, failure);
        }

        return _entries.TryGetValue(key, out var entry) ? (entry, null) : (null, new IoFailure(SkipReason.NotFound, "fake not found"));
    }

    public DirListing List(string directoryPath, CancellationToken cancellationToken)
    {
        var key = PathKey.Normalize(directoryPath);
        lock (Listed)
        {
            Listed.Add(key);
        }

        OnList?.Invoke(key);

        if (Blocking is { } blocking && PathKey.Comparer.Equals(blocking.Path, key))
        {
            blocking.Gate.Wait(CancellationToken.None); // like a real SMB call: cancellation cannot interrupt it
        }

        // A link is listed through its target.
        var source = _links.TryGetValue(key, out var target) && target is not null ? PathKey.Normalize(target) : key;
        var entries = _dirs.TryGetValue(source, out var list) ? list : [];
        var rebased = entries.Select(e => e with { FullPath = key.TrimEnd('\\') + "\\" + e.Name }).ToList();
        if (_failures.TryGetValue(key, out var failure))
        {
            return new DirListing(rebased.Take(failure.After).ToList(), failure.Failure);
        }

        return new DirListing(rebased, null);
    }

    public string? ResolveLinkTarget(string directoryPath)
    {
        var key = PathKey.Normalize(directoryPath);
        return _links.TryGetValue(key, out var target) ? target : directoryPath;
    }

    private static string? Parent(string key)
    {
        var index = key.LastIndexOf('\\');
        if (index <= 1)
        {
            return null;
        }

        var parent = key[..index];
        if (parent.Length == 2 && parent[1] == ':')
        {
            return key.Length == 3 ? null : parent + "\\";
        }

        return parent.StartsWith(@"\\", StringComparison.Ordinal) && parent.Count(c => c == '\\') < 3 ? null : parent;
    }

    private static string Name(string key) => key[(key.LastIndexOf('\\') + 1)..];
}
