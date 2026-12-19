using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace SeekAndDecode.App.ViewModels;

/// <summary>What a message says about the result: decides its colour (user 2026-11-05).</summary>
public enum NoticeKind
{
    Info,
    Success,
    Warning,
    Error,
}

/// <summary>
/// A short message that closes by itself after <see cref="Seconds"/> seconds and shows the seconds left (10.., 9.., ...). An error has no timeout:
/// it stays until Close (user 2026-11-05). A UI-thread timer only clears this text: it holds no lock and no state of any other function, so
/// everything works the same with the message open or closed.
/// </summary>
public sealed partial class TimedNotice : ObservableObject
{
    public const int Seconds = 10;

    private DispatcherTimer? _timer;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsVisible))]
    public partial string Text { get; private set; } = "";

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsSuccess), nameof(IsWarning), nameof(IsError))]
    public partial NoticeKind Kind { get; private set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(CountdownText))]
    public partial int SecondsLeft { get; private set; }

    /// <summary>The caption of the optional button of this message, such as "Open folder"; empty without one.</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(HasAction))]
    public partial string ActionText { get; private set; } = "";

    private Action? _action;

    public bool HasAction => ActionText.Length > 0;

    public bool IsVisible => Text.Length > 0;

    public bool IsSuccess => Kind == NoticeKind.Success;

    public bool IsWarning => Kind == NoticeKind.Warning;

    public bool IsError => Kind == NoticeKind.Error;

    public string CountdownText => SecondsLeft > 0 ? $"{SecondsLeft}.." : "";

    /// <summary>For tests: the countdown runs (headless tests do not wait for timers).</summary>
    internal bool IsCountingDown => _timer?.IsEnabled == true;

    /// <summary>Shows the message with a full countdown, also when the same text is already shown.</summary>
    public void Show(string text, NoticeKind kind) => Show(text, kind, "", null);

    /// <summary>Shows the message with a button that runs <paramref name="action"/>; the message still closes by itself (user 2026-11-16).</summary>
    public void Show(string text, NoticeKind kind, string actionText, Action? action)
    {
        ArgumentNullException.ThrowIfNull(text);
        ArgumentNullException.ThrowIfNull(actionText);
        _action = action;
        ActionText = action is null ? "" : actionText;
        Text = text;
        Kind = kind;
        _timer?.Stop();
        if (kind == NoticeKind.Error)
        {
            SecondsLeft = 0;
            return;
        }

        SecondsLeft = Seconds;
        if (_timer is null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
            _timer.Tick += (_, _) => Tick();
        }

        _timer.Start();
    }

    [RelayCommand]
    public void Close()
    {
        _timer?.Stop();
        SecondsLeft = 0;
        Text = "";
        ActionText = "";
        _action = null;
    }

    /// <summary>The button of the message: runs its action and leaves the message and its countdown as they are.</summary>
    [RelayCommand]
    public void RunAction() => _action?.Invoke();

    /// <summary>Another action starts: a message that would close anyway goes; an error stays until Close.</summary>
    public void CloseUnlessError()
    {
        if (!IsError)
        {
            Close();
        }
    }

    /// <summary>One second passed. Called by the timer, and by tests.</summary>
    internal void Tick()
    {
        if (SecondsLeft == 0)
        {
            return;
        }

        if (SecondsLeft == 1)
        {
            Close();
            return;
        }

        SecondsLeft--;
    }
}
