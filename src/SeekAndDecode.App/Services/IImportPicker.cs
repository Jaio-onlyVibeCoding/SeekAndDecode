using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Platform.Storage;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.App.Services;

/// <summary>The standard Windows file and folder dialogs used by File > Import files... / Import folder... (spec/30).</summary>
public interface IImportPicker
{
    Task<IReadOnlyList<string>> PickFilesAsync();

    Task<IReadOnlyList<string>> PickFoldersAsync();

    /// <summary>
    /// One folder for File > Import path > Browse... (spec/30), opened at <paramref name="startPath"/> when given (a folder or a bare
    /// <c>\\server</c>: Windows then lists its shares). Null when cancelled.
    /// </summary>
    Task<string?> PickFolderAsync(string? startPath);

    /// <summary>Watch folders > Add folder... (spec/30): the same window as Import folder..., several folders at once. Empty when cancelled.</summary>
    Task<IReadOnlyList<string>> PickWatchFoldersAsync();

    /// <summary>
    /// The folder of the Frame viewer's Export PNG (spec/50): the dialog belongs to <paramref name="owner"/> (the viewer window), so the viewer, not
    /// the main window, stays in front when it closes. Null when cancelled.
    /// </summary>
    Task<string?> PickExportFolderAsync(string? startPath, Window? owner);

    /// <summary>One program for Settings > Players and MediaInfo > Browse... Null when cancelled.</summary>
    Task<string?> PickProgramAsync(string title);

    /// <summary>One WAV file for Settings > Notifications (spec/60). Null when cancelled.</summary>
    Task<string?> PickSoundAsync();

    /// <summary>One video or audio file for the Timecoder Read tab (spec/58), every file type. Null when cancelled.</summary>
    Task<string?> PickMediaFileAsync(string? startFolder);

    /// <summary>File > Export settings...: the Windows save dialog in <paramref name="startFolder"/> (the exe folder, spec/10). Null when cancelled.</summary>
    Task<string?> PickSettingsExportAsync(string? startFolder, string suggestedName);

    /// <summary>File > Import settings...: the Windows open dialog in <paramref name="startFolder"/> (the exe folder, spec/10). Null when cancelled.</summary>
    Task<string?> PickSettingsImportAsync(string? startFolder);
}

/// <summary>File > Export / Import settings (spec/10): the transfer file, the check of imported paths and the folder of the exe.</summary>
public sealed record SettingsTransferServices(
    SeekAndDecode.Infrastructure.Settings.SettingsTransferFile File, SeekAndDecode.Infrastructure.Settings.SettingsPathChecker Paths, string? ExeFolder);

/// <summary>What the Files page needs from the outside world, bundled so the main view model stays small.</summary>
public sealed record FilesPageServices(
    IDirectoryLister Lister, IImportPicker Picker, NetworkSharesService Network, IFileRenamer Renamer,
    SeekAndDecode.Infrastructure.Shell.IShellLauncher Shell, SeekAndDecode.Infrastructure.Media.MediaProbeScheduler Probes,
    SeekAndDecode.Infrastructure.Media.AnalysisCache AnalysisCache, IRejectedExportTarget RejectedExport, ExternalToolsService ExternalTools,
    FrameViewerServices? Frames = null, SeekAndDecode.Infrastructure.Conversion.RenderQueueService? Queue = null, Func<string, bool>? FileExists = null,
    SeekAndDecode.Infrastructure.Sound.ISoundPlayer? Sounds = null, SeekAndDecode.Infrastructure.Pixelmap.IPatternExporter? PatternExporter = null,
    PixelmapServices? Pixelmap = null, WatchServices? Watch = null, IFileTransfer? Transfer = null,
    SeekAndDecode.Infrastructure.Ltc.ILtcFileReader? LtcReader = null, SeekAndDecode.Infrastructure.Media.IWaveformReader? Waveform = null,
    SeekAndDecode.Infrastructure.Sound.IAudioScrubber? Scrubber = null, SettingsTransferServices? SettingsTransfer = null,
    Func<SeekAndDecode.Infrastructure.Minigame.IMinigameHost>? Minigame = null);

