using System.IO.Enumeration;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>
/// Real directory access. Uses the Win32 find data of the listing for sizes and attributes (one request per directory, not per file),
/// so large folders on network shares stay fast. Long paths (&gt; 260) work because the app manifest is long-path aware.
/// </summary>
public sealed class PhysicalDirectoryLister : IDirectoryLister
{
    private static readonly EnumerationOptions Options = new()
    {
        RecurseSubdirectories = false,
        IgnoreInaccessible = false,
        AttributesToSkip = 0,
        ReturnSpecialDirectories = false,
        MatchType = MatchType.Simple,
    };

    public (DirEntry? Entry, IoFailure? Failure) GetEntry(string path)
    {
        try
        {
            // One call that throws with the real reason (not found, network down, login required): an unreachable server
            // costs one network timeout, not three as with FileInfo.Exists + DirectoryInfo.Exists + a final check.
            var attributes = File.GetAttributes(path);
            if ((attributes & FileAttributes.Directory) != 0)
            {
                var dir = new DirectoryInfo(path);
                return (new DirEntry(dir.FullName, dir.Name, true, 0, attributes), null);
            }

            var info = new FileInfo(path);
            return (new DirEntry(info.FullName, info.Name, false, info.Length, attributes, info.LastWriteTimeUtc, info.CreationTimeUtc), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            return (null, IoErrorClassifier.Classify(ex));
        }
    }

    public DirListing List(string directoryPath, CancellationToken cancellationToken)
    {
        var entries = new List<DirEntry>();
        try
        {
            var enumerable = new FileSystemEnumerable<DirEntry>(
                directoryPath,
                (ref FileSystemEntry e) => new DirEntry(e.ToFullPath(), e.FileName.ToString(), e.IsDirectory, e.IsDirectory ? 0 : e.Length, e.Attributes, e.LastWriteTimeUtc.UtcDateTime,
                    e.CreationTimeUtc.UtcDateTime),
                Options);
            foreach (var entry in enumerable)
            {
                cancellationToken.ThrowIfCancellationRequested();
                entries.Add(entry);
            }

            return new DirListing(entries, null);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException
                                       or System.Security.SecurityException)
        {
            return new DirListing(entries, IoErrorClassifier.Classify(ex));
        }
    }

    public string? ResolveLinkTarget(string directoryPath)
    {
        try
        {
            var target = Directory.ResolveLinkTarget(directoryPath, returnFinalTarget: true);
            return target is null ? directoryPath : target.FullName;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return null;
        }
    }
}
