using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>One entry of a directory listing; the size comes from the listing itself (no extra request per file, important on shares).</summary>
public sealed record DirEntry(string FullPath, string Name, bool IsDirectory, long Size, FileAttributes Attributes, DateTime LastWriteUtc = default,
    DateTime CreatedUtc = default)
{
    public bool IsReparsePoint => Attributes.HasFlag(FileAttributes.ReparsePoint);

    /// <summary>Hidden + system: protected operating-system items that Explorer hides by default.</summary>
    public bool IsProtectedSystem => Attributes.HasFlag(FileAttributes.Hidden) && Attributes.HasFlag(FileAttributes.System);
}

/// <summary>A listing that may have stopped early: the entries read so far and, if it failed, why.</summary>
public sealed record DirListing(IReadOnlyList<DirEntry> Entries, IoFailure? Failure);

/// <summary>A classified I/O error.</summary>
public sealed record IoFailure(SkipReason Reason, string Message);

/// <summary>
/// Directory access for the import scan (spec/30, spec/70), behind an interface so tests can fake slow, vanishing or denied network folders.
/// Implementations never throw for I/O problems: they return an <see cref="IoFailure"/>.
/// </summary>
public interface IDirectoryLister
{
    /// <summary>Information about a dropped/chosen path, or a failure (not found, network down, login required, ...).</summary>
    (DirEntry? Entry, IoFailure? Failure) GetEntry(string path);

    DirListing List(string directoryPath, CancellationToken cancellationToken);

    /// <summary>
    /// For a directory that is a junction or symbolic link: its final target path. Returns the path itself for other reparse points
    /// (OneDrive placeholders, deduplicated folders), null when the link cannot be resolved.
    /// </summary>
    string? ResolveLinkTarget(string directoryPath);
}
