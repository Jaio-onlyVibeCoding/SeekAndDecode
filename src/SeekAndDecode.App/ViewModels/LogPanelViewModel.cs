using System.Collections.Concurrent;
using System.Collections.ObjectModel;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using SeekAndDecode.Core.Logs;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.App.Services;

namespace SeekAndDecode.App.ViewModels;

/// <summary>
/// Log panel (spec/70 "Log panel", user 2026-11-04): the app log, read-only, updated live while open. Docked above the page or in its own
/// window; filtered by level and by search words. While closed it does not follow the log (nothing is kept in memory).
/// </summary>
public sealed partial class LogPanelViewModel : ObservableObject, IDisposable
{
    /// <summary>Entries kept in memory; older ones are dropped (the full log stays on disk).</summary>
    public const int MaxEntries = 5000;

    /// <summary>How much of the end of the log file is shown when the panel opens.</summary>
    public const int TailBytes = 1024 * 1024;

    private static readonly TimeSpan PumpInterval = TimeSpan.FromMilliseconds(250);

    private readonly ILogFeed _feed;
    private readonly SettingsService _settings;
    private readonly ConcurrentQueue<string> _incoming = new();
    private readonly List<LogEntry> _all = [];
    private readonly DispatcherTimer _timer;
    private IReadOnlyList<string> _words = [];
    private IDisposable? _follow;

    public LogPanelViewModel(ILogFeed feed, SettingsService settings)
    {
        _feed = feed ?? throw new ArgumentNullException(nameof(feed));
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        IsDetached = settings.Current.Ui.LogPanel.Detached;
        _timer = new DispatcherTimer(PumpInterval, DispatcherPriority.Background, (_, _) => Pump());
    }

    /// <summary>New entries were added at the end of <see cref="Shown"/> (the view scrolls to them when it was at the bottom).</summary>
    public event EventHandler? EntriesAppended;

    public ObservableCollection<LogEntry> Shown { get; } = [];

    public static IReadOnlyList<string> LevelChoices { get; } = ["All", "Warnings and errors", "Errors only"];

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDocked), nameof(LogButtonTip))]
    public partial bool IsOpen { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsDocked), nameof(DetachButtonText), nameof(DetachButtonTip))]
    public partial bool IsDetached { get; set; }

    /// <summary>Index in <see cref="LevelChoices"/>.</summary>
    [ObservableProperty]
    public partial int LevelIndex { get; set; }

    [ObservableProperty]
    public partial string SearchText { get; set; } = "";

    [ObservableProperty]
    public partial string CountText { get; private set; } = "";

    [ObservableProperty]
    public partial string EmptyText { get; private set; } = "";

    public bool IsDocked => IsOpen && !IsDetached;

    public LogLevelFilter Level => (LogLevelFilter)Math.Clamp(LevelIndex, 0, 2);

    public string LogButtonTip => IsOpen ? "Close the log" : "Show the app log, updated while you work";

    public string DetachButtonText => IsDetached ? "Attach" : "Detach";

    public string DetachButtonTip => IsDetached
        ? "Put the log back above the page"
        : "Show the log in its own window (for example on another screen)";

    [RelayCommand]
    private void Toggle() => IsOpen = !IsOpen;

    [RelayCommand]
    private void ToggleDetach() => IsDetached = !IsDetached;

    /// <summary>Takes the text queued by the log feed, adds its entries and shows those that pass the filter. Runs every 250 ms while open.</summary>
    public void Pump()
    {
        if (_incoming.IsEmpty)
        {
            return;
        }

        var added = new List<LogEntry>();
        while (_incoming.TryDequeue(out var text))
        {
            added.AddRange(LogParser.Parse(text));
        }

        if (added.Count == 0)
        {
            return;
        }

        _all.AddRange(added);
        var dropped = Math.Max(0, _all.Count - MaxEntries);
        if (dropped > 0)
        {
            var oldest = _all.Take(dropped).ToHashSet(ReferenceEqualityComparer.Instance);
            _all.RemoveRange(0, dropped);
            while (Shown.Count > 0 && oldest.Contains(Shown[0]))
            {
                Shown.RemoveAt(0);
            }
        }

        foreach (var entry in added.Skip(Math.Max(0, added.Count - MaxEntries)))
        {
            if (entry.Matches(Level, _words))
            {
                Shown.Add(entry);
            }
        }

        UpdateTexts();
        EntriesAppended?.Invoke(this, EventArgs.Empty);
    }

    public void Dispose()
    {
        StopFollowing();
        _timer.Stop();
    }

    /// <summary>Remembers the docked share of the main area (the view calls it after the splitter is dragged).</summary>
    public void SaveDockedFraction(double fraction)
    {
        if (double.IsFinite(fraction))
        {
            _settings.Update(s => s with { Ui = s.Ui with { LogPanel = (s.Ui.LogPanel with { DockedFraction = fraction }).Normalized() } });
        }
    }

    public double DockedFraction => _settings.Current.Ui.LogPanel.DockedFraction;

    public LogPanelSettings Layout => _settings.Current.Ui.LogPanel;

    /// <summary>Remembers the log window size and place (the window calls it when it closes).</summary>
    public void SaveWindowBounds(double width, double height, int x, int y) =>
        _settings.Update(s => s with
        {
            Ui = s.Ui with { LogPanel = (s.Ui.LogPanel with { WindowWidth = width, WindowHeight = height, WindowX = x, WindowY = y }).Normalized() },
        });

    partial void OnIsOpenChanged(bool value)
    {
        if (value)
        {
            StartFollowing();
        }
        else
        {
            StopFollowing();
        }
    }

    partial void OnIsDetachedChanged(bool value) =>
        _settings.Update(s => s with { Ui = s.Ui with { LogPanel = s.Ui.LogPanel with { Detached = value } } });

    partial void OnLevelIndexChanged(int value) => Refilter();

    partial void OnSearchTextChanged(string value)
    {
        _words = LogEntry.SearchWords(value);
        Refilter();
    }

    private void StartFollowing()
    {
        StopFollowing();
        try
        {
            _follow = _feed.Follow(TailBytes, _incoming.Enqueue);
        }
#pragma warning disable CA1031 // The log viewer must never crash the app (spec/70): it stays empty and says so
        catch (Exception)
#pragma warning restore CA1031
        {
            _follow = null;
        }

        Pump();
        UpdateTexts();
        _timer.Start();
    }

    private void StopFollowing()
    {
        _timer.Stop();
        _follow?.Dispose();
        _follow = null;
        _incoming.Clear();
        _all.Clear();
        Shown.Clear();
    }

    private void Refilter()
    {
        Shown.Clear();
        foreach (var entry in _all.Where(e => e.Matches(Level, _words)))
        {
            Shown.Add(entry);
        }

        UpdateTexts();
        EntriesAppended?.Invoke(this, EventArgs.Empty);
    }

    private void UpdateTexts()
    {
        var filtered = Level != LogLevelFilter.All || _words.Count > 0;
        CountText = filtered
            ? $"{Shown.Count} of {Core.Listing.SizeFormatter.Count(_all.Count, "entry", "entries")}"
            : Core.Listing.SizeFormatter.Count(_all.Count, "entry", "entries");
        EmptyText = _all.Count == 0
            ? "The log is empty."
            : Shown.Count == 0 ? "No entries match. Change the level or the search." : "";
    }
}
