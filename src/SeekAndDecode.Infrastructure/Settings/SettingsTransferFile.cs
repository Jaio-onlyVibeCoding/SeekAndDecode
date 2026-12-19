using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Settings.Transfer;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Settings;

/// <summary>
/// Writes and reads the settings transfer file (spec/10, File > Export / Import settings). The export goes through a temporary name and is
/// renamed when complete, so a failed write never leaves half a file under the chosen name. Every failure is a message, never an exception.
/// </summary>
public sealed class SettingsTransferFile(IFileSystem fileSystem, IAppLog log)
{
    /// <summary>A settings file is a few hundred KB at most; a bigger one is not a settings file.</summary>
    public const long MaxFileSize = 16 * 1024 * 1024;

    private readonly IFileSystem _fileSystem = fileSystem ?? throw new ArgumentNullException(nameof(fileSystem));
    private readonly IAppLog _log = log ?? throw new ArgumentNullException(nameof(log));

    /// <summary>The folder of the running exe, where the export is suggested and the dialogs open (spec/10); null if Windows does not say.</summary>
    public static string? ExeFolder => Environment.ProcessPath is { Length: > 0 } exe ? Path.GetDirectoryName(exe) : null;

    /// <summary>Writes the transfer file; null when it was written, otherwise the reason for the user.</summary>
    public string? Export(string path, AppSettings settings)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        ArgumentNullException.ThrowIfNull(settings);
        var part = path + ".part";
        try
        {
            _fileSystem.WriteAllTextDurable(part, SettingsTransfer.Encode(settings));
            _fileSystem.MoveFile(part, path, overwrite: true);
            _log.Info($"Settings exported to {path}");
            return null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            TryDelete(part);
            _log.Warn($"Settings export to {path} failed", ex);
            return ex is UnauthorizedAccessException
                ? ProtectedFolders.DeniedMessage(path, "Access denied: choose another folder.")
                : $"The settings could not be saved: {ex.Message}";
        }
    }

    /// <summary>Reads the text of a transfer file, or the reason it cannot be read.</summary>
    public (string? Text, string? Problem) ReadText(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        try
        {
            if (!_fileSystem.FileExists(path))
            {
                return (null, "The file does not exist any more.");
            }

            if (_fileSystem.GetFileSize(path) > MaxFileSize)
            {
                return (null, "This file is too large to be a Seek and Decode settings file.");
            }

            return (_fileSystem.ReadAllText(path), null);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
        {
            _log.Warn($"Settings import from {path} could not read the file", ex);
            return (null, ex is UnauthorizedAccessException ? "Access to the file was denied." : $"The file could not be read: {ex.Message}");
        }
    }

    private void TryDelete(string path)
    {
        try
        {
            if (_fileSystem.FileExists(path))
            {
                _fileSystem.DeleteFile(path);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            _log.Warn($"Could not delete {path}", ex);
        }
    }
}
