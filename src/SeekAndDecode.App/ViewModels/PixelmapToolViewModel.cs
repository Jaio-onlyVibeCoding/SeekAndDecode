using System.Collections.ObjectModel;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Media.Immutable;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Frames;
using SeekAndDecode.Core.Pixelmap;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Pixelmap;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.ViewModels;

/// <summary>A problem with the inputs, shown under the preview.</summary>
public sealed record ProblemItem(string Message, bool IsError);

/// <summary>The answer to "the file exists" (Save All Displays, Save Projectors, Save Masks).</summary>
public enum ConflictAnswer
{
    Overwrite,
    Rename,
    Skip,
}

/// <summary>A PNG saved with another name because its own was taken: the file that exists and the name used.</summary>
public sealed record RenamedSave(string Taken, string Saved);

/// <summary>One file of a save: where it goes and how to make its PNG (run off the UI thread).</summary>
public sealed record PatternSaveFile(string Path, Func<PatternPng> Make);

/// <summary>
/// What the two Pixelmap Builder tools share (spec/55, spec/56): the preview scene and its background build, zoom, problems, the message line,
/// a Yes / No question, the Windows colour, save and folder dialogs, and saving PNGs (existing names, Allow overwriting files, the Render Queue,
/// progress, cancel, the "name was taken" panel).
/// </summary>
public abstract partial class PixelmapToolViewModel : ObservableObject
{
    /// <summary>The reason of a save that found the name taken with Allow overwriting files off (decisions R2-3, R3-1).</summary>
    public const string NotReplacedNote = "Existing files are never replaced. To replace them, turn on Settings > Storage > Allow overwriting files.";

    public const string InUseKeptNote = "A file used by the Render Queue is never replaced.";

    private CancellationTokenSource? _exportCancel;
    private TaskCompletionSource<ConflictAnswer>? _conflict;
    private Action? _confirmAction;
    private int _sceneVersion;
    private bool _sceneBuildRunning;
    private (int Version, Func<PatternScene> Build)? _pendingScene;

    protected PixelmapToolViewModel(SettingsService settings, IPatternExporter? exporter, PixelmapServices? services, IShellLauncher? shell, IAppLog log)
    {
        Settings = settings ?? throw new ArgumentNullException(nameof(settings));
        Exporter = exporter;
        Services = services;
        Shell = shell;
        Log = log ?? throw new ArgumentNullException(nameof(log));
    }

    protected SettingsService Settings { get; }

    protected IPatternExporter? Exporter { get; }

    protected PixelmapServices? Services { get; }

    protected IShellLauncher? Shell { get; }

    protected IAppLog Log { get; }

    /// <summary>"Display Builder" or "Screen Builder", for the log.</summary>
    protected abstract string ToolName { get; }

    /// <summary>A file read or written by the Render Queue, checked on the UI thread before each file is written: a saved PNG never replaces it.</summary>
    public Func<string, bool>? IsUsedByRenderQueue { get; set; }

    /// <summary>Called with each existing file a save replaced (the Files page analyses it again if it is listed).</summary>
    public Action<string>? FileReplaced { get; set; }

    public ObservableCollection<ProblemItem> Problems { get; } = [];

    public TimedNotice Notice { get; } = new();

    public static IBrush Swatch(string? hex) =>
        new ImmutableSolidColorBrush(PatternColor.TryParse(hex, out var c) ? Color.FromRgb(c.R, c.G, c.B) : Colors.Transparent);

    // ---- Preview ----

    /// <summary>The pattern in the preview; null while the inputs have an error.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasScene), nameof(ShowPreviewHint))]
    public partial PatternScene? Scene { get; protected set; }

    public bool HasScene => Scene is not null;

    /// <summary>The hint shows only when there is really nothing to see: not while a large pattern is still being built.</summary>
    public bool ShowPreviewHint => !HasScene && !IsBuildingScene;

    /// <summary>Preview zoom: Fit, or a scale with the wheel; shared with the preview control.</summary>
    [ObservableProperty]
    public partial FrameZoom Zoom { get; set; } = FrameZoom.Fit;

    /// <summary>True while a large pattern's scene is being built in the background.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport), nameof(ShowPreviewHint))]
    public partial bool IsBuildingScene { get; protected set; }

    [RelayCommand]
    private void ZoomFit() => Zoom = FrameZoom.Fit;

    [RelayCommand]
    private void ZoomOneToOne() => Zoom = FrameZoom.OneToOne;

    /// <summary>Shows a scene built on the UI thread (or none); a background build still running is forgotten.</summary>
    protected void ShowScene(PatternScene? scene)
    {
        ++_sceneVersion;
        _pendingScene = null;
        Scene = scene;
        IsBuildingScene = false;
    }

