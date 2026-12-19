using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Paths;

namespace SeekAndDecode.Infrastructure.Import;

/// <summary>One reading of a watched folder (spec/30 "Watch folders").</summary>
/// <param name="Reachable">False when the folder itself could not be read: nothing of the reading counts.</param>
/// <param name="Problem">Why it is not reachable, for the panel tooltip and the log.</param>
/// <param name="Files">The media files found.</param>
/// <param name="KeepMissing">True for a file that may only be missing because its folder could not be read this time.</param>
/// <param name="LoginShare">The share root that asked for a login (requests 9: the Windows login prompt opens for it), else null.</param>
public sealed record FolderReadResult(bool Reachable, string? Problem, IReadOnlyList<FoundFile> Files, Func<string, bool> KeepMissing, string? LoginShare);

/// <summary>Reads a watched folder with the import scanner. Synchronous: the caller runs it on a background thread. Never throws for I/O.</summary>
public sealed class WatchedFolderReader(MediaScanner scanner)
{
    private readonly MediaScanner _scanner = scanner ?? throw new ArgumentNullException(nameof(scanner));

    public FolderReadResult Read(string folder, bool subfolders, MediaTypeClassifier classifier, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(folder);
        ArgumentNullException.ThrowIfNull(classifier);
        var files = new List<FoundFile>();
        var summary = _scanner.Scan([folder], classifier, b => files.AddRange(b.Files), cancellationToken, subfolders);
        var failed = summary.Skipped
            .Where(s => s.IsFolder && s.Reason is not (SkipReason.SystemItem or SkipReason.Loop))
            .ToList();
        var root = failed.FirstOrDefault(s => PathKey.AreEqual(s.Path, folder));
        if (summary.Cancelled || (root is not null && files.Count == 0))
        {
            var problem = summary.Cancelled ? "Reading cancelled." : $"{char.ToUpperInvariant(SkippedEntry.ReasonText(root!.Reason)[0])}{SkippedEntry.ReasonText(root.Reason)[1..]}."
                + (string.IsNullOrEmpty(root?.Detail) ? "" : $" {root.Detail}");
            // A watched folder refused for a missing permission opens the login prompt too (requests 9), also below the share root
            var login = summary.LoginShares.FirstOrDefault()
                ?? (root?.Reason is SkipReason.LoginRequired or SkipReason.AccessDenied ? PathKey.ShareRoot(folder) : null);
            return new FolderReadResult(false, problem, [], _ => true, login);
        }

        // The stored details are capped: when folders failed beyond them, no file of this reading is reported as gone
        var storedFolderFailures = summary.Skipped.Count(s => s.IsFolder);
        var allKnown = summary.Skipped.Count < ImportSummary.MaxStoredDetails || storedFolderFailures >= summary.SkippedFolders;
        var failedKeys = failed.Select(s => PathKey.Normalize(s.Path)).ToList();
        Func<string, bool> keep = !allKnown
            ? _ => true
            : failedKeys.Count == 0
                ? _ => false
                : path => failedKeys.Any(f => MediaList.IsSameOrAncestor(f, PathKey.Normalize(path)));
        return new FolderReadResult(true, null, files, keep, null);
    }
}
