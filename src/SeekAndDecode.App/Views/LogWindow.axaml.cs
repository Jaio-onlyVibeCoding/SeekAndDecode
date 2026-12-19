using Avalonia;
using Avalonia.Controls;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App.Views;

/// <summary>
/// The Log panel in its own window (spec/70 "Log panel"), not owned by the main window so it can stay on another screen. Its X closes
/// the log; size and place are remembered. The main window closes it when the log is closed, attached again, or the app ends.
/// </summary>
public partial class LogWindow : Window
{
    private readonly LogPanelViewModel? _viewModel;
    private bool _closingByApp;
    private bool _closing;

    /// <summary>Designer / XAML loader only.</summary>
    public LogWindow() => InitializeComponent();

    public LogWindow(LogPanelViewModel viewModel)
        : this()
    {
        _viewModel = viewModel ?? throw new ArgumentNullException(nameof(viewModel));
        DataContext = viewModel;
        var layout = viewModel.Layout;
        Width = layout.WindowWidth;
        Height = layout.WindowHeight;
        if (layout.WindowX is int x && layout.WindowY is int y && IsOnAScreen(x, y))
        {
            WindowStartupLocation = WindowStartupLocation.Manual;
            Position = new PixelPoint(x, y);
        }
        else
        {
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
        }

        Opened += (_, _) => DetachedLogPanel.FollowToEnd();
        Closing += (_, _) =>
        {
            _closing = true;
            _viewModel.SaveWindowBounds(Width, Height, Position.X, Position.Y);
            if (!_closingByApp)
            {
                _viewModel.IsOpen = false; // the window X closes the log
            }
        };
    }

    /// <summary>Closes the window because the log was closed or attached (not by its X).</summary>
    public void CloseByApp()
    {
        if (_closing)
        {
            return;
        }

        _closingByApp = true;
        Close();
    }

    /// <summary>A saved place on a screen that is no longer there (a second monitor unplugged) is not used.</summary>
    private bool IsOnAScreen(int x, int y) =>
        Screens.All.Count == 0 || Screens.All.Any(s => s.WorkingArea.Contains(new PixelPoint(x + 40, y + 10)));
}
