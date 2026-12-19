using Avalonia.Threading;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.App.Services;

/// <summary>
/// spec/70: unhandled exceptions on the UI thread, in tasks and in the AppDomain are logged; UI-thread and task exceptions
/// are shown to the user and the app keeps running. An AppDomain-level exception cannot be stopped: it is logged before the process ends.
/// </summary>
public sealed class GlobalExceptionHandler : IDisposable
{
    private readonly IAppLog _log;
    private IErrorPresenter? _presenter;
    private Dispatcher? _dispatcher;
    private bool _processWide;

    public GlobalExceptionHandler(IAppLog log) => _log = log ?? throw new ArgumentNullException(nameof(log));

    /// <summary>Errors are only logged until the main window can show them.</summary>
    public void AttachPresenter(IErrorPresenter presenter) => _presenter = presenter ?? throw new ArgumentNullException(nameof(presenter));

    public void Install(Dispatcher dispatcher, bool includeProcessWideHandlers)
    {
        _dispatcher = dispatcher ?? throw new ArgumentNullException(nameof(dispatcher));
        _dispatcher.UnhandledException += OnDispatcherUnhandledException;
        _processWide = includeProcessWideHandlers;
        if (_processWide)
        {
            AppDomain.CurrentDomain.UnhandledException += OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;
        }
    }

    public void Dispose()
    {
        if (_dispatcher is not null)
        {
            _dispatcher.UnhandledException -= OnDispatcherUnhandledException;
        }

        if (_processWide)
        {
            AppDomain.CurrentDomain.UnhandledException -= OnAppDomainUnhandledException;
            TaskScheduler.UnobservedTaskException -= OnUnobservedTaskException;
        }
    }

    /// <summary>Logs and shows an exception (also used for failures caught in background operations).</summary>
    public void Report(Exception exception, string source)
    {
        ArgumentNullException.ThrowIfNull(exception);
        _log.Error($"Unhandled exception ({source}).", exception);
        var message = $"{exception.Message}{Environment.NewLine}{Environment.NewLine}The app keeps running. The details were written to the log.";
        var presenter = _presenter;
        if (presenter is null)
        {
            return;
        }

        if (_dispatcher is null || _dispatcher.CheckAccess())
        {
            presenter.ShowError("Something went wrong", message);
        }
        else
        {
            _dispatcher.Post(() => presenter.ShowError("Something went wrong", message));
        }
    }

    private void OnDispatcherUnhandledException(object? sender, DispatcherUnhandledExceptionEventArgs e)
    {
        e.Handled = true;
        Report(e.Exception, "UI thread");
    }

    private void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
    {
        e.SetObserved();
        Report(e.Exception, "background task");
    }

    private void OnAppDomainUnhandledException(object? sender, UnhandledExceptionEventArgs e) =>
        _log.Error($"Fatal unhandled exception (terminating: {e.IsTerminating}).", e.ExceptionObject as Exception);
}
