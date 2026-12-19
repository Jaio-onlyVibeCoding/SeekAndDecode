using SeekAndDecode.Core.Conversion;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Pixelmap;

/// <summary>The outcome of one pattern export: the file written, or the reason it was not.</summary>
public sealed record PatternExportResult(string? File, string? Error, bool Canceled)
{
    public bool Succeeded => File is not null;
}

/// <summary>Where a pattern export can go and how it is written; the page talks to this, tests fake it.</summary>
public interface IPatternExporter
{
    /// <summary>True when the folder exists and a file can be created in it. Runs off the UI thread (a share may be slow).</summary>
    Task<bool> CanWriteAsync(string folder, CancellationToken cancellationToken);

    /// <summary>True when the file already exists. Runs off the UI thread.</summary>
    Task<bool> ExistsAsync(string path, CancellationToken cancellationToken);

    /// <summary>The path "Rename automatically" would use: "name_2.png" and so on, never a file that exists.</summary>
    Task<string> FreeNameAsync(string path, CancellationToken cancellationToken);

    /// <summary>
    /// Renders the scene to <paramref name="path"/> through "name.png.part" in the same folder, then gives it its name.
    /// An existing file is replaced only when <paramref name="overwrite"/> is true. Never throws: errors and cancel are in the result,
    /// and the partial file is deleted.
    /// </summary>
    Task<PatternExportResult> ExportAsync(PatternScene scene, string path, bool overwrite, IProgress<double>? progress, CancellationToken cancellationToken);

    /// <summary>As above for any PNG: a projector crop or a blend mask of the Screen Builder (spec/56).</summary>
    Task<PatternExportResult> ExportAsync(PatternPng png, string path, bool overwrite, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>Writes pattern PNGs to disk (spec/55 "Export", spec/70 temporary name, free space, cleanup).</summary>
public sealed class PatternFileExporter(IFileSystem files, IDiskSpace disk, IAppLog log) : IPatternExporter
{
    /// <summary>Required free space. Test patterns compress to a few MB even at 16384 x 16384; a disk that fills anyway is reported.</summary>
    public const long MinFreeBytes = 64L * 1024 * 1024;

    public Task<bool> CanWriteAsync(string folder, CancellationToken cancellationToken) =>
        Task.Run(
            () =>
            {
                try
                {
                    if (string.IsNullOrWhiteSpace(folder) || !files.DirectoryExists(folder))
                    {
                        return false;
                    }

                    var probe = Path.Combine(folder, ".sad-write-check-" + Guid.NewGuid().ToString("N") + ".tmp");
                    using (files.Create(probe))
                    {
                    }

                    files.DeleteFile(probe);
                    return true;
                }
                catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
                {
                    return false;
                }
            },
            cancellationToken);

    public Task<bool> ExistsAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() => SafeExists(path), cancellationToken);

    public Task<string> FreeNameAsync(string path, CancellationToken cancellationToken) =>
        Task.Run(() => OutputNaming.Resolve(path, ConflictChoice.RenameAutomatically, SafeExists, _ => false).Path!, cancellationToken);

    public Task<PatternExportResult> ExportAsync(PatternScene scene, string path, bool overwrite, IProgress<double>? progress, CancellationToken cancellationToken) =>
        ExportAsync(PatternPng.Of(scene), path, overwrite, progress, cancellationToken);

    public Task<PatternExportResult> ExportAsync(PatternPng png, string path, bool overwrite, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(png);
        ArgumentNullException.ThrowIfNull(path);
        return Task.Run(() => Export(png, path, overwrite, progress, cancellationToken), CancellationToken.None);
    }

    private PatternExportResult Export(PatternPng png, string path, bool overwrite, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        string? partial = null;
        try
        {
            var folder = Path.GetDirectoryName(path);
            if (string.IsNullOrEmpty(folder) || !files.DirectoryExists(folder))
            {
                return new PatternExportResult(null, "The folder does not exist. Choose another folder.", false);
            }

            if (disk.FreeBytes(folder) is { } free && free < MinFreeBytes)
            {
                return new PatternExportResult(null, $"Not enough free space in the folder (less than {MinFreeBytes / (1024 * 1024)} MB).", false);
            }

            if (!overwrite && files.FileExists(path))
            {
                return new PatternExportResult(null, "A file with this name exists now. Export again to choose what to do.", false);
            }

            partial = OutputNaming.TemporaryPath(path, SafeExists);
            var started = DateTime.UtcNow;
            using (var stream = files.Create(partial))
            {
                png.Write(stream, progress, cancellationToken);
            }

            files.MoveFile(partial, path, overwrite);
            partial = null;
            log.Info($"Pixelmap export: {path} ({png.Width}x{png.Height}, {files.GetFileSize(path) / 1024} KB, {(DateTime.UtcNow - started).TotalSeconds:0.0} s).");
            return new PatternExportResult(path, null, false);
        }
        catch (OperationCanceledException)
        {
            log.Info($"Pixelmap export canceled: {path}.");
            return new PatternExportResult(null, null, true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            log.Warn($"Pixelmap export failed: {path}.", ex);
            // 0x80070070 / 0x80070027: ERROR_DISK_FULL / ERROR_HANDLE_DISK_FULL.
            var message = ex.HResult is unchecked((int)0x80070070) or unchecked((int)0x80070027) ? "The disk is full."
                : ex is UnauthorizedAccessException ? SeekAndDecode.Infrastructure.IO.ProtectedFolders.DeniedMessage(path, "Access denied.")
                : ex.Message;
            return new PatternExportResult(null, message, false);
        }
        finally
        {
            if (partial is not null)
            {
                TryDelete(partial);
            }
        }
    }

    private bool SafeExists(string path)
    {
        try
        {
            return files.FileExists(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            return false;
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            if (files.FileExists(path))
            {
                files.DeleteFile(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            log.Warn($"Pixelmap export: the partial file could not be deleted: {path}.", ex);
        }
    }
}
