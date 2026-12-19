using System.Globalization;

namespace SeekAndDecode.Core.Listing;

/// <summary>Why a file or folder was not imported (spec/30 skipped-files summary).</summary>
public enum SkipReason
{
    /// <summary>Extension not in the accepted lists.</summary>
    Unsupported,

    /// <summary>Protected operating-system file or folder (hidden + system, as Explorer hides them).</summary>
    SystemItem,

    NotFound,
    AccessDenied,

    /// <summary>The share needs a user name and password that Windows does not have.</summary>
    LoginRequired,

    /// <summary>Windows blocks guest (no password) access to this share.</summary>
    GuestAccessBlocked,

    /// <summary>Server or network not reachable, or the connection dropped.</summary>
    NetworkUnavailable,

    /// <summary>A junction or symbolic link that leads back into an already scanned folder.</summary>
    Loop,

    /// <summary>Any other read error.</summary>
    Unreadable,
}

public sealed record SkippedEntry(string Path, SkipReason Reason, bool IsFolder, string? Detail = null)
{
    public string Describe() => $"{Path} - {What}";

    /// <summary>The reason, with the detail when there is one: "access denied (the server said no)".</summary>
    public string What => $"{ReasonText(Reason)}{(string.IsNullOrEmpty(Detail) ? "" : $" ({Detail})")}";

    /// <summary>The line of the Not imported window: name and folder apart from the reason (decision R3-1).</summary>
    public FileDetailRow ToRow() => FileDetailRow.ForPath("", What, Path);

    public static string ReasonText(SkipReason reason) => reason switch
    {
        SkipReason.Unsupported => "not a supported video, image or audio type",
        SkipReason.SystemItem => "protected system file",
        SkipReason.NotFound => "not found",
        SkipReason.AccessDenied => "access denied",
        SkipReason.LoginRequired => "the shared folder needs a user name and password",
        SkipReason.GuestAccessBlocked =>
            "Windows blocks guest access (no password) to shared folders; add a user name and password in Settings > Network shares",
        SkipReason.NetworkUnavailable => "network path not reachable",
        SkipReason.Loop => "link leads back into a scanned folder or cannot be resolved",
        SkipReason.Unreadable => "cannot be read",
        _ => reason.ToString(),
    };
}

/// <summary>
/// Result of one import: counts, skipped entries (details capped, counts exact), servers that asked for a login, cancel state.
/// Built by the scanner on a background thread, then handed to the UI; not shared while being built.
/// </summary>
public sealed class ImportSummary
{
    public const int MaxStoredDetails = 1000;

    private readonly List<SkippedEntry> _skipped = [];
    private readonly HashSet<string> _loginShares = new(StringComparer.OrdinalIgnoreCase);

    public int Found { get; private set; }

    public int SkippedFiles { get; private set; }

    public int SkippedFolders { get; private set; }

    public bool Cancelled { get; set; }

    /// <summary>Skipped entries (at most <see cref="MaxStoredDetails"/>; the counts include all of them).</summary>
    public IReadOnlyList<SkippedEntry> Skipped => _skipped;

    /// <summary>Share roots (<c>\\server\share</c>) that failed with "login required", or "access denied" at the share root.</summary>
    public IReadOnlyCollection<string> LoginShares => _loginShares;

    public void CountFound(int count) => Found += count;

    public void Skip(SkippedEntry entry)
    {
        ArgumentNullException.ThrowIfNull(entry);
        if (entry.IsFolder)
        {
            SkippedFolders++;
        }
        else
        {
            SkippedFiles++;
        }

        if (_skipped.Count < MaxStoredDetails)
        {
            _skipped.Add(entry);
        }
    }

    public void AddLoginShare(string shareRoot) => _loginShares.Add(shareRoot);

    /// <summary>Whether this entry failed because of the login, so it is worth importing again after one (spec/30).</summary>
    public static bool NeedsLogin(SkippedEntry entry) =>
        entry is { Reason: SkipReason.LoginRequired or SkipReason.AccessDenied };

    /// <summary>
    /// One report for an import and its retry after a login: the <paramref name="retried"/> entries of <paramref name="first"/> are replaced
    /// by what the <paramref name="retry"/> found or skipped; the login shares and the cancelled state come from the retry.
    /// </summary>
    public static ImportSummary Combine(ImportSummary first, ImportSummary retry, IReadOnlyCollection<SkippedEntry> retried)
    {
        ArgumentNullException.ThrowIfNull(first);
        ArgumentNullException.ThrowIfNull(retry);
        ArgumentNullException.ThrowIfNull(retried);
        var combined = new ImportSummary { Found = first.Found + retry.Found, Cancelled = retry.Cancelled };
        var removed = new HashSet<SkippedEntry>(retried);
        foreach (var entry in first.Skipped.Where(e => !removed.Contains(e)).Concat(retry.Skipped))
        {
            if (combined._skipped.Count < MaxStoredDetails)
            {
                combined._skipped.Add(entry);
            }
        }

        var removedFolders = first.Skipped.Count(e => e.IsFolder && removed.Contains(e));
        var removedFiles = first.Skipped.Count(e => !e.IsFolder && removed.Contains(e));
        combined.SkippedFolders = first.SkippedFolders - removedFolders + retry.SkippedFolders;
        combined.SkippedFiles = first.SkippedFiles - removedFiles + retry.SkippedFiles;
        foreach (var share in retry.LoginShares)
        {
            combined.AddLoginShare(share);
        }

        return combined;
    }

    /// <summary>Status text after the import, e.g. "1,204 files found - 12 files skipped, 1 folder not readable - 3 already in the list".</summary>
    public string Describe(int duplicates)
    {
        var parts = new List<string> { Count(Found, "file found", "files found") };
        if (SkippedFiles > 0)
        {
            parts.Add(Count(SkippedFiles, "file skipped", "files skipped"));
        }

        if (SkippedFolders > 0)
        {
            parts.Add(Count(SkippedFolders, "folder not readable", "folders not readable"));
        }

        if (duplicates > 0)
        {
            parts.Add($"{duplicates.ToString("N0", CultureInfo.InvariantCulture)} already in the list");
        }

        var text = string.Join(" - ", parts);
        return Cancelled ? $"Import cancelled: {text}" : text;
    }

    private static string Count(int count, string singular, string plural) => SizeFormatter.Count(count, singular, plural);
}
