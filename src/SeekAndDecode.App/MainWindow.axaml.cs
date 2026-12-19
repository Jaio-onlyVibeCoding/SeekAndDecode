using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using SeekAndDecode.App.ViewModels;

namespace SeekAndDecode.App;

public partial class MainWindow : Window
{
    /// <summary>Designer / XAML loader only.</summary>
    public MainWindow() => InitializeComponent();

    public MainWindow(MainWindowViewModel viewModel)
        : this()
    {
        ArgumentNullException.ThrowIfNull(viewModel);
        DataContext = viewModel;
        viewModel.ExitRequested += (_, _) => Close();
        // A click on a Windows notification of the watched folders: the window comes to the front on the Files page (spec/30)
        viewModel.Files.BringToFrontRequested += (_, _) =>
        {
            viewModel.NavigateCommand.Execute(viewModel.Files);
            if (WindowState == WindowState.Minimized)
            {
                WindowState = WindowState.Normal;
            }

            Activate();
        };
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D1, KeyModifiers.Control), Command = viewModel.NavigateCommand, CommandParameter = viewModel.Files });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D2, KeyModifiers.Control), Command = viewModel.NavigateCommand, CommandParameter = viewModel.MapBuilder });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D3, KeyModifiers.Control), Command = viewModel.ToggleConversionPanelCommand });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D4, KeyModifiers.Control), Command = viewModel.NavigateCommand, CommandParameter = viewModel.Timecoder });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D5, KeyModifiers.Control), Command = viewModel.NavigateCommand, CommandParameter = viewModel.Slideshow });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D6, KeyModifiers.Control), Command = viewModel.NavigateCommand, CommandParameter = viewModel.Cutter });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.B, KeyModifiers.Control), Command = viewModel.ToggleSidebarCommand });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.O, KeyModifiers.Control), Command = viewModel.ImportFilesCommand });
        KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.F1), Command = viewModel.NavigateCommand, CommandParameter = viewModel.Guide });
        if (viewModel.Minigame.IsAvailable)
        {
            // Hidden with the panel while no game exists (decision M6-12)
            KeyBindings.Add(new KeyBinding { Gesture = new KeyGesture(Key.D7, KeyModifiers.Control), Command = viewModel.Minigame.ToggleCommand });
        }
        // While the settings transfer dialog is open the window shortcuts do nothing: it covers the whole window (spec/10). While the minigame
        // has the focus it keeps the keys (spec/90); only Ctrl+7 still closes it.
        foreach (var binding in KeyBindings)
        {
            var minigameToggle = binding.Command == viewModel.Minigame.ToggleCommand;
            binding.Command = new WhileNoDialogCommand(binding.Command,
                () => !viewModel.Transfer.IsOpen && (minigameToggle || !MinigamePanel.IsKeyboardFocusWithin));
        }

        ColumnsMenu.ItemsSource = Views.ColumnsMenu.Build(viewModel.Files);
        Views.CopyTextMenu.Attach(this, viewModel.Files.NoteCopyFailed);

        // The tile of the sidebar artwork follows the render scaling (spec/25); the view only reports it, the service decides.
        // The first size change is the moment the window has its real scaling.
        SidebarContent.SizeChanged += (_, _) => viewModel.SidebarTheme.UpdateScale(RenderScaling);
        ScalingChanged += (_, _) => viewModel.SidebarTheme.UpdateScale(RenderScaling);
        // The theme colour also colours the controls (check boxes, switches, focus, selection; spec/25)
        var palette = Avalonia.Application.Current is { } app ? SeekAndDecode.App.Theme.AccentPalette.Attach(app, viewModel.SidebarTheme.Colors) : null;
        // Log panel (spec/70): docked rows, or its own window
        viewModel.Log.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(LogPanelViewModel.IsOpen) or nameof(LogPanelViewModel.IsDetached))
            {
                ApplyLogLayout(viewModel);
                SyncLogWindow(viewModel.Log);
            }
        };
        viewModel.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(MainWindowViewModel.IsPageDialogOpen))
            {
                ApplyLogLayout(viewModel);
            }
        };
        LogSplitter.DragCompleted += (_, _) => SaveLogFraction(viewModel.Log);
        // Minigame panel (spec/90): a column at the right; the game pauses while the window is not active
        viewModel.Minigame.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName is nameof(MinigamePanelViewModel.IsOpen))
            {
                ApplyMinigameLayout(viewModel.Minigame);
            }
        };
        ApplyMinigameLayout(viewModel.Minigame);
        MinigameSplitter.DragCompleted += (_, _) => viewModel.Minigame.Width = ContentArea.ColumnDefinitions[2].ActualWidth;
        MinigamePanel.FocusReturned += (_, _) => FocusPage();
        Activated += (_, _) => viewModel.Minigame.SetWindowActive(true);
        Deactivated += (_, _) => viewModel.Minigame.SetWindowActive(false);
        // Conversions running: ask before closing (spec/60)
        Closing += (_, e) =>
        {
            // Windows shutting down cannot wait for an answer: the conversions end with the app.
            if (e.CloseReason != WindowCloseReason.OSShutdown)
            {
                e.Cancel = viewModel.HoldClose();
            }
        };
        Closed += (_, _) =>
        {
            _logWindow?.CloseByApp();
            viewModel.Files.RenderQueue?.StopTimer();
            viewModel.Log.Dispose();
            viewModel.Minigame.Dispose();
            palette?.Dispose();
            viewModel.SidebarTheme.Dispose();
        };
    }

    private Views.LogWindow? _logWindow;

    /// <summary>The detached log window, while it is shown (tests).</summary>
    internal Views.LogWindow? LogWindow => _logWindow;

    /// <summary>
    /// Docked: the log takes its saved share of the main area (default a quarter) above a splitter and the page. A page dialog takes
    /// the whole area meanwhile (the log keeps following and shows again when the dialog closes).
    /// </summary>
    private void ApplyLogLayout(MainWindowViewModel viewModel)
    {
        var docked = viewModel.Log.IsDocked && !viewModel.IsPageDialogOpen;
        LogDock.IsVisible = docked;
        LogSplitter.IsVisible = docked;
        if (docked)
        {
            DockedLogPanel.FollowToEnd();
        }

        var rows = MainArea.RowDefinitions;
        if (docked)
        {
            var fraction = viewModel.Log.DockedFraction;
            rows[0].Height = new GridLength(fraction, GridUnitType.Star);
            rows[2].Height = new GridLength(1 - fraction, GridUnitType.Star);
            rows[2].MinHeight = 160;
        }
        else
        {
            rows[0].Height = new GridLength(0);
            rows[2].Height = GridLength.Star;
            rows[2].MinHeight = 0;
        }
    }

    /// <summary>Open: the panel column gets its saved width (320 to 900); closed: no column, no splitter.</summary>
    private void ApplyMinigameLayout(MinigamePanelViewModel minigame)
    {
        var column = ContentArea.ColumnDefinitions[2];
        MinigamePanel.IsVisible = minigame.IsOpen;
        MinigameSplitter.IsVisible = minigame.IsOpen;
        column.MinWidth = minigame.IsOpen ? SeekAndDecode.Core.Settings.UiSettings.MinMinigameWidth : 0;
        column.MaxWidth = minigame.IsOpen ? SeekAndDecode.Core.Settings.UiSettings.MaxMinigameWidth : 0;
        column.Width = new GridLength(minigame.IsOpen ? minigame.Width : 0);
        if (!minigame.IsOpen && MinigamePanel.IsKeyboardFocusWithin)
        {
            FocusPage();
        }
    }

    /// <summary>Esc in the minigame: the focus goes back to the file list, or to the page when another page is open.</summary>
    private void FocusPage()
    {
        // The rows take the focus, not the list itself (as on the Files page): the selected row, or the first one
        if (this.GetVisualDescendants().OfType<Views.FileListBox>().FirstOrDefault(l => l.IsEffectivelyVisible) is { } list
            && (list.ContainerFromIndex(Math.Max(0, list.SelectedIndex))?.Focus() == true || list.Focus()))
        {
            return;
        }

        if (PageHost.GetVisualDescendants().OfType<InputElement>().FirstOrDefault(c => c.Focusable && c.IsEffectivelyVisible && c.IsEffectivelyEnabled) is { } first
            && first.Focus())
        {
            return;
        }

        Focus(); // the window itself: the game no longer has the keys
    }

    private void SaveLogFraction(LogPanelViewModel log)
    {
        var top = MainArea.RowDefinitions[0].ActualHeight;
        var page = MainArea.RowDefinitions[2].ActualHeight;
        if (top + page > 0)
        {
            log.SaveDockedFraction(top / (top + page));
        }
    }

    private void SyncLogWindow(LogPanelViewModel log)
    {
        var wanted = log.IsOpen && log.IsDetached;
        if (wanted && _logWindow is null)
        {
            var window = new Views.LogWindow(log);
            Views.CopyTextMenu.Attach(window, (DataContext as MainWindowViewModel)!.Files.NoteCopyFailed);
            window.Closed += (_, _) =>
            {
                if (ReferenceEquals(_logWindow, window))
                {
                    _logWindow = null;
                }
            };
            _logWindow = window;
            window.Show();
        }
        else if (!wanted && _logWindow is { } open)
        {
            _logWindow = null;
            open.CloseByApp();
        }
    }

    /// <summary>About > email button: copies the address (no email program is opened, user 2026-11-04).</summary>
    private async void OnCopyAuthorEmailClick(object? sender, RoutedEventArgs e)
    {
        try
        {
            if (DataContext is MainWindowViewModel vm && Clipboard is { } clipboard)
            {
                await clipboard.SetTextAsync(MainWindowViewModel.AuthorEmail);
                vm.NoteAuthorEmailCopied();
            }
        }
        catch (Exception ex)
        {
            (DataContext as MainWindowViewModel)?.NoteAuthorEmailCopyFailed(ex);
        }
    }
}

/// <summary>A window shortcut that does nothing while a dialog covers the window (the settings transfer dialog, spec/10).</summary>
internal sealed class WhileNoDialogCommand(System.Windows.Input.ICommand? inner, Func<bool> allowed) : System.Windows.Input.ICommand
{
    public event EventHandler? CanExecuteChanged
    {
        add
        {
            if (inner is not null)
            {
                inner.CanExecuteChanged += value;
            }
        }

        remove
        {
            if (inner is not null)
            {
                inner.CanExecuteChanged -= value;
            }
        }
    }

    public bool CanExecute(object? parameter) => allowed() && inner?.CanExecute(parameter) == true;

    public void Execute(object? parameter)
    {
        if (CanExecute(parameter))
        {
            inner!.Execute(parameter);
        }
    }
}
