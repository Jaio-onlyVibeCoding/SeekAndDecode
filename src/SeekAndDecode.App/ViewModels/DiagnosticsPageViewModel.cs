using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.Settings;
using SeekAndDecode.Infrastructure.Shell;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.App.ViewModels;

public enum DiagnosticStatus
{
    Info,
    Ok,
    Warning,
    Error,
}

public sealed record DiagnosticRow(string Label, string Value, DiagnosticStatus Status)
{
    /// <summary>Plain information rows (version, folders) have no status dot.</summary>
    public bool HasStatus => Status != DiagnosticStatus.Info;

    public bool IsOk => Status == DiagnosticStatus.Ok;

    public bool IsWarning => Status == DiagnosticStatus.Warning;

    public bool IsError => Status == DiagnosticStatus.Error;
}

/// <summary>Help > Diagnostics (spec/70): versions, self-check results, folders.</summary>
public sealed partial class DiagnosticsPageViewModel : PageViewModel
{
    private readonly IToolsService _tools;
    private readonly SettingsService _settings;
    private readonly AppDataLocation _location;
    private readonly IShellLauncher _shell;

    public DiagnosticsPageViewModel(IToolsService tools, SettingsService settings, AppDataLocation location, IShellLauncher shell)
    {
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _location = location ?? throw new ArgumentNullException(nameof(location));
        _shell = shell ?? throw new ArgumentNullException(nameof(shell));
        _tools.StateChanged += (_, _) => Dispatcher.UIThread.Post(Rebuild);
        Rebuild();
    }

    public override string Title => "Diagnostics";

    public ObservableCollection<DiagnosticRow> Rows { get; } = [];

    public ObservableCollection<string> Problems { get; } = [];

    [ObservableProperty]
    public partial bool HasProblems { get; set; }

    [ObservableProperty]
    public partial bool IsChecking { get; set; }

    [RelayCommand(AllowConcurrentExecutions = false)]
    private async Task RunSelfCheckAsync() => await _tools.RefreshAsync(CancellationToken.None).ConfigureAwait(true);

    [RelayCommand]
    private void OpenLogsFolder() => _shell.OpenFolder(_location.LogsFolder);

    [RelayCommand]
    private void OpenDataFolder() => _shell.OpenFolder(_location.Root);

    private void Rebuild()
    {
        var state = _tools.State;
        IsChecking = state.Phase == ToolsPhase.Preparing;
        Rows.Clear();
        Rows.Add(new DiagnosticRow("App version", AppInfo.Version, DiagnosticStatus.Info));
        Rows.Add(new DiagnosticRow("Data folder", _location.Root, DiagnosticStatus.Info));
        Rows.Add(new DiagnosticRow("Logs folder", _location.LogsFolder, DiagnosticStatus.Info));
        Rows.Add(SettingsRow());

        if (state.Phase == ToolsPhase.Preparing)
        {
            Rows.Add(new DiagnosticRow("ffmpeg", "Preparing and checking...", DiagnosticStatus.Info));
        }
        else
        {
            AddToolRows(state);
        }

        Problems.Clear();
        foreach (var problem in state.Report?.Problems ?? (state.Preparation?.Error is { } error ? [error] : []))
        {
            Problems.Add(problem);
        }

        HasProblems = Problems.Count > 0;
    }

    private void AddToolRows(ToolsState state)
    {
        var preparation = state.Preparation;
        var origin = preparation?.Origin switch
        {
            ToolOrigin.ExtractedNow => "extracted at this start",
            ToolOrigin.AlreadyExtracted => "embedded, already extracted",
            ToolOrigin.DevelopmentFolder => "development copy",
            _ => "not available",
        };
        Rows.Add(new DiagnosticRow("ffmpeg folder", preparation?.Paths is { } paths ? $"{paths.Folder} ({origin})" : origin,
            preparation?.Succeeded == true ? DiagnosticStatus.Ok : DiagnosticStatus.Error));

        var report = state.Report;
        if (report is null)
        {
            return;
        }

        Rows.Add(Check("ffmpeg version", report.FfmpegVersion));
        Rows.Add(Check("ffprobe version", report.FfprobeVersion));
        Rows.Add(new DiagnosticRow("HAP encoder", report.HapEncoder ? "available" : "missing", report.HapEncoder ? DiagnosticStatus.Ok : DiagnosticStatus.Error));
        Rows.Add(new DiagnosticRow("Snappy (HAP chunks)", report.Snappy ? "available" : "missing", report.Snappy ? DiagnosticStatus.Ok : DiagnosticStatus.Error));
        Rows.Add(new DiagnosticRow("mpv (default player)", report.PlayerPresent ? "available" : "missing", report.PlayerPresent ? DiagnosticStatus.Ok : DiagnosticStatus.Warning));
        Rows.Add(new DiagnosticRow("MediaInfo (bundled)", report.MediaInfoPresent ? "available" : "missing", report.MediaInfoPresent ? DiagnosticStatus.Ok : DiagnosticStatus.Warning));
    }

    private static DiagnosticRow Check(string label, string? version) =>
        new(label, version ?? "not reported", version is null ? DiagnosticStatus.Error : DiagnosticStatus.Ok);

    private DiagnosticRow SettingsRow() => _settings.LoadResult.Source switch
    {
        SettingsSource.Main => new("Settings", "loaded", DiagnosticStatus.Ok),
        SettingsSource.FirstRun => new("Settings", "defaults (first run)", DiagnosticStatus.Ok),
        SettingsSource.Backup => new("Settings", "restored from the backup copy", DiagnosticStatus.Warning),
        SettingsSource.DefaultsAfterError => new("Settings", "defaults (the settings files were damaged)", DiagnosticStatus.Warning),
        SettingsSource.DefaultsUnavailable => new("Settings", "defaults for this session (the settings could not be read; nothing is saved)", DiagnosticStatus.Warning),
        _ => new("Settings", "defaults (the file comes from a newer version and is not changed)", DiagnosticStatus.Warning),
    };
}