    /// <summary>Builds a large scene off the UI thread; the last picture stays meanwhile.</summary>
    protected void BuildSceneInBackground(Func<PatternScene> build)
    {
        var version = ++_sceneVersion;
        IsBuildingScene = true;
        StartSceneBuild(version, build);
    }

    /// <summary>
    /// One background scene build at a time: a value typed while one runs only replaces the waiting request, which starts when the running one ends,
    /// so fast typing on a large pattern never stacks builds (each can take half a second and hundreds of MB). Called and completed on the UI thread.
    /// </summary>
    private void StartSceneBuild(int version, Func<PatternScene> build)
    {
        if (_sceneBuildRunning)
        {
            _pendingScene = (version, build);
            return;
        }

        _sceneBuildRunning = true;
        _ = Task.Run(() =>
        {
            PatternScene? scene = null;
            try
            {
                scene = build();
            }
            catch (Exception ex)
            {
                Log.Error($"{ToolName}: building the preview failed.", ex);
            }

            Avalonia.Threading.Dispatcher.UIThread.Post(() =>
            {
                _sceneBuildRunning = false;
                if (version == _sceneVersion)
                {
                    Scene = scene;
                    IsBuildingScene = false;
                }

                if (_pendingScene is { } next)
                {
                    _pendingScene = null;
                    StartSceneBuild(next.Version, next.Build);
                }
            });
        });
    }

    // ---- Yes / No question ----

    /// <summary>A Yes / No question (Delete display).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsConfirming))]
    public partial string ConfirmQuestion { get; private set; } = "";

    public bool IsConfirming => ConfirmQuestion.Length > 0;

    protected void Ask(string question, Action yes)
    {
        ConfirmQuestion = question;
        _confirmAction = yes;
    }

    [RelayCommand]
    private void ConfirmYes()
    {
        var action = _confirmAction;
        ConfirmQuestion = "";
        _confirmAction = null;
        action?.Invoke();
    }

    [RelayCommand]
    private void ConfirmNo()
    {
        ConfirmQuestion = "";
        _confirmAction = null;
    }

    // ---- Colours (the Windows colour dialog, decision M5b-4) ----

    /// <summary>Opens the colour dialog; its 16 custom colours are kept in settings. Null on Cancel.</summary>
    protected async Task<string?> PickColorAsync(string initial)
    {
        if (Services is null)
        {
            return null;
        }

        try
        {
            var (color, custom) = await Services.Dialogs.PickColorAsync(initial, Settings.Current.MapBuilder.CustomColors);
            if (custom.Count > 0)
            {
                Settings.Update(s => s with { MapBuilder = s.MapBuilder with { CustomColors = [.. custom] } });
            }

            return color;
        }
        catch (Exception ex)
        {
            Log.Error($"{ToolName}: the colour dialog failed.", ex);
            Notice.Show("The colour dialog could not open: " + ex.Message, NoticeKind.Error);
            return null;
        }
    }

    // ---- Export ----

    /// <summary>
    /// The warning above the preview after a save whose name was taken (decision R3-1): which file exists, the name used instead, the folder
    /// apart and the reason. It stays until Close or the next save.
    /// </summary>
    public ObservableCollection<RenamedSave> RenamedSaves { get; } = [];

    [ObservableProperty]
    public partial string RenamedSavesTitle { get; private set; } = "";

    [ObservableProperty]
    public partial string RenamedSavesFolder { get; private set; } = "";

    [ObservableProperty]
    public partial string RenamedSavesReason { get; private set; } = "";

