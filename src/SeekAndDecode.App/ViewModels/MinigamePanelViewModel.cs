using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.App.Services;
using SeekAndDecode.Core.Minigame;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Minigame;

namespace SeekAndDecode.App.ViewModels;

public enum MinigameState
{
    NotStarted,
    Starting,
    Running,
    Stopped,
    Unavailable,
}

/// <summary>
/// The minigame panel at the right of the window (spec/90, decision M6-8). The game runs in its own process and only shows its picture here;
/// it runs only while the panel is open and the window active, and is paused otherwise. The process stays alive (paused) once started, so
/// opening the panel again is immediate. If the game hangs or crashes only the panel shows "Minigame stopped" with Restart.
/// It is always closed when S/D starts, and nothing runs until the user opens it.
/// </summary>
public sealed partial class MinigamePanelViewModel : ObservableObject, IDisposable
{
    private readonly SettingsService _settings;
    private readonly Func<IMinigameHost>? _hostFactory;
    private readonly IAppLog _log;
    private byte[] _buffer = [];
    private (int Width, int Height) _size = (360, 660);
    private IMinigameHost? _host;
    private bool _windowActive = true;
    private bool _paused = true;

    public MinigamePanelViewModel(SettingsService settings, Func<IMinigameHost>? hostFactory, IAppLog log)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _hostFactory = hostFactory;
        _log = log ?? throw new ArgumentNullException(nameof(log));
        settings.Changed += (_, _) => Dispatcher.UIThread.Post(SettingsChanged);
        settings.Reset += (_, _) => Dispatcher.UIThread.Post(SettingsChanged);
    }

    /// <summary>The game picture, drawn by the game at the panel size in device pixels and shown 1:1.</summary>
    public WriteableBitmap? Frame { get; private set; }

    /// <summary>A new picture was copied into <see cref="Frame"/>.</summary>
    public event EventHandler? FrameChanged;

    /// <summary>
    /// The panel exists only when the app gives a game host, that is when <see cref="MinigameFeature.Enabled"/> is on (decision M6-12): otherwise
    /// the sidebar button, View > Minigame panel and Ctrl+7 are gone.
    /// </summary>
    public bool IsAvailable => _hostFactory is not null;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(ToggleTip))]
    public partial bool IsOpen { get; set; }

    public string ToggleTip => IsOpen ? "Close the minigame (Ctrl+7)" : "Minigame (Ctrl+7)";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStopped), nameof(IsStarting), nameof(HasMessage))]
    public partial MinigameState State { get; private set; }

    public bool IsStopped => State == MinigameState.Stopped;

    public bool IsStarting => State == MinigameState.Starting;

    /// <summary>The note over the whole panel, the first time it opens after S/D starts: the game cannot touch the app (spec/90).</summary>
    [ObservableProperty]
    public partial bool IsNoteVisible { get; private set; } = true;

    public const string Note = "The minigame runs in its own process, SeekAndDecode-Minigame.exe: it never touches Seek and Decode, your files or your conversions.";

    public bool HasMessage => State is MinigameState.Stopped or MinigameState.Unavailable;

    [ObservableProperty]
    public partial string Message { get; private set; } = "";

    public double Width
    {
        get => _settings.Current.Ui.MinigameWidth;
        set
        {
            var width = Math.Clamp(value, UiSettings.MinMinigameWidth, UiSettings.MaxMinigameWidth);
            if (double.IsFinite(width) && Math.Abs(width - Width) > 0.5)
            {
                _settings.Update(s => s with { Ui = s.Ui with { MinigameWidth = width } });
                OnPropertyChanged();
            }
        }
    }

    [RelayCommand]
    private void Toggle()
    {
        if (IsAvailable)
        {
            IsOpen = !IsOpen;
        }
    }

    [RelayCommand]
    private void Close() => IsOpen = false;

    [RelayCommand]
    private void DismissNote() => IsNoteVisible = false;

    [RelayCommand]
    private void Restart()
    {
        if (State == MinigameState.Stopped)
        {
            State = MinigameState.NotStarted;
            Apply();
        }
    }

    /// <summary>The window became active or lost the focus: the game pauses when it is not.</summary>
    public void SetWindowActive(bool active)
    {
        _windowActive = active;
        Apply();
    }

    /// <summary>The panel has a new size, in device pixels: the game draws its picture again at that size.</summary>
    public void Resize(int width, int height)
    {
        var size = MinigameProtocol.Clamp(width, height);
        if (size == _size)
        {
            return;
        }

        _size = size;
        if (State == MinigameState.Running)
        {
            _host?.Send(new MinigameMessage { Type = MinigameMessage.Resize, Width = size.Width, Height = size.Height });
        }
    }

    /// <summary>A click on the picture, in device pixels.</summary>
    public void Click(int x, int y)
    {
        if (State == MinigameState.Running && !_paused && !IsNoteVisible && Frame is { } frame
            && x >= 0 && x < frame.PixelSize.Width && y >= 0 && y < frame.PixelSize.Height)
        {
            _host?.Send(new MinigameMessage { Type = MinigameMessage.Click, X = x, Y = y });
        }
    }

    public void Key(string key)
    {
        if (State == MinigameState.Running && !_paused && !IsNoteVisible)
        {
            _host?.Send(new MinigameMessage { Type = MinigameMessage.Key, Text = key });
        }
    }

    public void Dispose()
    {
        if (_host is { } host)
        {
            host.Received -= OnReceived;
            host.Stopped -= OnStopped;
            host.Dispose();
            _host = null;
        }

        Frame?.Dispose();
    }

    // Never saved: when S/D starts the panel is closed and the game process is started only by the Minigame button (user 2026-12-10)
    partial void OnIsOpenChanged(bool value) => Apply();

    private void SettingsChanged() => OnPropertyChanged(nameof(Width));

    /// <summary>Starts, resumes or pauses the game for the panel and the window as they are now.</summary>
    private void Apply()
    {
        var run = IsOpen && _windowActive;
        if (run && State == MinigameState.NotStarted)
        {
            _ = StartAsync();
            return;
        }

        if (State != MinigameState.Running || _host is null || run == !_paused)
        {
            return;
        }

        _paused = !run;
        _host.Send(new MinigameMessage { Type = run ? MinigameMessage.Resume : MinigameMessage.Pause });
    }

    private async Task StartAsync()
    {
        if (_hostFactory is null)
        {
            State = MinigameState.Unavailable;
            Message = "The minigame is not available.";
            return;
        }

        State = MinigameState.Starting;
        try
        {
            _host ??= CreateHost(_hostFactory);
            var started = await _host.StartAsync(
                new MinigameMessage { Type = MinigameMessage.Start, Text = _settings.Current.Minigame.SavedState, Width = _size.Width, Height = _size.Height },
                CancellationToken.None);
            if (!started)
            {
                Stop("The minigame could not start.");
                return;
            }

            State = MinigameState.Running;
            _paused = false;
            Apply(); // the panel may have closed while it started
        }
#pragma warning disable CA1031 // Only the panel may fail (spec/90): log it and offer Restart
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Warn("The minigame could not start.", ex);
            Stop("The minigame could not start.");
        }
    }

    private IMinigameHost CreateHost(Func<IMinigameHost> factory)
    {
        var host = factory();
        host.Received += OnReceived;
        host.Stopped += OnStopped;
        return host;
    }

    private void OnStopped(object? sender, string reason) => Dispatcher.UIThread.Post(() =>
    {
        _log.Warn($"Minigame stopped: {reason}");
        Stop(reason);
    });

    private void Stop(string reason)
    {
        State = MinigameState.Stopped;
        Message = $"Minigame stopped. {reason}";
        _paused = true;
    }

    private void OnReceived(object? sender, MinigameMessage message) => Dispatcher.UIThread.Post(() =>
    {
        try
        {
            switch (message.Type)
            {
                case MinigameMessage.Frame:
                    ShowFrame(message);
                    break;
                case MinigameMessage.Save:
                    var state = string.IsNullOrEmpty(message.Text) ? null : message.Text;
                    if (state is null || state.Length <= MinigameSettings.MaxSavedStateLength)
                    {
                        _settings.Update(s => s with { Minigame = s.Minigame with { SavedState = state } });
                    }

                    break;
            }
        }
#pragma warning disable CA1031 // A bad message from the game never reaches the rest of the app
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Warn("The minigame sent a message the app could not use.", ex);
        }
    });

    private void ShowFrame(MinigameMessage message)
    {
        var (width, height) = (message.Width, message.Height);
        if (_host is null || width is < 1 or > MinigameProtocol.MaxWidth || height is < 1 or > MinigameProtocol.MaxHeight)
        {
            return;
        }

        if (_buffer.Length != width * height * 4)
        {
            _buffer = new byte[width * height * 4];
        }

        if (!_host.CopyFrame(message.X, width, height, _buffer))
        {
            return;
        }

        if (Frame is null || Frame.PixelSize.Width != width || Frame.PixelSize.Height != height)
        {
            Frame = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888, AlphaFormat.Opaque);
        }

        using (var target = Frame.Lock())
        {
            var row = width * 4;
            for (var y = 0; y < height; y++)
            {
                Marshal.Copy(_buffer, y * row, target.Address + (y * target.RowBytes), row);
            }
        }

        OnPropertyChanged(nameof(Frame));
        FrameChanged?.Invoke(this, EventArgs.Empty);
    }
}
