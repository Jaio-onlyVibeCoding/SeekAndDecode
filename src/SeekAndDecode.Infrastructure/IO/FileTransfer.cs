using SeekAndDecode.Core.Paths;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>One file of a Copy or Move (spec/35 "Copy and Move"). <see cref="Replace"/>: the file at the target may be replaced (decision R2-3).</summary>
public sealed record TransferItem(string Source, string Target, bool Move, bool Replace);

/// <summary>
/// What happened to one file. <see cref="Done"/>: the file is at the target. A Move whose original could not be deleted after the copy
/// is done with <see cref="SourceKept"/> and the reason in <see cref="Error"/>. <see cref="Cancelled"/>: stopped while copying, nothing left behind.
/// </summary>
public sealed record TransferOutcome(TransferItem Item, bool Done, string? Error, bool SourceKept = false, bool Cancelled = false);

/// <summary>Copies or moves files to another folder, one at a time, with byte progress; every result is written to the log.</summary>
public interface IFileTransfer
{
    /// <summary>Never throws for a file problem: it is in the outcome. <paramref name="bytes"/> gets the bytes copied of this file so far.</summary>
    TransferOutcome Transfer(TransferItem item, IProgress<long>? bytes, CancellationToken cancellationToken);

    /// <summary>A file or folder with this path exists (the preview checks names with it; false when it cannot be told).</summary>
    bool Exists(string path);

    /// <summary>The folder exists and can be reached.</summary>
    bool FolderExists(string path);
}

/// <summary>
/// Copy writes to a temporary name in the target folder and takes the real name only when complete and of the right size, so a cut copy never
/// looks like a file. Move on the same disk is a rename; across disks it is that copy, then the original is deleted. The date of the file is kept.
/// </summary>
public sealed class FileTransfer(IFileSystem files, IAppLog log, Func<string, string, bool>? sameDisk = null) : IFileTransfer
{
    /// <summary>Prefix of the temporary file of a copy in progress, in the target folder.</summary>
    public const string TemporaryPrefix = "~sad-copy-";

    private const int BufferSize = 1 << 20;

    private readonly IFileSystem _files = files ?? throw new ArgumentNullException(nameof(files));
    private readonly IAppLog _log = log ?? throw new ArgumentNullException(nameof(log));

    /// <summary>Tests can say two paths are on different disks, to try the copy-then-delete Move.</summary>
    private readonly Func<string, string, bool> _sameDisk = sameDisk ?? SameDisk;

