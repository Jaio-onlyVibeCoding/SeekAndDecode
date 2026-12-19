using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Layout;
using Avalonia.Markup.Xaml;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.DependencyInjection;
using SeekAndDecode.App.Services;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App;

public partial class App : Application
{
    private ServiceProvider? _services;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        // Headless UI tests have no desktop lifetime: they build their own view models with fakes.
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            Start(desktop);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private void Start(IClassicDesktopStyleApplicationLifetime desktop)
    {
        IAppLog? log = null;
        try
        {
            _services = AppServices.Build(AppDataLocation.Default);
            log = _services.GetRequiredService<IAppLog>();

            // Handlers first, so anything failing during startup is logged; errors are shown once the window exists.
            var exceptions = _services.GetRequiredService<GlobalExceptionHandler>();
            exceptions.Install(Dispatcher.UIThread, includeProcessWideHandlers: true);
            log.Info($"Seek and Decode {AppInfo.Version} starting (OS {Environment.OSVersion.VersionString}, {Environment.ProcessorCount} cores), {SinceProcessStart()} after the process started.");

            var settings = _services.GetRequiredService<SettingsService>();
            log.Info($"Settings: {settings.Load().Source}.");

            var viewModel = _services.GetRequiredService<MainWindowViewModel>();
            exceptions.AttachPresenter(viewModel);
            desktop.MainWindow = new MainWindow(viewModel);
            desktop.MainWindow.Opened += (_, _) => log.Info($"Window open {SinceProcessStart()} after the process started.");

            // Exit is raised for every way the app ends (window closed, File > Exit, OS shutdown).
            desktop.Exit += (_, _) => OnExit(log, settings);

            // ffmpeg extraction + self-check run in the background: the window is usable immediately.
            var tools = _services.GetRequiredService<IToolsService>();
            _ = Task.Run(async () =>
            {
                try
                {
                    await tools.RefreshAsync(CancellationToken.None).ConfigureAwait(false);
                }
#pragma warning disable CA1031 // Last-resort guard: a failure here must be reported, never crash the app (spec/70)
                catch (Exception ex)
#pragma warning restore CA1031
                {
                    exceptions.Report(ex, "ffmpeg preparation");
                }
            });
        }
#pragma warning disable CA1031 // Startup must never end in a silent crash: log and show a minimal window instead (spec/70)
        catch (Exception ex)
#pragma warning restore CA1031
        {
            (log ?? new FileAppLog(AppDataLocation.Default.LogsFolder, new Infrastructure.IO.SystemClock())).Error("Startup failed.", ex);
            desktop.MainWindow = StartupErrorWindow(ex);
        }
    }

    /// <summary>How long Windows and .NET took before our first line, which a slow first start after a reboot needs to be told apart (spec/10).</summary>
    private static string SinceProcessStart()
    {
        using var process = System.Diagnostics.Process.GetCurrentProcess();
        return $"{(DateTime.Now - process.StartTime).TotalMilliseconds:0} ms";
    }

    private void OnExit(IAppLog log, SettingsService settings)
    {
        try
        {
            // Settings are small: the pending background saves finish in milliseconds; the bound only protects against a stuck disk.
            if (!settings.FlushAsync().Wait(TimeSpan.FromSeconds(5)))
            {
                log.Warn("Saving settings at exit did not finish within 5 s.");
            }
        }
        catch (AggregateException ex)
        {
            log.Error("Saving settings at exit failed.", ex);
        }

        try
        {
            // Also bounded: losing what is not saved yet only costs a new analysis
            if (_services?.GetService(typeof(SeekAndDecode.Infrastructure.Media.AnalysisCache)) is SeekAndDecode.Infrastructure.Media.AnalysisCache cache
                && !cache.FlushAsync().Wait(TimeSpan.FromSeconds(5)))
            {
                log.Warn("Saving the analysis cache at exit did not finish within 5 s.");
            }
        }
        catch (AggregateException ex)
        {
            log.Error("Saving the analysis cache at exit failed.", ex);
        }

        try
        {
            // Watch folders (spec/30): no more change events, the notification icon goes, their own cache is saved like the other one
            if (_services?.GetService(typeof(ViewModels.MainWindowViewModel)) is ViewModels.MainWindowViewModel main)
            {
                main.Files.StopWatchFolders();
            }

            if (_services?.GetService(typeof(Services.WatchServices)) is Services.WatchServices watch)
            {
                (watch.Notifier as IDisposable)?.Dispose();
                if (!watch.Cache.FlushAsync().Wait(TimeSpan.FromSeconds(5)))
                {
                    log.Warn("Saving the cache of the watched folders at exit did not finish within 5 s.");
                }
            }
        }
        catch (AggregateException ex)
        {
            log.Error("Saving the cache of the watched folders at exit failed.", ex);
        }

        try
        {
            // Conversions still running (the user chose "Cancel and exit", or Windows is shutting down) are cancelled and given a bounded
            // time to stop ffmpeg and delete their unfinished .part files; what is left is deleted by the journal at the next start.
            if (_services?.GetService(typeof(SeekAndDecode.Infrastructure.Conversion.RenderQueueService)) is SeekAndDecode.Infrastructure.Conversion.RenderQueueService queue
                && queue.State.IsActive)
            {
                queue.CancelAll();
                if (!queue.WhenIdleAsync(TimeSpan.FromSeconds(10)).Wait(TimeSpan.FromSeconds(11)))
                {
                    log.Warn("Stopping the conversions at exit did not finish within 10 s.");
                }
            }
        }
        catch (AggregateException ex)
        {
            log.Error("Stopping the conversions at exit failed.", ex);
        }

        log.Info("Seek and Decode exiting.");
        _services?.Dispose();
    }

    private static Window StartupErrorWindow(Exception ex) => new()
    {
        Title = "Seek and Decode",
        Width = 640,
        Height = 260,
        WindowStartupLocation = WindowStartupLocation.CenterScreen,
        Content = new StackPanel
        {
            Margin = new Thickness(24),
            Spacing = 12,
            Children =
            {
                new TextBlock { Text = "Seek and Decode could not start", FontSize = 20, FontWeight = FontWeight.SemiBold },
                new TextBlock { Text = ex.Message, TextWrapping = TextWrapping.Wrap },
                new TextBlock
                {
                    Text = $"Details were written to {AppDataLocation.Default.LogsFolder}.",
                    TextWrapping = TextWrapping.Wrap,
                    VerticalAlignment = VerticalAlignment.Bottom,
                },
            },
        },
    };
}
