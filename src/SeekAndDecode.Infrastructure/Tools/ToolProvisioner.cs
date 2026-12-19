using System.IO.Compression;
using System.Security.Cryptography;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Tools;

/// <summary>
/// Makes ffmpeg, ffprobe and mpv available (spec/10, spec/70): extracts the embedded package to
/// %LOCALAPPDATA%\SeekAndDecode\bin\&lt;version-hash&gt;\ atomically (temp folder, verify SHA-256, rename),
/// safe when several instances start together (one named mutex for the bin folder; each instance keeps its package folder locked), re-extracts when files are missing or the package changed.
/// Never throws: problems come back as <see cref="ToolPreparation.Error"/> with the folder path.
/// </summary>
public sealed class ToolProvisioner : IDisposable
{
    public const string CompleteMarker = ".complete";

    private readonly AppDataLocation _location;
    private readonly IFileSystem _fileSystem;
    private readonly IAppLog _log;
    private readonly IToolPayloadSource? _payload;
    private readonly string? _developmentFolder;
    private FileStream? _folderLock;

    public ToolProvisioner(AppDataLocation location, IFileSystem fileSystem, IAppLog log, IToolPayloadSource? payload, string? developmentFolder)
    {
        _location = location ?? throw new ArgumentNullException(nameof(location));
        _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _payload = payload;
        _developmentFolder = developmentFolder;
    }

    public ToolPreparation Prepare(CancellationToken cancellationToken)
    {
        var manifest = _payload?.Manifest;
        if (_payload is null || manifest is null)
        {
            return UseDevelopmentFolder(_payload?.ManifestError);
        }

        var target = Path.Combine(_location.BinFolder, manifest.FolderName);
        Mutex mutex;
        try
        {
            // One lock for the whole bin folder: extraction and cleanup of every package version are serialised across instances.
            mutex = new Mutex(initiallyOwned: false, BinMutexName);
        }
        catch (Exception ex) when (ex is UnauthorizedAccessException or IOException or WaitHandleCannotBeOpenedException)
        {
            return ToolPreparation.Failed($"Could not open the extraction lock for {_location.BinFolder}: {ex.Message}");
        }

        using (mutex)
        {
            var owned = false;
            try
            {
                owned = WaitCancellable(mutex, TimeSpan.FromMinutes(3), cancellationToken);
                if (!owned)
                {
                    return ToolPreparation.Failed(cancellationToken.IsCancellationRequested
                        ? "Preparing ffmpeg was cancelled."
                        : $"Timed out waiting for another instance to extract ffmpeg to {target}.");
                }

                ReleaseFolderLock();
                var origin = ToolOrigin.AlreadyExtracted;
                if (!IsComplete(target, manifest))
                {
                    var error = Extract(manifest, target, cancellationToken);
                    if (error is not null)
                    {
                        return ToolPreparation.Failed(error);
                    }

                    origin = ToolOrigin.ExtractedNow;
                    _log.Info($"ffmpeg {manifest.Version} ({manifest.Build}) extracted to {target}.");
                }

                TakeFolderLock(target);
                CleanUpOtherFolders(manifest.FolderName);
                return new ToolPreparation(new ToolPaths(target), origin, null);
            }
            finally
            {
                if (owned)
                {
                    mutex.ReleaseMutex();
                }
            }
        }
    }

    /// <summary>Releases the lock on the package folder (app exit).</summary>
    public void Dispose() => ReleaseFolderLock();

    private string BinMutexName =>
        $@"Local\SeekAndDecode.Tools.{Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(_location.BinFolder.ToUpperInvariant())))[..16]}";

    private static bool WaitCancellable(Mutex mutex, TimeSpan timeout, CancellationToken cancellationToken)
    {
        var deadline = DateTime.UtcNow + timeout;
        try
        {
            while (!cancellationToken.IsCancellationRequested && DateTime.UtcNow < deadline)
            {
                if (mutex.WaitOne(TimeSpan.FromMilliseconds(250)))
                {
                    return true;
                }
            }

            return false;
        }
        catch (AbandonedMutexException)
        {
            return true;
        }
    }

    /// <summary>
    /// Keeps the marker file open while this instance runs: a folder with an open file cannot be renamed, so no other instance
    /// (of this or another version) can move or delete the tools this instance uses.
    /// </summary>
    private void TakeFolderLock(string folder)
    {
        try
        {
            _folderLock = new FileStream(Path.Combine(folder, CompleteMarker), FileMode.Open, FileAccess.Read, FileShare.Read);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Could not lock the ffmpeg folder {folder}.", ex);
        }
    }

    private void ReleaseFolderLock()
    {
        _folderLock?.Dispose();
        _folderLock = null;
    }