    public bool Exists(string path)
    {
        try
        {
            return _files.FileExists(path) || _files.DirectoryExists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public bool FolderExists(string path)
    {
        try
        {
            return _files.DirectoryExists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    public TransferOutcome Transfer(TransferItem item, IProgress<long>? bytes, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(item);
        var verb = item.Move ? "Moved" : "Copied";
        var outcome = TransferCore(item, bytes, cancellationToken);
        if (outcome.Cancelled)
        {
            _log.Info($"{(item.Move ? "Move" : "Copy")} cancelled: {item.Source}");
        }
        else if (outcome.Done && outcome.Error is null)
        {
            _log.Info($"{verb}: {item.Source} -> {item.Target}{(item.Replace ? " (replacing the file there)" : "")}");
        }
        else if (outcome.Done)
        {
            _log.Warn($"Copied but not moved: {item.Source} -> {item.Target}: {outcome.Error}");
        }
        else
        {
            _log.Warn($"Not {verb.ToLowerInvariant()}: {item.Source} -> {item.Target}: {outcome.Error}");
        }

        return outcome;
    }

    private TransferOutcome TransferCore(TransferItem item, IProgress<long>? bytes, CancellationToken cancellationToken)
    {
        string? temporary = null;
        try
        {
            if (!_files.FileExists(item.Source))
            {
                return new TransferOutcome(item, false, "The file is no longer there");
            }

            // The target folder can be the file's own folder under another path (a mapped drive, \\localhost\c$): replacing the
            // "other" file, or deleting the original after the copy, would lose the only copy
            if (_files.IsSameFile(item.Source, item.Target))
            {
                return new TransferOutcome(item, false, "It is the same file: the target folder is its own folder under another path");
            }

            if (!_files.DirectoryExists(PathText.Folder(item.Target)))
            {
                return new TransferOutcome(item, false, "The target folder is not there");
            }

            if (!item.Replace && (_files.FileExists(item.Target) || _files.DirectoryExists(item.Target)))
            {
                return new TransferOutcome(item, false, $"\"{PathText.FileName(item.Target)}\" already exists there (never overwritten)");
            }

            if (item.Move && _sameDisk(item.Source, item.Target))
            {
                _files.MoveFile(item.Source, item.Target, item.Replace);
                return new TransferOutcome(item, true, null);
            }

            temporary = FreeTemporaryName(item.Target);
            var size = _files.GetFileSize(item.Source);
            var lastWrite = _files.GetLastWriteTimeUtc(item.Source);
            if (!Copy(item.Source, temporary, bytes, cancellationToken))
            {
                DeleteQuietly(temporary);
                return new TransferOutcome(item, false, null, Cancelled: true);
            }

            if (_files.GetFileSize(temporary) != size)
            {
                DeleteQuietly(temporary);
                return new TransferOutcome(item, false, "The copy does not have the size of the original (the file changed while copying?)");
            }

            _files.SetLastWriteTimeUtc(temporary, lastWrite);
            _files.MoveFile(temporary, item.Target, item.Replace);
            temporary = null;
            if (!item.Move)
            {
                return new TransferOutcome(item, true, null);
            }

            try
            {
                _files.DeleteFile(item.Source);
                return new TransferOutcome(item, true, null);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            {
                return new TransferOutcome(item, true, "Copied, but the original could not be deleted: " + Reason(ex, item.Source), SourceKept: true);
            }
        }
        catch (OperationCanceledException)
        {
            DeleteQuietly(temporary);
            return new TransferOutcome(item, false, null, Cancelled: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            DeleteQuietly(temporary);
            return new TransferOutcome(item, false, Reason(ex, item.Source));
        }
        catch (Exception ex)
        {
            // Anything unexpected: the temporary copy is not left behind and the next file still runs
            DeleteQuietly(temporary);
            _log.Error($"Copy / Move of {item.Source} failed", ex);
            return new TransferOutcome(item, false, ex.Message.Trim());
        }
    }

    /// <summary>Returns false when cancelled.</summary>
    private bool Copy(string source, string destination, IProgress<long>? bytes, CancellationToken cancellationToken)
    {
        using var input = _files.OpenRead(source);
        using var output = _files.Create(destination);
        var buffer = new byte[BufferSize];
        long copied = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                return false;
            }

            output.Write(buffer, 0, read);
            copied += read;
            bytes?.Report(copied);
        }

        output.Flush();
        return true;
    }

    private string FreeTemporaryName(string target)
    {
        var folder = PathText.Folder(target);
        var name = PathText.FileName(target);
        for (var n = 1; ; n++)
        {
            var candidate = $"{folder}\\{TemporaryPrefix}{n}~{name}";
            if (!_files.FileExists(candidate))
            {
                return candidate;
            }
        }
    }

    private void DeleteQuietly(string? path)
    {
        if (path is null)
        {
            return;
        }

        try
        {
            _files.DeleteFile(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"The temporary file {path} could not be deleted: {ex.Message}");
        }
    }

    private static string Reason(Exception ex, string path) => ex switch
    {
        IOException io when FileLockInfo.IsInUse(io) => Core.Renaming.RenameMessages.InUse(FileLockInfo.WhoIsUsing(path), "try"),
        UnauthorizedAccessException => "Access denied (read-only file, folder or share)",
        _ => ex.Message.Trim(),
    };

    private static bool SameDisk(string a, string b) =>
        string.Equals(Path.GetPathRoot(a), Path.GetPathRoot(b), StringComparison.OrdinalIgnoreCase);
}
