using Microsoft.Extensions.DependencyInjection;
using SeekAndDecode.App.Theme;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Network;
using SeekAndDecode.Infrastructure.Processes;
using SeekAndDecode.Infrastructure.Settings;
using SeekAndDecode.Infrastructure.Shell;
using SeekAndDecode.Infrastructure.Tools;

namespace SeekAndDecode.App.Services;

/// <summary>Composition root: the only place that knows the concrete implementations (spec/10).</summary>
public static class AppServices
{
    public static ServiceProvider Build(AppDataLocation location)
    {
        ArgumentNullException.ThrowIfNull(location);
        var services = new ServiceCollection();
        services.AddSingleton(location);
        services.AddSingleton<IFileSystem, PhysicalFileSystem>();
        services.AddSingleton<IClock, SystemClock>();
        services.AddSingleton(sp => new FileAppLog(location.LogsFolder, sp.GetRequiredService<IClock>()));
        services.AddSingleton<IAppLog>(sp => sp.GetRequiredService<FileAppLog>());
        services.AddSingleton<ILogFeed>(sp => sp.GetRequiredService<FileAppLog>());
        services.AddSingleton<SettingsStore>();
        services.AddSingleton<SettingsService>();
        services.AddSingleton<IProcessRunner, ProcessRunner>();
        services.AddSingleton<IToolPayloadSource, EmbeddedToolPayloadSource>();
        services.AddSingleton(sp => new ToolProvisioner(
            location, sp.GetRequiredService<IFileSystem>(), sp.GetRequiredService<IAppLog>(),
            sp.GetRequiredService<IToolPayloadSource>(), DevelopmentTools.FindFolder()));
        services.AddSingleton<ToolSelfCheck>();
        services.AddSingleton<IToolsService, ToolsService>();
        services.AddSingleton<IShellLauncher, ShellLauncher>();
        services.AddSingleton<IExternalToolDetector>(sp => new ExternalToolDetector(location.PlayerFolder, sp.GetRequiredService<IAppLog>()));
        services.AddSingleton(sp => new ExternalToolsService(sp.GetRequiredService<SettingsService>(), sp.GetRequiredService<IToolsService>(), sp.GetRequiredService<IExternalToolDetector>(), sp.GetRequiredService<IAppLog>()));
        services.AddSingleton<ISidebarArtRasterizer, SkiaSidebarArtRasterizer>();
        services.AddSingleton<PlatformAccentColorSource>();
        services.AddSingleton<IThemeColorSource>(sp => new SettingsThemeColorSource(sp.GetRequiredService<SettingsService>(), sp.GetRequiredService<PlatformAccentColorSource>()));
        services.AddSingleton(SidebarThemeOptions.ForThisRun());
        services.AddSingleton<SidebarThemeService>();
        services.AddSingleton<IDirectoryLister, PhysicalDirectoryLister>();
        services.AddSingleton<IImportPicker, AvaloniaImportPicker>();
        services.AddSingleton<IRejectedExportTarget, FileRejectedExportTarget>();
        services.AddSingleton<INetworkCredentialStore, WindowsCredentialStore>();
        services.AddSingleton<INetworkConnector, WindowsNetworkConnector>();
        services.AddSingleton<IOwnerWindow, MainOwnerWindow>();
        services.AddSingleton<NetworkSharesService>();
        services.AddSingleton<IFileRenamer, FileRenamer>();
        services.AddSingleton<IFileTransfer>(sp => new FileTransfer(sp.GetRequiredService<IFileSystem>(), sp.GetRequiredService<IAppLog>()));
        services.AddSingleton<SeekAndDecode.Infrastructure.Sound.ISoundPlayer, SeekAndDecode.Infrastructure.Sound.WindowsSoundPlayer>();
        services.AddSingleton(sp => new SeekAndDecode.Infrastructure.Media.AnalysisCache(
            location.AnalysisCacheFile, sp.GetRequiredService<IAppLog>(), () => sp.GetRequiredService<SettingsService>().Current.SaveAnalysisCache));
        // Watch folders (spec/30): their own analysis cache, Windows change events, notifications
        services.AddSingleton(sp => new WatchServices(
            new FileSystemFolderWatcher(), new PhysicalFileStateReader(), new SeekAndDecode.Infrastructure.Shell.TrayNotifier(sp.GetRequiredService<IAppLog>()),
            new SeekAndDecode.Infrastructure.Media.WindowsNetworkPathDetector(),
            new SeekAndDecode.Infrastructure.Media.AnalysisCache(location.WatchCacheFile, sp.GetRequiredService<IAppLog>(), () => sp.GetRequiredService<SettingsService>().Current.Watch.KeepAnalysis),
            new SeekAndDecode.Core.Listing.WatchCoverage(),
            () => Avalonia.Application.Current?.ApplicationLifetime is Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime { MainWindow.IsActive: true },
            () => DateTime.UtcNow,
            new WatchLogStore(location.WatchLogFile, sp.GetRequiredService<IAppLog>())));
        services.AddSingleton<SeekAndDecode.Infrastructure.Media.IMediaProber>(sp =>
        {
            var tools = sp.GetRequiredService<IToolsService>();
            var watch = sp.GetRequiredService<WatchServices>();
            return new SeekAndDecode.Infrastructure.Media.FfprobeMediaProber(sp.GetRequiredService<IProcessRunner>(), tools.WaitForPathsAsync, sp.GetRequiredService<IAppLog>(), sp.GetRequiredService<SeekAndDecode.Infrastructure.Media.AnalysisCache>(),
                watch.Cache, watch.Coverage.Covers);
        });
        services.AddSingleton<SeekAndDecode.Infrastructure.Media.INetworkPathDetector, SeekAndDecode.Infrastructure.Media.WindowsNetworkPathDetector>();
        services.AddSingleton(sp => new SeekAndDecode.Infrastructure.Media.MediaProbeScheduler(
            sp.GetRequiredService<SeekAndDecode.Infrastructure.Media.IMediaProber>(), sp.GetRequiredService<SeekAndDecode.Infrastructure.Media.INetworkPathDetector>(), networkTimeout: () => sp.GetRequiredService<SettingsService>().Current.NetworkShares.ForcedAnalysisTimeout));
        services.AddSingleton<SeekAndDecode.Infrastructure.BugReports.IBugReportStore, SeekAndDecode.Infrastructure.BugReports.BugReportStore>();
        services.AddSingleton<SeekAndDecode.Infrastructure.Ltc.ILtcFileReader>(sp => new SeekAndDecode.Infrastructure.Ltc.LtcFileReader(
            sp.GetRequiredService<IProcessRunner>(), sp.GetRequiredService<IToolsService>().WaitForPathsAsync, sp.GetRequiredService<IAppLog>()));
        services.AddSingleton(sp =>
        {
            var tools = sp.GetRequiredService<IToolsService>();
            var runner = sp.GetRequiredService<IProcessRunner>();
            var log = sp.GetRequiredService<IAppLog>();
            return new FrameViewerServices(
                new SeekAndDecode.Infrastructure.Frames.FfmpegFrameService(runner, tools.WaitForPathsAsync, log),
                new SeekAndDecode.Infrastructure.Frames.FfmpegFrameExporter(runner, tools.WaitForPathsAsync, log),
                new FrameViewerPresenter());
        });
        services.AddSingleton(sp =>
        {
            // The Render Queue (spec/60): the partial outputs of a run that crashed are deleted at start, off the UI thread.
            var tools = sp.GetRequiredService<IToolsService>();
            var log = sp.GetRequiredService<IAppLog>();
            var files = sp.GetRequiredService<IFileSystem>();
            var journal = new SeekAndDecode.Infrastructure.Conversion.PartialOutputJournal(location.PartialOutputsJournal, files, log);
            _ = Task.Run(journal.CleanLeftovers);

            // The output is checked with its own ffprobe, without the saved analysis results.
            var verifier = new SeekAndDecode.Infrastructure.Media.FfprobeMediaProber(sp.GetRequiredService<IProcessRunner>(), tools.WaitForPathsAsync, log);
            var runner = new SeekAndDecode.Infrastructure.Conversion.FfmpegConversionRunner(tools.WaitForPathsAsync, files, new WindowsDiskSpace(), verifier, journal, log,
                () => sp.GetRequiredService<SettingsService>().Current.AllowOverwritingFiles);

            // Timecoder jobs (spec/58) run in the same queue with the same output rules.
            var timecode = new SeekAndDecode.Infrastructure.Conversion.LtcJobRunner(files, new WindowsDiskSpace(), journal, log, sp.GetRequiredService<IClock>(),
                () => sp.GetRequiredService<SettingsService>().Current.AllowOverwritingFiles);

            // Slideshow Builder (spec/57) and Cutter (spec/59) exports: ffmpeg steps like a conversion.
            var slideshow = new SeekAndDecode.Infrastructure.Conversion.StepJobRunner(tools.WaitForPathsAsync, files, new WindowsDiskSpace(), verifier, journal, log,
                () => sp.GetRequiredService<SettingsService>().Current.AllowOverwritingFiles);
            return new SeekAndDecode.Infrastructure.Conversion.RenderQueueService([runner, timecode, slideshow], sp.GetRequiredService<IClock>(), log, new SeekAndDecode.Infrastructure.Conversion.WindowsKeepAwake());
        });
        services.AddSingleton(sp => new FilesPageServices(
            sp.GetRequiredService<IDirectoryLister>(), sp.GetRequiredService<IImportPicker>(), sp.GetRequiredService<NetworkSharesService>(),
            sp.GetRequiredService<IFileRenamer>(), sp.GetRequiredService<SeekAndDecode.Infrastructure.Shell.IShellLauncher>(),
            sp.GetRequiredService<SeekAndDecode.Infrastructure.Media.MediaProbeScheduler>(), sp.GetRequiredService<SeekAndDecode.Infrastructure.Media.AnalysisCache>(), sp.GetRequiredService<IRejectedExportTarget>(), sp.GetRequiredService<ExternalToolsService>(), sp.GetRequiredService<FrameViewerServices>(),
            sp.GetRequiredService<SeekAndDecode.Infrastructure.Conversion.RenderQueueService>(), Sounds: sp.GetRequiredService<SeekAndDecode.Infrastructure.Sound.ISoundPlayer>(),
            PatternExporter: new SeekAndDecode.Infrastructure.Pixelmap.PatternFileExporter(sp.GetRequiredService<IFileSystem>(), new WindowsDiskSpace(), sp.GetRequiredService<IAppLog>()),
            Pixelmap: new PixelmapServices(new WindowsPixelmapDialogs(), new SkiaLogoLoader(), SkiaGlyphSource.Instance),
            Watch: sp.GetRequiredService<WatchServices>(), Transfer: sp.GetRequiredService<IFileTransfer>(),
            LtcReader: sp.GetRequiredService<SeekAndDecode.Infrastructure.Ltc.ILtcFileReader>(),
            Waveform: new SeekAndDecode.Infrastructure.Media.FfmpegWaveformReader(sp.GetRequiredService<IToolsService>().WaitForPathsAsync, sp.GetRequiredService<IAppLog>()),
            Scrubber: new SeekAndDecode.Infrastructure.Sound.WinmmAudioScrubber(sp.GetRequiredService<IToolsService>().WaitForPathsAsync, sp.GetRequiredService<IAppLog>()),
            SettingsTransfer: new SettingsTransferServices(
                new SeekAndDecode.Infrastructure.Settings.SettingsTransferFile(sp.GetRequiredService<IFileSystem>(), sp.GetRequiredService<IAppLog>()),
                new SeekAndDecode.Infrastructure.Settings.SettingsPathChecker(sp.GetRequiredService<IFileSystem>()),
                SeekAndDecode.Infrastructure.Settings.SettingsTransferFile.ExeFolder),
            // The minigame runs in a child process of this same exe (spec/90, decision M6-8); no host while the feature is off (decision M6-12)
            Minigame: !SeekAndDecode.Core.Minigame.MinigameFeature.Enabled ? null : () => new SeekAndDecode.Infrastructure.Minigame.ChildProcessMinigameHost(Environment.ProcessPath ?? "SeekAndDecode.exe")
            {
                NamedExeFolder = location.MinigameFolder,
            }));
        services.AddSingleton<MainWindowViewModel>();
        services.AddSingleton<GlobalExceptionHandler>();
        return services.BuildServiceProvider(new ServiceProviderOptions { ValidateOnBuild = true, ValidateScopes = true });
    }
}
