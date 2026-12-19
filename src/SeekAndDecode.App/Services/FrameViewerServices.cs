using Avalonia.Controls;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Infrastructure.Frames;

namespace SeekAndDecode.App.Services;

/// <summary>What the Frame viewer needs from the outside world (spec/50).</summary>
public sealed record FrameViewerServices(IFrameService Frames, IFrameExporter Exporter, IFrameViewerPresenter Presenter);

/// <summary>Shows the one Frame viewer window (decision M4b-3).</summary>
public interface IFrameViewerPresenter
{
    /// <summary>Opens the window, or brings it to the front when it is open.</summary>
    void Show(FrameViewerViewModel viewModel);

    /// <summary>The window, while it is open (tests, screenshots).</summary>
    Window? Window { get; }

    /// <summary>Brings the main window to the front, over the viewer (View on list, decision M4b-11).</summary>
    void ShowMainWindow();
}

/// <summary>
/// The Frame viewer in its own window, not owned by the main window so it can stay on another screen. Closing it closes the files
/// and ends their ffmpeg processes; the view model stays for the next opening.
/// </summary>
public sealed class FrameViewerPresenter : IFrameViewerPresenter
{
    private Views.FrameViewerWindow? _window;

    public Window? Window => _window;

    /// <summary>The main window of the app; tests give their own.</summary>
    public Func<Window?> MainWindow { get; set; } = () =>
        (Avalonia.Application.Current?.ApplicationLifetime as Avalonia.Controls.ApplicationLifetimes.IClassicDesktopStyleApplicationLifetime)?.MainWindow;

    /// <summary>How many times the main window was brought to the front (tests).</summary>
    public int MainWindowShown { get; private set; }

    public void ShowMainWindow()
    {
        if (MainWindow() is not { } main)
        {
            return;
        }

        if (main.WindowState == WindowState.Minimized)
        {
            main.WindowState = WindowState.Normal;
        }

        main.Activate();
        MainWindowShown++;
    }

    public void Show(FrameViewerViewModel viewModel)
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        if (_window is { } open)
        {
            if (open.WindowState == WindowState.Minimized)
            {
                open.WindowState = WindowState.Normal;
            }

            open.Activate();
            return;
        }

        var window = new Views.FrameViewerWindow(viewModel);
        window.Closed += (_, _) =>
        {
            if (ReferenceEquals(_window, window))
            {
                _window = null;
            }

            viewModel.CloseFiles();
        };
        _window = window;
        window.Show();
    }
}