/// <summary>Avalonia storage provider of the main window. Paths that are not local (should not happen on Windows) are ignored.</summary>
public sealed class AvaloniaImportPicker : IImportPicker
{
    public async Task<IReadOnlyList<string>> PickFilesAsync()
    {
        if (StorageProvider() is not { } provider)
        {
            return [];
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import files", AllowMultiple = true, SuggestedStartLocation = await StartAsync(provider),
        });
        var paths = Paths(files);
        _start.Remember(paths.Count > 0 ? Path.GetDirectoryName(paths[0]) : null);
        return paths;
    }

    public async Task<IReadOnlyList<string>> PickFoldersAsync()
    {
        if (StorageProvider() is not { } provider)
        {
            return [];
        }

        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Import folders", AllowMultiple = true, SuggestedStartLocation = await StartAsync(provider),
        });
        return RememberFolders(Paths(folders));
    }

    /// <summary>Shared by the import and watch windows: they open where the last one was left, when it answers.</summary>
    private readonly PickerStartFolder _start = new();

    private List<string> RememberFolders(List<string> folders)
    {
        _start.Remember(folders.Count > 0 ? folders[0] : null);
        return folders;
    }

    /// <summary>Never null: without a start folder Windows reopens the last one used, which can hang on a share that does not answer.</summary>
    private async Task<IStorageFolder?> StartAsync(IStorageProvider provider)
    {
        var path = await _start.ChooseAsync();
        try
        {
            return await provider.TryGetFolderFromPathAsync(path) ?? await provider.TryGetFolderFromPathAsync(_start.Fallback);
        }
#pragma warning disable CA1031 // A folder that cannot be opened only loses the start place
        catch (Exception)
#pragma warning restore CA1031
        {
            return null;
        }
    }

    /// <summary>Windows' own folder dialog (see <see cref="WindowsFolderDialog"/>): it can start at a bare \\server.</summary>
    public Task<string?> PickFolderAsync(string? startPath)
    {
        var owner = Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: Window window }
            ? window.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero
            : IntPtr.Zero;
        return WindowsFolderDialog.PickFolderAsync(owner, "Choose the folder to import", startPath);
    }

    /// <summary>The same window as Import folder... (decision R5-2).</summary>
    public async Task<IReadOnlyList<string>> PickWatchFoldersAsync()
    {
        if (StorageProvider() is not { } provider)
        {
            return [];
        }

        var folders = await provider.OpenFolderPickerAsync(new FolderPickerOpenOptions
        {
            Title = "Watch folders", AllowMultiple = true, SuggestedStartLocation = await StartAsync(provider),
        });
        return RememberFolders(Paths(folders));
    }

    public async Task<string?> PickExportFolderAsync(string? startPath, Window? owner)
    {
        var handle = owner?.TryGetPlatformHandle()?.Handle ?? IntPtr.Zero;
        var folder = await WindowsFolderDialog.PickFolderAsync(handle, "Choose the export folder", startPath);
        owner?.Activate();
        return folder;
    }

    public async Task<string?> PickProgramAsync(string title)
    {
        if (StorageProvider() is not { } provider)
        {
            return null;
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = title,
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("Programs") { Patterns = ["*.exe"] }],
        });
        return Paths(files).FirstOrDefault();
    }

    public async Task<string?> PickMediaFileAsync(string? startFolder)
    {
        if (StorageProvider() is not { } provider)
        {
            return null;
        }

        // The remembered folder only when it answers quickly: an offline share must not hold the dialog (bug report 2026-11-16)
        IStorageFolder? start = null;
        if (!string.IsNullOrWhiteSpace(startFolder))
        {
            try
            {
                if (await Task.Run(() => Directory.Exists(startFolder)).WaitAsync(TimeSpan.FromSeconds(2)))
                {
                    start = await provider.TryGetFolderFromPathAsync(startFolder);
                }
            }
            catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or ArgumentException)
            {
                start = null;
            }
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Read timecode from a file",
            AllowMultiple = false,
            SuggestedStartLocation = start,
            FileTypeFilter = [new FilePickerFileType("Video and audio") { Patterns = ["*"] }],
        });
        return Paths(files).FirstOrDefault();
    }

    public async Task<string?> PickSoundAsync()
    {
        if (StorageProvider() is not { } provider)
        {
            return null;
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Choose a sound",
            AllowMultiple = false,
            FileTypeFilter = [new FilePickerFileType("WAV sounds") { Patterns = ["*.wav"] }],
        });
        return Paths(files).FirstOrDefault();
    }

    public async Task<string?> PickSettingsExportAsync(string? startFolder, string suggestedName)
    {
        if (StorageProvider() is not { } provider)
        {
            return null;
        }

        var file = await provider.SaveFilePickerAsync(new FilePickerSaveOptions
        {
            Title = "Export settings",
            SuggestedFileName = suggestedName,
            SuggestedStartLocation = await StartFolderAsync(provider, startFolder),
            DefaultExtension = "json",
            ShowOverwritePrompt = true,
            FileTypeChoices = [new FilePickerFileType("Seek and Decode settings") { Patterns = ["*.json"] }],
        });
        return file?.TryGetLocalPath();
    }

    public async Task<string?> PickSettingsImportAsync(string? startFolder)
    {
        if (StorageProvider() is not { } provider)
        {
            return null;
        }

        var files = await provider.OpenFilePickerAsync(new FilePickerOpenOptions
        {
            Title = "Import settings",
            AllowMultiple = false,
            SuggestedStartLocation = await StartFolderAsync(provider, startFolder),
            FileTypeFilter = [new FilePickerFileType("Seek and Decode settings") { Patterns = ["*.json"] }],
        });
        return Paths(files).FirstOrDefault();
    }

    /// <summary>The start folder of a dialog only when it answers quickly: an offline share must not hold the dialog (bug report 2026-11-16).</summary>
    private static async Task<IStorageFolder?> StartFolderAsync(IStorageProvider provider, string? folder)
    {
        if (string.IsNullOrWhiteSpace(folder))
        {
            return null;
        }

        try
        {
            return await Task.Run(() => Directory.Exists(folder)).WaitAsync(TimeSpan.FromSeconds(2))
                ? await provider.TryGetFolderFromPathAsync(folder)
                : null;
        }
        catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException or ArgumentException)
        {
            return null;
        }
    }

    private static List<string> Paths(IEnumerable<IStorageItem> items) =>
        [.. items.Select(i => i.TryGetLocalPath()).OfType<string>()];

    private static IStorageProvider? StorageProvider() =>
        Avalonia.Application.Current?.ApplicationLifetime is IClassicDesktopStyleApplicationLifetime { MainWindow: Window window }
            ? window.StorageProvider
            : null;
}