    /// <summary>Quick check used at every start: marker present and every file has the expected size (the full hash runs at extraction).</summary>
    public bool IsComplete(string folder, ToolPayloadManifest manifest)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        try
        {
            var marker = Path.Combine(folder, CompleteMarker);
            if (!_fileSystem.FileExists(marker) || _fileSystem.ReadAllText(marker).Trim() != manifest.FolderName)
            {
                return false;
            }

            return manifest.Files.All(file =>
            {
                var path = Path.Combine(folder, file.Path);
                return _fileSystem.FileExists(path) && _fileSystem.GetFileSize(path) == file.Size;
            });
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    private ToolPreparation UseDevelopmentFolder(string? manifestError)
    {
        if (_developmentFolder is not null && _fileSystem.FileExists(Path.Combine(_developmentFolder, "ffmpeg.exe")))
        {
            return new ToolPreparation(new ToolPaths(_developmentFolder), ToolOrigin.DevelopmentFolder, null);
        }

        return ToolPreparation.Failed(manifestError is null
            ? "ffmpeg is not embedded in this build and no development copy was found."
            : $"The embedded ffmpeg package is unusable: {manifestError}");
    }

    private string? Extract(ToolPayloadManifest manifest, string target, CancellationToken cancellationToken)
    {
        var temp = $"{target}.tmp-{Guid.NewGuid():N}";
        try
        {
            _fileSystem.CreateDirectory(temp);
            var expected = manifest.Files.ToDictionary(f => f.Path, StringComparer.OrdinalIgnoreCase);
            var written = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            using (var archiveStream = _payload!.OpenArchive())
            using (var archive = new ZipArchive(archiveStream, ZipArchiveMode.Read))
            {
                foreach (var entry in archive.Entries)
                {
                    cancellationToken.ThrowIfCancellationRequested();
                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        continue; // folder entry
                    }

                    if (!expected.TryGetValue(entry.FullName, out var file))
                    {
                        return $"The embedded ffmpeg package contains an unexpected file: '{entry.FullName}'.";
                    }

                    var hash = CopyAndHash(entry, Path.Combine(temp, file.Path), out var size);
                    if (size != file.Size || !string.Equals(hash, file.Sha256, StringComparison.OrdinalIgnoreCase))
                    {
                        return $"The embedded ffmpeg package is damaged: '{file.Path}' does not match its checksum.";
                    }

                    written.Add(file.Path);
                }
            }

            var missing = manifest.Files.FirstOrDefault(f => !written.Contains(f.Path));
            if (missing is not null)
            {
                return $"The embedded ffmpeg package is incomplete: '{missing.Path}' is missing.";
            }

            _fileSystem.WriteAllTextDurable(Path.Combine(temp, CompleteMarker), manifest.FolderName);
            if (_fileSystem.DirectoryExists(target) && !TryRemoveUnusedFolder(target))
            {
                return $"The ffmpeg folder \"{target}\" is incomplete but still in use by another instance of the app. Close the other instances and restart.";
            }

            _fileSystem.MoveDirectory(temp, target);
            return null;
        }
        catch (OperationCanceledException)
        {
            return "Extraction of ffmpeg was cancelled.";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException or System.Security.SecurityException)
        {
            _log.Error($"Could not extract ffmpeg to {target}.", ex);
            return $"Could not extract ffmpeg to \"{target}\": {ex.Message} " +
                   "Windows Security or another antivirus may be blocking it: allow this folder or restore the files from quarantine (Windows Security > Virus & threat protection > Protection history), then restart the app.";
        }
        finally
        {
            TryDeleteDirectory(temp);
        }
    }

    private string CopyAndHash(ZipArchiveEntry entry, string destination, out long size)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        using var input = entry.Open();
        _fileSystem.CreateDirectory(Path.GetDirectoryName(destination)!);
        using var output = _fileSystem.Create(destination);
        var buffer = new byte[81920];
        size = 0;
        int read;
        while ((read = input.Read(buffer, 0, buffer.Length)) > 0)
        {
            hash.AppendData(buffer, 0, read);
            output.Write(buffer, 0, read);
            size += read;
        }

        output.Flush();
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    /// <summary>Removes old package versions and leftovers of interrupted extractions. Folders in use by another instance are skipped.</summary>
    private void CleanUpOtherFolders(string currentFolderName)
    {
        try
        {
            if (!_fileSystem.DirectoryExists(_location.BinFolder))
            {
                return;
            }

            foreach (var folder in _fileSystem.EnumerateDirectories(_location.BinFolder).ToList())
            {
                var name = Path.GetFileName(folder);
                if (!string.Equals(name, currentFolderName, StringComparison.OrdinalIgnoreCase))
                {
                    TryRemoveUnusedFolder(folder);
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn("Could not clean up old ffmpeg folders.", ex);
        }
    }

    /// <summary>
    /// Renaming a folder fails while any file inside is open or running (e.g. an older app version still uses its ffmpeg),
    /// so the folder is renamed first and only deleted when the rename worked: a folder in use is never half-deleted.
    /// </summary>
    private bool TryRemoveUnusedFolder(string folder)
    {
        var doomed = $"{folder}.delete-{Guid.NewGuid():N}";
        try
        {
            _fileSystem.MoveDirectory(folder, doomed);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false; // in use: try again at a later start
        }

        TryDeleteDirectory(doomed);
        return true;
    }

    private void TryDeleteDirectory(string path)
    {
        try
        {
            if (_fileSystem.DirectoryExists(path))
            {
                _fileSystem.DeleteDirectory(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Could not delete {path}.", ex);
        }
    }
}
