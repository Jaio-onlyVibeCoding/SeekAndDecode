using Microsoft.Win32;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Shell;

/// <summary>What programs are on this machine (spec/50). Can wait on a slow share: call it off the UI thread.</summary>
public interface IExternalToolDetector
{
    /// <summary>A real .exe: a script would need a command line, which the app never builds.</summary>
    bool ProgramExists(string path);

    /// <summary>MediaInfo in its usual places, or null.</summary>
    string? FindMediaInfo();

    /// <summary>The picture the bundled mpv shows for a file with no picture of its own (<see cref="PlayerArtwork"/>), or null when there is none.</summary>
    string? PlayerAudioPicture();
}

public sealed class ExternalToolDetector : IExternalToolDetector
{
    private const string AppPathsKey = @"SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\MediaInfo.exe";

    private readonly string? _playerFolder;
    private readonly IAppLog? _log;
    private readonly Lock _gate = new();
    private string? _audioPicture;

    /// <param name="playerFolder">Where the picture for audio files is written; null: no picture.</param>
    /// <param name="log">Where a picture that cannot be written is told.</param>
    public ExternalToolDetector(string? playerFolder = null, IAppLog? log = null)
    {
        _playerFolder = playerFolder;
        _log = log;
    }

    /// <summary>Written at the first call; tried again at the next call when it failed.</summary>
    public string? PlayerAudioPicture()
    {
        if (_playerFolder is null)
        {
            return null;
        }

        lock (_gate)
        {
            return _audioPicture ??= PlayerArtwork.Ensure(_playerFolder, _log);
        }
    }

    public bool ProgramExists(string path) => IsProgram(path, File.Exists);

    public string? FindMediaInfo() => !OperatingSystem.IsWindows() ? null : FirstExisting(
        Candidates(
            ReadAppPath(Registry.CurrentUser), ReadAppPath(Registry.LocalMachine),
            Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
            Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData)),
        File.Exists);

    public static bool IsProgram(string? path, Func<string, bool> exists)
    {
        ArgumentNullException.ThrowIfNull(exists);
        return !string.IsNullOrWhiteSpace(path) && Path.IsPathFullyQualified(path)
            && path.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && exists(path);
    }

    /// <summary>Where Windows says it is installed comes first, then the usual install folders.</summary>
    public static IReadOnlyList<string> Candidates(string? userAppPath, string? machineAppPath, string? programFiles, string? programFilesX86, string? localAppData)
    {
        var folders = new[]
        {
            (programFiles, "MediaInfo"),
            (programFilesX86, "MediaInfo"),
            (localAppData, Path.Combine("Programs", "MediaInfo")),
        };
        return
        [
            .. new[] { userAppPath, machineAppPath }.Select(p => (p ?? "").Trim().Trim('"')).Where(p => p.Length > 0),
            .. folders.Where(f => !string.IsNullOrEmpty(f.Item1)).Select(f => Path.Combine(f.Item1!, f.Item2, "MediaInfo.exe")),
        ];
    }

    public static string? FirstExisting(IEnumerable<string> candidates, Func<string, bool> exists) =>
        candidates.FirstOrDefault(c => IsProgram(c, exists));

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static string? ReadAppPath(RegistryKey root)
    {
#pragma warning disable CA1031 // A key that cannot be read only means "not found there"
        try
        {
            using var key = root.OpenSubKey(AppPathsKey);
            return key?.GetValue(null) as string;
        }
        catch (Exception)
        {
            return null;
        }
#pragma warning restore CA1031
    }
}