    [ObservableProperty]
    public partial bool HasRenamedSaves { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CanExport))]
    public partial bool IsExporting { get; private set; }

    [ObservableProperty]
    public partial double ExportProgress { get; private set; }

    [ObservableProperty]
    public partial string ExportStatus { get; private set; } = "";

    /// <summary>The name asked about when the file exists (Overwrite / Rename / Skip).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsAskingConflict))]
    public partial string ConflictQuestion { get; private set; } = "";

    public bool IsAskingConflict => ConflictQuestion.Length > 0;

    /// <summary>Overwrite is shown only with Settings > Storage > Allow overwriting files on (decision R2-3).</summary>
    [ObservableProperty]
    public partial bool IsOverwriteOffered { get; private set; }

    [ObservableProperty]
    public partial bool ApplyToAll { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasLastExport))]
    public partial string LastExportFile { get; private set; } = "";

    public bool HasLastExport => LastExportFile.Length > 0;

    /// <summary>Nothing running.</summary>
    public bool CanExport => !IsExporting && !IsBuildingScene;

    /// <summary>Called when <see cref="CanExport"/> may have changed: the tool refreshes its save commands.</summary>
    protected virtual void OnExportStateChanged()
    {
    }

    partial void OnIsExportingChanged(bool value) => OnExportStateChanged();

    partial void OnIsBuildingSceneChanged(bool value) => OnExportStateChanged();

    private void ShowRenamedSaves(List<RenamedSave> renamed, string folder, string reason)
    {
        RenamedSaves.Clear();
        foreach (var r in renamed)
        {
            RenamedSaves.Add(r);
        }

        RenamedSavesTitle = renamed.Count == 1 ? $"Saved as {renamed[0].Saved}: the name was taken" : $"{renamed.Count} PNGs saved with a new name: the names were taken";
        RenamedSavesFolder = folder;
        RenamedSavesReason = reason;
        HasRenamedSaves = renamed.Count > 0;
    }

    [RelayCommand]
    private void CloseRenamedSaves()
    {
        HasRenamedSaves = false;
        RenamedSaves.Clear();
    }

    /// <summary>The Windows save dialog for one PNG (".png" added when missing); the folder is remembered. Null on Cancel.</summary>
    protected async Task<string?> SaveDialog(string title, string suggested)
    {
        if (Services is null)
        {
            return null;
        }

        try
        {
            // Windows asks "replace?" only when replacing is allowed; otherwise a taken name gets a number (decision R2-3)
            var path = await Services.Dialogs.SavePngAsync(title, suggested, Settings.Current.MapBuilder.ExportFolder, Settings.Current.AllowOverwritingFiles);
            if (string.IsNullOrEmpty(path))
            {
                return null;
            }

            if (!path.EndsWith(".png", StringComparison.OrdinalIgnoreCase))
            {
                path += ".png";
            }

            RememberFolder(Path.GetDirectoryName(path));
            return path;
        }
        catch (Exception ex)
        {
            Log.Error($"{ToolName}: the save dialog failed.", ex);
            Notice.Show("The save dialog could not open: " + ex.Message, NoticeKind.Error);
            return null;
        }
    }

    /// <summary>The Windows folder dialog; the folder is remembered. Null on Cancel.</summary>
    protected async Task<string?> FolderDialog(string title)
    {
        if (Services is null)
        {
            return null;
        }

        try
        {
            var folder = await Services.Dialogs.PickFolderAsync(title, Settings.Current.MapBuilder.ExportFolder);
            if (string.IsNullOrEmpty(folder))
            {
                return null;
            }

            RememberFolder(folder);
            return folder;
        }
        catch (Exception ex)
        {
            Log.Error($"{ToolName}: the folder dialog failed.", ex);
            Notice.Show("The folder dialog could not open: " + ex.Message, NoticeKind.Error);
            return null;
        }
    }

    private void RememberFolder(string? folder)
    {
        if (!string.IsNullOrEmpty(folder))
        {
            Settings.Update(s => s with { MapBuilder = s.MapBuilder with { ExportFolder = folder } });
        }
    }

    /// <summary>
    /// Writes the files one after the other. An existing file is replaced only with Settings > Storage > Allow overwriting files on (decision
    /// R2-3): from the save dialog Windows has already asked about replacing (<paramref name="askConflicts"/> false); a save to a folder asks
    /// Overwrite / Rename / Skip for each existing file, with Apply to all (only Rename / Skip with the setting off). With the setting off a
    /// taken name from the save dialog gets a number; a file used by the Render Queue is never replaced.
    /// </summary>
    protected async Task ExportFiles(IReadOnlyList<PatternSaveFile> files, bool askConflicts)
    {
        ArgumentNullException.ThrowIfNull(files);
        if (Exporter is null || IsExporting || files.Count == 0)
        {
            return;
        }

        IsExporting = true;
        ExportProgress = 0;
        ApplyToAll = false;
        ExportStatus = "Checking the folder...";
        using var cancel = new CancellationTokenSource();
        _exportCancel = cancel;
        var saved = new List<string>();
        var skipped = 0;
        var numbered = 0;
        var keptInUse = 0;
        var renamed = new List<RenamedSave>();
        CloseRenamedSaves();
        var allow = Settings.Current.AllowOverwritingFiles;
        ConflictAnswer? forAll = null;
        try
        {
            if (!await Exporter.CanWriteAsync(Path.GetDirectoryName(files[0].Path) ?? "", cancel.Token))
            {
                Notice.Show("This folder cannot be written to. Choose another folder.", NoticeKind.Error);
                return;
            }

            for (var i = 0; i < files.Count; i++)
            {
                cancel.Token.ThrowIfCancellationRequested();
                var path = files[i].Path;
                var overwrite = false;
                var inUse = false;
                if (await Exporter.ExistsAsync(path, cancel.Token))
                {
                    if (askConflicts)
                    {
                        var answer = forAll ?? await AskConflict(Path.GetFileName(path), allow);
                        if (ApplyToAll)
                        {
                            forAll = answer;
                        }

                        if (answer == ConflictAnswer.Skip)
                        {
                            skipped++;
                            continue;
                        }

                        overwrite = answer == ConflictAnswer.Overwrite && allow;
                    }
                    else
                    {
                        overwrite = allow;
                        numbered += allow ? 0 : 1;
                    }

                    if (overwrite && IsUsedByRenderQueue?.Invoke(path) == true)
                    {
                        overwrite = false;
                        keptInUse++;
                        inUse = true;
                    }

                    if (!overwrite)
                    {
                        var taken = path;
                        path = await Exporter.FreeNameAsync(path, cancel.Token);
                        if (!askConflicts || inUse)
                        {
                            // Not the user's Rename: the warning panel says why the name changed (decision R3-1)
                            renamed.Add(new RenamedSave(Path.GetFileName(taken), Path.GetFileName(path)));
                        }
                    }
                }

                var name = Path.GetFileName(path);
                var prefix = files.Count > 1 ? string.Create(CultureInfo.InvariantCulture, $"{i + 1} of {files.Count}: ") : "";
                ExportStatus = $"{prefix}preparing {name}...";
                var png = await Task.Run(files[i].Make, cancel.Token);
                var step = i;
                var progress = new Progress<double>(p =>
                {
                    ExportProgress = (step + p) * 100 / files.Count;
                    ExportStatus = string.Create(CultureInfo.InvariantCulture, $"{prefix}saving {name}... {p * 100:0}%");
                });
                var result = await Exporter.ExportAsync(png, path, overwrite, progress, cancel.Token);
                if (result.Succeeded)
                {
                    saved.Add(result.File!);
                    LastExportFile = result.File!;
                    if (overwrite)
                    {
                        FileReplaced?.Invoke(result.File!);
                    }
                }
                else if (result.Canceled)
                {
                    throw new OperationCanceledException();
                }
                else
                {
                    Notice.Show($"Saving {name} failed: {result.Error}", NoticeKind.Error);
                    return;
                }
            }

            ShowRenamedSaves(renamed, Path.GetDirectoryName(files[0].Path) ?? "", keptInUse > 0 && numbered == 0 ? InUseKeptNote : NotReplacedNote);
            var skippedText = (skipped == 0 ? "" : $" {skipped} skipped: the existing files were not touched.")
                + (renamed.Count == 0 ? "" : " The name was taken: see the message above the preview.");
            if (saved.Count == 0)
            {
                Notice.Show(("Nothing saved." + skippedText).Trim(), NoticeKind.Info);
            }
            else
            {
                Notice.Show(saved.Count == 1 ? $"Saved {Path.GetFileName(saved[0])}.{skippedText}" : $"Saved {saved.Count} files.{skippedText}", NoticeKind.Success);
            }
        }
        catch (OperationCanceledException)
        {
            Notice.Show(saved.Count == 0 ? "Saving canceled: no file was left." : $"Saving canceled after {saved.Count} file(s); no partial file was left.", NoticeKind.Info);
        }
        catch (Exception ex)
        {
            Log.Error($"{ToolName}: saving failed.", ex);
            Notice.Show("Saving failed: " + ex.Message, NoticeKind.Error);
        }
        finally
        {
            _conflict?.TrySetResult(ConflictAnswer.Skip);
            _conflict = null;
            ConflictQuestion = "";
            _exportCancel = null;
            IsExporting = false;
            ExportStatus = "";
        }
    }

    private Task<ConflictAnswer> AskConflict(string name, bool overwriteAllowed)
    {
        _conflict = new TaskCompletionSource<ConflictAnswer>(TaskCreationOptions.RunContinuationsAsynchronously);
        IsOverwriteOffered = overwriteAllowed;
        ConflictQuestion = overwriteAllowed
            ? $"\"{name}\" already exists in this folder. Overwrite deletes it for good."
            : $"\"{name}\" already exists in this folder. To be able to replace it, turn on Settings > Storage > Allow overwriting files.";
        ExportStatus = "Waiting for your choice...";
        return _conflict.Task;
    }

    private void Answer(ConflictAnswer answer)
    {
        ConflictQuestion = "";
        var tcs = _conflict;
        _conflict = null;
        tcs?.TrySetResult(answer);
    }

    [RelayCommand]
    private void ConflictOverwrite() => Answer(ConflictAnswer.Overwrite);

    [RelayCommand]
    private void ConflictRename() => Answer(ConflictAnswer.Rename);

    [RelayCommand]
    private void ConflictSkip() => Answer(ConflictAnswer.Skip);

    [RelayCommand]
    private void CancelExport()
    {
        _exportCancel?.Cancel();
        Answer(ConflictAnswer.Skip);
    }

    [RelayCommand]
    private void ShowExportInFolder()
    {
        if (HasLastExport)
        {
            Shell?.ShowFileInExplorer(LastExportFile);
        }
    }
}
