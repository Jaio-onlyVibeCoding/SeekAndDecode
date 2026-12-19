using System.Diagnostics;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Infrastructure.Import;

/// <summary>Files found under one root, delivered while the scan runs.</summary>
public sealed record ScanBatch(string RootPath, IReadOnlyList<FoundFile> Files, int FoundSoFar);

/// <summary>
/// Recursive import scan (spec/30, spec/70). Synchronous: the caller runs it on a background thread. Never throws for I/O problems:
/// unreadable items go into the <see cref="ImportSummary"/>. Junction/symlink loops are detected by their final target path.
/// Found files are delivered in batches (every <see cref="BatchSize"/> files or <see cref="BatchInterval"/>), so the UI fills progressively.
/// </summary>
public sealed class MediaScanner(IDirectoryLister lister)
{
    public const int BatchSize = 250;
    public static readonly TimeSpan BatchInterval = TimeSpan.FromMilliseconds(100);

    private readonly IDirectoryLister _lister = lister ?? throw new ArgumentNullException(nameof(lister));

    /// <summary>
    /// Scans dropped/chosen paths (files and folders, mixed). Cancellation stops at the next entry and marks the summary cancelled.
    /// <paramref name="subfolders"/> false reads only the files directly in each folder (a watched folder without Subfolders).
    /// </summary>
    public ImportSummary Scan(IReadOnlyList<string> inputs, MediaTypeClassifier classifier, Action<ScanBatch> onBatch, CancellationToken cancellationToken, bool subfolders = true)
    {
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(classifier);
        ArgumentNullException.ThrowIfNull(onBatch);
        var run = new Run(_lister, classifier, onBatch, subfolders, cancellationToken);
        try
        {
            foreach (var input in inputs.Distinct(PathKey.Comparer))
            {
                cancellationToken.ThrowIfCancellationRequested();
                run.ScanInput(input);
            }

            run.Flush();
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            run.Summary.Cancelled = true;
        }

        return run.Summary;
    }

    private sealed class Run(IDirectoryLister lister, MediaTypeClassifier classifier, Action<ScanBatch> onBatch, bool subfolders, CancellationToken token)
    {
        private readonly List<FoundFile> _pending = [];
        private readonly Stopwatch _sinceFlush = Stopwatch.StartNew();
        private string? _pendingRoot;

        public ImportSummary Summary { get; } = new();

        public void ScanInput(string input)
        {
            var (entry, failure) = lister.GetEntry(input);
            if (entry is null)
            {
                Fail(input, isFolder: true, failure ?? new IoFailure(SkipReason.NotFound, "Not found."), isShareRoot: IsUnc(input));
                return;
            }

            if (!entry.IsDirectory)
            {
                var parent = Path.GetDirectoryName(entry.FullPath) ?? entry.FullPath;
                AddFile(parent, entry);
                return;
            }

            ScanFolder(entry.FullPath);
        }

        public void Flush()
        {
            if (_pending.Count > 0 && _pendingRoot is not null)
            {
                Summary.CountFound(_pending.Count);
                onBatch(new ScanBatch(_pendingRoot, [.. _pending], Summary.Found));
                _pending.Clear();
            }

            _sinceFlush.Restart();
        }

        private void ScanFolder(string rootPath)
        {
            var rootFinal = lister.ResolveLinkTarget(rootPath) ?? rootPath;
            var visited = new HashSet<string>(PathKey.Comparer) { PathKey.Normalize(rootFinal) };
            var stack = new Stack<(string Path, string Final)>();
            stack.Push((rootPath, PathKey.Normalize(rootFinal)));

            // Links are followed only after every real folder, so a link to a sibling never "takes" the real folder's place.
            var links = new Queue<(DirEntry Entry, string ParentFinal)>();
            var isRoot = true;
            while (stack.Count > 0 || links.Count > 0)
            {
                token.ThrowIfCancellationRequested();
                if (stack.Count == 0)
                {
                    var (link, parentFinal) = links.Dequeue();
                    FollowLink(link, parentFinal, visited, stack);
                    continue;
                }

                var (path, final) = stack.Pop();
                var listing = lister.List(path, token);
                foreach (var entry in listing.Entries)
                {
                    token.ThrowIfCancellationRequested();
                    if (entry.IsDirectory && !subfolders)
                    {
                        continue;
                    }

                    if (entry.IsDirectory && entry.IsReparsePoint && !entry.IsProtectedSystem)
                    {
                        links.Enqueue((entry, final));
                    }
                    else if (entry.IsDirectory)
                    {
                        QueueFolder(entry, final, visited, stack);
                    }
                    else
                    {
                        AddFile(rootPath, entry);
                    }
                }

                if (listing.Failure is not null)
                {
                    Fail(path, isFolder: true, listing.Failure, isShareRoot: isRoot && IsUnc(path));
                }

                isRoot = false;
            }
        }

        private void QueueFolder(DirEntry entry, string parentFinal, HashSet<string> visited, Stack<(string, string)> stack)
        {
            if (entry.IsProtectedSystem)
            {
                Summary.Skip(new SkippedEntry(entry.FullPath, SkipReason.SystemItem, IsFolder: true));
                return;
            }

            var final = PathKey.Normalize(parentFinal.TrimEnd('\\') + "\\" + entry.Name);
            if (!visited.Add(final))
            {
                Summary.Skip(new SkippedEntry(entry.FullPath, SkipReason.Loop, IsFolder: true, "already scanned through another link"));
                return;
            }

            stack.Push((entry.FullPath, final));
        }

        /// <summary>A junction or folder symbolic link, followed by its final target unless that target was already scanned.</summary>
        private void FollowLink(DirEntry entry, string parentFinal, HashSet<string> visited, Stack<(string, string)> stack)
        {
            var target = lister.ResolveLinkTarget(entry.FullPath);
            if (target is null)
            {
                Summary.Skip(new SkippedEntry(entry.FullPath, SkipReason.Unreadable, IsFolder: true, "the link target cannot be resolved"));
                return;
            }

            var targetKey = PathKey.Normalize(target);
            if (PathKey.Comparer.Equals(targetKey, PathKey.Normalize(entry.FullPath)))
            {
                QueueFolder(entry, parentFinal, visited, stack); // not really a link (e.g. a mount point reported as itself)
                return;
            }

            if (IsAncestorOrSame(targetKey, parentFinal) || !visited.Add(targetKey))
            {
                Summary.Skip(new SkippedEntry(entry.FullPath, SkipReason.Loop, IsFolder: true, $"points to {target}, already scanned"));
                return;
            }

            stack.Push((entry.FullPath, targetKey));
        }

        private void AddFile(string rootPath, DirEntry entry)
        {
            if (entry.IsProtectedSystem)
            {
                Summary.Skip(new SkippedEntry(entry.FullPath, SkipReason.SystemItem, IsFolder: false));
                return;
            }

            var kind = classifier.Classify(entry.Name);
            if (kind is null)
            {
                Summary.Skip(new SkippedEntry(entry.FullPath, SkipReason.Unsupported, IsFolder: false));
                return;
            }

            if (_pendingRoot is not null && !PathKey.Comparer.Equals(_pendingRoot, rootPath))
            {
                Flush();
            }

            _pendingRoot = rootPath;
            _pending.Add(new FoundFile(entry.FullPath, entry.Size, kind.Value, entry.LastWriteUtc, entry.CreatedUtc));
            if (_pending.Count >= BatchSize || _sinceFlush.Elapsed >= BatchInterval)
            {
                Flush();
            }
        }

        private void Fail(string path, bool isFolder, IoFailure failure, bool isShareRoot)
        {
            Summary.Skip(new SkippedEntry(path, failure.Reason, isFolder, failure.Message));
            var askLogin = failure.Reason == SkipReason.LoginRequired || (isShareRoot && failure.Reason == SkipReason.AccessDenied);
            if (askLogin && ShareOf(path) is { } share)
            {
                Summary.AddLoginShare(share);
            }
        }

        private static bool IsAncestorOrSame(string ancestor, string path) =>
            PathKey.Comparer.Equals(ancestor, path) ||
            path.StartsWith(ancestor.EndsWith('\\') ? ancestor : ancestor + "\\", StringComparison.OrdinalIgnoreCase);

        private static bool IsUnc(string path) => PathKey.Normalize(path).StartsWith(@"\\", StringComparison.Ordinal);

        /// <summary><c>\\server\share</c> of a UNC path, or null.</summary>
        private static string? ShareOf(string path) => PathKey.ShareRoot(path);
    }
}
