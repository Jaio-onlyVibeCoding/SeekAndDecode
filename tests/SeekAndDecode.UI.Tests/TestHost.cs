using Avalonia.Controls;
using Avalonia.VisualTree;
using System.Collections.Concurrent;
using Avalonia.Headless;
using Avalonia.Threading;
using SeekAndDecode.App;
using SeekAndDecode.App.Services;
using SeekAndDecode.App.Theme;
using SeekAndDecode.App.ViewModels;
using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Theme;
using SeekAndDecode.Infrastructure;
using SeekAndDecode.Infrastructure.IO;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Network;
using SeekAndDecode.Infrastructure.Settings;
using SeekAndDecode.Infrastructure.Shell;
using SeekAndDecode.Infrastructure.Tools;
using SeekAndDecode.Integration.Tests;

namespace SeekAndDecode.UI.Tests;

/// <summary>Main window wired to fakes only: no real disk, no real ffmpeg, fixed paths (deterministic screenshots).</summary>
internal sealed class TestHost
{
    /// <summary>A button of the sidebar under the selected item, by its name.</summary>
    public Button SidebarTool(string title) => Window.GetVisualDescendants().OfType<Button>()
        .Single(b => b.Classes.Contains("navSub") && Equals(b.GetValue(Avalonia.Automation.AutomationProperties.NameProperty), title));

    public static readonly AppDataLocation Location = new(@"C:\SeekAndDecodeTest\Data");

    /// <summary>The folder of the exe for File > Export / Import settings.</summary>
    public const string ExeFolder = @"C:\SeekAndDecodeTest\App";

    /// <summary>Fixed artwork seed and colour so screenshots are deterministic.</summary>
    public const ulong ArtSeed = 2024;

    public static readonly Rgb ArtColor = new(0xB7, 0x41, 0x0E);

    public TestHost(
        ToolsState? tools = null,
        ISidebarArtRasterizer? rasterizer = null,
        ulong artSeed = ArtSeed,
        Rgb? artColor = null,
        Func<AppSettings, AppSettings>? savedSettings = null,
        Action<FakeDirectoryLister>? listing = null,
        IReadOnlyList<SeekAndDecode.Core.Listing.WatchLogFolder>? savedWatchLog = null,
        ManualResetEventSlim? networkWatchGate = null,
        bool minigame = false)
    {
        WatchLogs.Saved = savedWatchLog ?? []; // the history a previous session saved
        FolderChanges.NetworkGate = networkWatchGate; // a server that does not answer: Windows holds the watch of a share until it opens
        SeekAndDecode.App.Views.PatternCanvas.RenderInline = true;
        Store = new SettingsStore(Location, FileSystem, Log);
        Settings = new SettingsService(Store);
        Settings.Load();
        if (savedSettings is not null)
        {
            // As if a previous session had saved these settings
            Settings.Update(savedSettings);
        }

        Tools = new FakeToolsService(tools ?? ReadyTools);
        Accent = new FixedThemeColorSource(artColor ?? ArtColor);
        Colors = new SettingsThemeColorSource(Settings, Accent);
        SidebarTheme = new SidebarThemeService(rasterizer ?? new SkiaSidebarArtRasterizer(), Colors, Log, new SidebarThemeOptions(artSeed, TimeSpan.Zero));
        Network = new NetworkSharesService(Settings, Credentials, Connector, new FakeOwnerWindow(), Log);
        ExternalTools = new ExternalToolsService(Settings, Tools, Detector, Log, work => Task.FromResult(work()));
        AnalysisCacheFile = Path.Combine(Path.GetTempPath(), "sad-ui-" + Guid.NewGuid().ToString("N") + ".bin");
        AnalysisCache = new SeekAndDecode.Infrastructure.Media.AnalysisCache(AnalysisCacheFile, Log, () => Settings.Current.SaveAnalysisCache, saveDelay: TimeSpan.FromHours(1));
        listing?.Invoke(Lister); // folders and files that exist before the page starts (watched folders are read at start)
        WatchCacheFile = Path.Combine(Path.GetTempPath(), "sad-ui-watch-" + Guid.NewGuid().ToString("N") + ".bin");
        Watch = new WatchServices(FolderChanges, FileStates, Notifier, new FakeNetworkDetector(),
            new SeekAndDecode.Infrastructure.Media.AnalysisCache(WatchCacheFile, Log, () => Settings.Current.Watch.KeepAnalysis, saveDelay: TimeSpan.FromHours(1)),
            new SeekAndDecode.Core.Listing.WatchCoverage(), () => AppIsActive, () => UtcNow, WatchLogs);
        ViewModel = new MainWindowViewModel(Settings, Tools, Shell, Location, SidebarTheme, new FilesPageServices(Lister, Picker, Network, Renamer, Shell, Probes, AnalysisCache, RejectedExport, ExternalTools, new FrameViewerServices(Frames, FrameExporter, FramePresenter), Queue, FileExists: path => !path.StartsWith(@"\\", StringComparison.Ordinal) && File.Exists(path), Sounds: Sounds, PatternExporter: PatternExporter, Pixelmap: new PixelmapServices(PixelmapDialogs, Logos, SkiaGlyphSource.Instance), Watch: Watch, Transfer: Transfer, LtcReader: LtcReader, Waveform: Waveform, Scrubber: Scrubber, SettingsTransfer: new SettingsTransferServices(new SeekAndDecode.Infrastructure.Settings.SettingsTransferFile(FileSystem, Log), new SeekAndDecode.Infrastructure.Settings.SettingsPathChecker(FileSystem), ExeFolder), Minigame: minigame ? () => Minigame : null), Log, BugReports, Log);
        Window = new MainWindow(ViewModel);
        FramePresenter.MainWindow = () => Window;

        // Every headless click renders all the open windows, so windows left open by earlier tests make clicks slower and slower:
        // past the double click window of 500 ms, a double click turns into two single clicks.
        s_previous?.Prober.Release();
        s_previous?.ViewModel.Files.RenderQueue?.StopTimer();
        s_previous?.ViewModel.Files.StopWatchFolders();
        s_previous?.Queue.Dispose();
        s_previous?.Window.Close();
        s_previous = this;
    }

    private static TestHost? s_previous;

    public static ToolsState ReadyTools { get; } = new(
        ToolsPhase.Ready,
        new ToolPreparation(new ToolPaths(@"C:\SeekAndDecodeTest\Data\bin\9.0.2-full-shared-1a2b3c4d"), ToolOrigin.AlreadyExtracted, null),
        new SelfCheckReport("9.0.2-full_build-www.gyan.dev", "9.0.2-full_build-www.gyan.dev", true, true, true, []));

    public InMemoryFileSystem FileSystem { get; } = new();

    /// <summary>In-memory folders and shares the Files page imports from.</summary>
    public FakeDirectoryLister Lister { get; } = new();

    public FakeMediaProber Prober { get; } = new();

    /// <summary>Frame viewer: synthetic frames, an export that only records, the real window.</summary>
    public FakeFrameService Frames { get; } = new();

    public FakeFrameExporter FrameExporter { get; } = new();

    public FrameViewerPresenter FramePresenter { get; } = new();

    /// <summary>Real scheduler over the fake prober.</summary>
    public SeekAndDecode.Infrastructure.Media.MediaProbeScheduler Probes => _probes ??= new(Prober, new FakeNetworkDetector(), localConcurrency: 4, networkTimeout: () => Settings.Current.NetworkShares.ForcedAnalysisTimeout);

    private SeekAndDecode.Infrastructure.Media.MediaProbeScheduler? _probes;

    public FakeImportPicker Picker { get; } = new();

    public FakeLtcReader LtcReader { get; } = new();

    public FakeWaveformReader Waveform { get; } = new();

    public FakeAudioScrubber Scrubber { get; } = new();

    /// <summary>The minigame process, faked (spec/90).</summary>
    public FakeMinigameHost Minigame { get; } = new();

    /// <summary>Display Builder export: in memory, nothing written.</summary>
    public FakePatternExporter PatternExporter { get; } = new();

    public FakePixelmapDialogs PixelmapDialogs { get; } = new();

    public FakeLogoLoader Logos { get; } = new();

    /// <summary>Render Queue: the real service over a runner the tests end by hand.</summary>
    public FakeJobRunner Runner { get; } = new();

    public FakeSoundPlayer Sounds { get; } = new();

    public SeekAndDecode.Infrastructure.Conversion.RenderQueueService Queue => _queue ??= new([Runner], new SystemClock(), Log, new NoKeepAwake());

    private SeekAndDecode.Infrastructure.Conversion.RenderQueueService? _queue;

    public FakeRejectedExportTarget RejectedExport { get; } = new();

    public FakeFileRenamer Renamer { get; } = new();

    public FakeFileTransfer Transfer { get; } = new();

    public FakeBugReportStore BugReports { get; } = new();

    public FakeCredentialStore Credentials { get; } = new();

    public FakeNetworkConnector Connector { get; } = new();

    public NetworkSharesService Network { get; }

    public MemoryLog Log { get; } = new();

    public string AnalysisCacheFile { get; }

    public string WatchCacheFile { get; }

    /// <summary>Watch folders: fake change events, file states, notifications and clock.</summary>
    public WatchServices Watch { get; }

    public FakeFolderChangeWatcher FolderChanges { get; } = new();

    public FakeFileStateReader FileStates { get; } = new();

    public FakeWatchLogStore WatchLogs { get; } = new();

    public FakeDesktopNotifier Notifier { get; } = new();

    public bool AppIsActive { get; set; }

    /// <summary>The watch folders clock: tests move it on by hand.</summary>
    public DateTime UtcNow { get; set; } = new(2026, 5, 4, 10, 0, 0, DateTimeKind.Utc);

    /// <summary>Runs UI jobs until no watched folder is being read.</summary>
    public void WaitForWatch()
    {
        RunUntil(() => ViewModel.Files.WhenWatchIdle().IsCompleted && ViewModel.Files.WatchFolders.All(r => !r.IsReading));
        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Moves the watch clock on and runs one tick of the watch timer, then waits for the readings it started.</summary>
    public void WatchTick(TimeSpan advance)
    {
        UtcNow += advance;
        ViewModel.Files.WatchTick();
        WaitForWatch();
    }

    public SeekAndDecode.Infrastructure.Media.AnalysisCache AnalysisCache { get; }

    public FakeShellLauncher Shell { get; } = new();

    public FakeToolDetector Detector { get; } = new();

    public ExternalToolsService ExternalTools { get; }

    public SettingsStore Store { get; }

    public SettingsService Settings { get; }

    public FakeToolsService Tools { get; }

    /// <summary>Fake Windows accent colour.</summary>
    public FixedThemeColorSource Accent { get; }

    /// <summary>The real settings-aware theme colour (accent or custom).</summary>
    public SettingsThemeColorSource Colors { get; }

    public SidebarThemeService SidebarTheme { get; }

    public MainWindowViewModel ViewModel { get; }

    public MainWindow Window { get; }

    /// <summary>Runs UI jobs until the sidebar artwork has no pending render and the result is on screen.</summary>
    /// <summary>Imports paths on the Files page and runs UI jobs until the import has finished.</summary>
    public void Import(params string[] paths)
    {
        ViewModel.Files.Import(paths);
        WaitForImport();
    }

    /// <summary>Runs UI jobs until no import is running (scans run on background threads and post their batches to the UI thread).</summary>
    public void WaitForImport(TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (!ViewModel.Files.WhenImportIdle().IsCompleted)
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Import did not finish");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }

        Dispatcher.UIThread.RunJobs();
    }

    /// <summary>Runs UI jobs until <paramref name="condition"/> holds.</summary>
    public static void RunUntil(Func<bool> condition, TimeSpan? timeout = null)
    {
        var deadline = DateTime.UtcNow + (timeout ?? TimeSpan.FromSeconds(10));
        while (!condition())
        {
            if (DateTime.UtcNow > deadline)
            {
                throw new TimeoutException("Condition not reached");
            }

            Dispatcher.UIThread.RunJobs();
            Thread.Sleep(5);
        }
    }

    /// <summary>Waits for the fake analysis and applies it without the timer of the real app.</summary>
    public void SettleAnalysis()
    {
        Dispatcher.UIThread.RunJobs();
        if (!Prober.Hold && !Probes.WhenIdle.Wait(TimeSpan.FromSeconds(10)))
        {
            throw new TimeoutException("The fake analysis did not finish");
        }

        ViewModel.Files.ApplyProbeResults();
        Dispatcher.UIThread.RunJobs();
    }

    public void Settle()
    {
        SettleAnalysis();
        Settle(SidebarTheme);
        AvaloniaHeadlessPlatform.ForceRenderTimerTick();
    }

    /// <summary>Runs UI jobs until <paramref name="service"/> has no pending render and its result has been swapped in.</summary>
    public static void Settle(SidebarThemeService service)
    {
        for (var i = 0; i < 20; i++)
        {
            Dispatcher.UIThread.RunJobs();
            var pending = service.WhenIdle();
            if (!pending.Wait(TimeSpan.FromSeconds(10)))
            {
                throw new TimeoutException("Sidebar artwork render did not finish");
            }

            Dispatcher.UIThread.RunJobs();
            if (ReferenceEquals(pending, service.WhenIdle()))
            {
                break;
            }
        }
    }
}

internal sealed class FakeNetworkDetector : SeekAndDecode.Infrastructure.Media.INetworkPathDetector
{
    public bool IsNetworkPath(string path) => path.StartsWith(@"\\", StringComparison.Ordinal);
}

/// <summary>Windows change events on demand: <see cref="Signal"/> calls back the watchers of a folder.</summary>
internal sealed class FakeFolderChangeWatcher : IFolderChangeWatcher
{
    private readonly List<(string Folder, Action Changed, Action Failed, Handle Handle)> _watches = [];

    /// <summary>Folders whose change events Windows refuses (some NAS).</summary>
    public HashSet<string> Refused { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folders watched now.</summary>
    public IReadOnlyList<string> Watched
    {
        get
        {
            lock (_lock)
            {
                return [.. _watches.Where(w => !w.Handle.Disposed).Select(w => w.Folder)];
            }
        }
    }

    /// <summary>When set, the watch of a network folder waits for it (a server that is off: Windows does not answer).</summary>
    public ManualResetEventSlim? NetworkGate { get; set; }

    /// <summary>Called from the background for network folders: the list is shared with the UI thread.</summary>
    private readonly Lock _lock = new();

    public IDisposable? Watch(string folder, bool subfolders, Action changed, Action failed, out string? problem)
    {
        if (folder.StartsWith(@"\\", StringComparison.Ordinal))
        {
            NetworkGate?.Wait(TimeSpan.FromSeconds(30));
        }

        lock (_lock)
        {
            if (Refused.Contains(folder))
            {
                problem = "The request is not supported.";
                return null;
            }

            problem = null;
            var handle = new Handle();
            _watches.Add((folder, changed, failed, handle));
            return handle;
        }
    }

    /// <summary>The events of the folder fail (buffer overflow, lost connection).</summary>
    public void Fail(string folder)
    {
        foreach (var watch in Live(folder))
        {
            watch.Failed();
        }
    }

    public void Signal(string folder)
    {
        foreach (var watch in Live(folder))
        {
            watch.Changed();
        }
    }

    private List<(string Folder, Action Changed, Action Failed, Handle Handle)> Live(string folder)
    {
        lock (_lock)
        {
            return [.. _watches.Where(w => !w.Handle.Disposed && SeekAndDecode.Core.Paths.PathKey.Comparer.Equals(w.Folder, folder))];
        }
    }

    private sealed class Handle : IDisposable
    {
        public bool Disposed { get; private set; }

        public void Dispose() => Disposed = true;
    }
}

/// <summary>The history of the watched folders in memory; <see cref="Saved"/> is what the app last saved.</summary>
internal sealed class FakeWatchLogStore : IWatchLogStore
{
    public IReadOnlyList<SeekAndDecode.Core.Listing.WatchLogFolder> Saved { get; set; } = [];

    public int Saves { get; private set; }

    public IReadOnlyList<SeekAndDecode.Core.Listing.WatchLogFolder> Load() => Saved;

    public void Save(IReadOnlyList<SeekAndDecode.Core.Listing.WatchLogFolder> folders)
    {
        Saved = folders;
        Saves++;
    }
}

/// <summary>Every file is there and readable with the same stamp, unless a test sets it (a copy in progress does not open for reading).</summary>
internal sealed class FakeFileStateReader : IFileStateReader
{
    public ConcurrentDictionary<string, (SeekAndDecode.Core.Listing.FileStamp? Stamp, bool OpensForReading)> States { get; } = new(StringComparer.OrdinalIgnoreCase);

    public (SeekAndDecode.Core.Listing.FileStamp? Stamp, bool OpensForReading) Read(string path) =>
        States.TryGetValue(path, out var state) ? state : (new SeekAndDecode.Core.Listing.FileStamp(1000, default), true);
}

internal sealed class FakeDesktopNotifier : IDesktopNotifier
{
    public event EventHandler? Clicked;

    public List<(string Title, string Text)> Shown { get; } = [];

    public void Show(string title, string text) => Shown.Add((title, text));

    public void Click() => Clicked?.Invoke(this, EventArgs.Empty);
}

/// <summary>
/// Fixed values by extension, so screenshots are machine independent. A name with "corrupt" fails, one with "slow" times out. <see cref="Hold"/> keeps every file
/// waiting (the state "not analysed yet") until it is turned off and <see cref="Results"/> can override a path.
/// </summary>
internal sealed class FakeMediaProber : SeekAndDecode.Infrastructure.Media.IMediaProber
{
    private volatile bool _hold;

    public bool Hold
    {
        get => _hold;
        set => _hold = value;
    }

    /// <summary>The test is over: nothing may keep waiting.</summary>
    public void Release() => _hold = false;

    public System.Collections.Concurrent.ConcurrentDictionary<string, SeekAndDecode.Core.Media.MediaInfo> Results { get; } = new(StringComparer.OrdinalIgnoreCase);

    public System.Collections.Concurrent.ConcurrentBag<string> Started { get; } = [];

    /// <summary>The files sent to be read for real, skipping the saved results.</summary>
    public System.Collections.Concurrent.ConcurrentBag<string> FreshStarted { get; } = [];

    public Task<SeekAndDecode.Core.Media.MediaParseResult> ProbeFreshAsync(string path, long size, TimeSpan? timeout, CancellationToken cancellationToken)
    {
        FreshStarted.Add(path);
        return ProbeAsync(path, size, cancellationToken);
    }

    public async Task<SeekAndDecode.Core.Media.MediaParseResult> ProbeAsync(string path, long size, CancellationToken cancellationToken)
    {
        Started.Add(path);
        while (_hold)
        {
            await Task.Delay(2, cancellationToken).ConfigureAwait(false);
        }

        if (path.Contains("corrupt", StringComparison.OrdinalIgnoreCase))
        {
            return new(null, "Not a readable media file: it may be damaged or of another type.");
        }

        if (path.Contains("slow", StringComparison.OrdinalIgnoreCase))
        {
            return new(null, "No answer after 30 seconds: the file or the network may be too slow.", TimedOut: true);
        }

        return new(Results.TryGetValue(path, out var info) ? info : ValueFor(path), null);
    }

    private static SeekAndDecode.Core.Media.MediaInfo ValueFor(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mov" => new()
        {
            Kind = SeekAndDecode.Core.Listing.MediaKind.Video, VideoCodec = "HAP Q", Width = 3840, Height = 2160, AspectRatio = "16:9", FrameRate = 50, FrameRateFraction = "50/1",
            Bitrate = 950_000_000, HasAlpha = false, BitDepth = 8, IsInterlaced = false, DurationSeconds = 12, DurationFrames = 600,
        },
        ".wav" or ".mp3" => new()
        {
            Kind = SeekAndDecode.Core.Listing.MediaKind.Audio, AudioCodec = "PCM 16-bit", HasAudio = true, SampleRate = 48000, AudioChannels = 2, BitDepth = 16, DurationSeconds = 30, Bitrate = 1_536_000,
        },
        ".png" or ".jpg" or ".tiff" or ".tif" => new()
        {
            Kind = SeekAndDecode.Core.Listing.MediaKind.Image, VideoCodec = "PNG", Width = 1920, Height = 1080, AspectRatio = "16:9", HasAlpha = true, BitDepth = 8,
        },
        _ => new()
        {
            Kind = SeekAndDecode.Core.Listing.MediaKind.Video, VideoCodec = "H.264", AudioCodec = "AAC", HasAudio = true, SampleRate = 48000, AudioChannels = 2, Width = 1920, Height = 1080,
            AspectRatio = "16:9", FrameRate = 30000 / 1001d, FrameRateFraction = "30000/1001", Bitrate = 8_000_000, HasAlpha = false, BitDepth = 8, IsInterlaced = false, DurationSeconds = 10, DurationFrames = 300,
        },
    };
}

internal sealed class FakeToolsService(ToolsState state) : IToolsService
{
    public ToolsState State { get; private set; } = state;

    public int RefreshCount { get; private set; }

    public event EventHandler? StateChanged;

    public Task<ToolsState> RefreshAsync(CancellationToken cancellationToken)
    {
        RefreshCount++;
        StateChanged?.Invoke(this, EventArgs.Empty);
        return Task.FromResult(State);
    }

    public void Set(ToolsState state)
    {
        State = state;
        StateChanged?.Invoke(this, EventArgs.Empty);
    }
}

internal sealed class FakeToolDetector : IExternalToolDetector
{
    public const string MediaInfo = @"C:\Program Files\MediaInfo\MediaInfo.exe";

    public HashSet<string> Programs { get; } = new(StringComparer.OrdinalIgnoreCase);

    public string? FoundMediaInfo { get; set; } = MediaInfo;

    public int ProgramChecks { get; private set; }

    public bool ProgramExists(string path)
    {
        ProgramChecks++;
        return Programs.Contains(path);
    }

    public const string AudioPicture = @"C:\Users\Test\AppData\Local\SeekAndDecode\player\audio.png";

    /// <summary>Null by default: the player arguments of most tests stay those without the picture.</summary>
    public string? AudioPictureFound { get; set; }

    public string? PlayerAudioPicture() => AudioPictureFound;

    public string? FindMediaInfo() => FoundMediaInfo;
}

internal sealed class FakeShellLauncher : IShellLauncher
{
    /// <summary>Explorer, MediaInfo and players, in order: what would have been opened.</summary>
    public List<string> Launches { get; } = [];

    public LaunchResult NextResult { get; set; } = LaunchResult.Opened;

    /// <summary>Set: a launch waits for it, like a share that does not answer.</summary>
    public ManualResetEventSlim? LaunchGate { get; set; }

    private LaunchResult Launch(string what)
    {
        LaunchGate?.Wait(TimeSpan.FromSeconds(30));
        lock (Launches)
        {
            Launches.Add(what);
        }

        return NextResult;
    }

    public LaunchResult ShowFileInExplorer(string file) => Launch("select " + file);

    public LaunchResult ShowFolderInExplorer(string folder) => Launch("folder " + folder);

    public LaunchResult OpenFileInProgram(string program, IReadOnlyList<string> arguments, string file) => Launch(program + " | " + string.Join(" | ", arguments));

    /// <summary>The question given to the last player opened.</summary>
    public SeekAndDecode.Core.Tools.PlayerListQuestion? LastPlayerList { get; private set; }

    /// <summary>The picture for audio files given to the last player opened.</summary>
    public string? LastAudioPicture { get; private set; }

    public LaunchResult OpenFileInPlayer(string program, IReadOnlyList<string> arguments, string file, SeekAndDecode.Core.Tools.PlayerListQuestion? list = null, string? audioPicture = null)
    {
        LastPlayerList = list;
        LastAudioPicture = audioPicture;
        var result = OpenFileInProgram(program, arguments, file);
        if (result == LaunchResult.Opened)
        {
            Interlocked.Increment(ref _openPlayerWindows);
        }

        return result;
    }

    private int _openPlayerWindows;

    public int OpenPlayerWindows
    {
        get => Volatile.Read(ref _openPlayerWindows);
        set => Volatile.Write(ref _openPlayerWindows, value);
    }

    public List<string> OpenedFolders { get; } = [];

    public List<string> PingedHosts { get; } = [];

    public int TaskManagerOpened { get; private set; }

    public bool OpenTaskManager()
    {
        TaskManagerOpened++;
        return true;
    }

    public List<string> OpenedLinks { get; } = [];

    public bool OpenLink(string link)
    {
        OpenedLinks.Add(link);
        return true;
    }

    public bool OpenPingWindow(string host)
    {
        PingedHosts.Add(host);
        return true;
    }

    public bool OpenFolder(string folder)
    {
        OpenedFolders.Add(folder);
        return true;
    }
}

internal sealed class MemoryLog : IAppLog, ILogFeed
{
    private readonly List<Action<string>> _followers = [];

    public ConcurrentQueue<(LogLevel Level, string Message, Exception? Exception)> Entries { get; } = new();

    /// <summary>What the "log file" already holds when the Log panel opens (FileAppLog format).</summary>
    public string Tail { get; set; } = "";

    /// <summary>Fixed time so screenshots are deterministic.</summary>
    public string Time { get; set; } = "2026-11-04 12:00:00.000";

    public int Following
    {
        get
        {
            lock (_followers)
            {
                return _followers.Count;
            }
        }
    }

    /// <summary>Messages the Log panel does not receive: a background render ends at a moment screenshots cannot depend on.</summary>
    public Func<string, bool>? HideFromPanel { get; set; }

    public void Write(LogLevel level, string message, Exception? exception = null)
    {
        Entries.Enqueue((level, message, exception));
        if (HideFromPanel?.Invoke(message) == true)
        {
            return;
        }

        var tag = level switch { LogLevel.Warning => "WARN ", LogLevel.Error => "ERROR", _ => "INFO " };
        var text = $"{Time} +01:00 [{tag}] 1 {message}\n" + (exception is null ? "" : $"    {exception.GetType().FullName}: {exception.Message}\n");
        lock (_followers)
        {
            foreach (var follower in _followers)
            {
                follower(text);
            }
        }
    }

    public IDisposable Follow(int tailBytes, Action<string> onText)
    {
        lock (_followers)
        {
            onText(Tail);
            _followers.Add(onText);
        }

        return new Unfollow(this, onText);
    }

    private sealed class Unfollow(MemoryLog log, Action<string> onText) : IDisposable
    {
        public void Dispose()
        {
            lock (log._followers)
            {
                log._followers.Remove(onText);
            }
        }
    }
}

/// <summary>Enough of a file system for SettingsStore, kept in memory.</summary>
internal sealed class InMemoryFileSystem : IFileSystem
{
    private readonly ConcurrentDictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);

    public string? Read(string path) => _files.TryGetValue(path, out var text) ? text : null;

    /// <summary>Runs before FileExists: a test throws from it to stand for a failure nobody expected.</summary>
    public Action<string> BeforeFileExists { get; set; } = _ => { };

    public bool FileExists(string path)
    {
        BeforeFileExists(path);
        return _files.ContainsKey(path);
    }

    public bool DirectoryExists(string path) => true;

    public long GetFileSize(string path) => _files[path].Length;

    public DateTime GetLastWriteTimeUtc(string path) => default;

    public void SetLastWriteTimeUtc(string path, DateTime lastWriteUtc)
    {
    }

    public string ReadAllText(string path) => _files.TryGetValue(path, out var text) ? text : throw new FileNotFoundException(path);

    public void WriteAllTextDurable(string path, string contents) => _files[path] = contents;

    public Stream OpenRead(string path) => throw new NotSupportedException();

    public Stream Create(string path) => throw new NotSupportedException();

    public void CreateDirectory(string path)
    {
    }

    public void MoveFile(string source, string destination, bool overwrite)
    {
        _files[destination] = _files[source];
        _files.TryRemove(source, out _);
    }

    public void ReplaceFile(string source, string destination, string backup)
    {
        _files[backup] = _files[destination];
        MoveFile(source, destination, overwrite: true);
    }

    public void DeleteFile(string path) => _files.TryRemove(path, out _);

    public void MoveDirectory(string source, string destination) => throw new NotSupportedException();

    public void DeleteDirectory(string path) => throw new NotSupportedException();

    public IEnumerable<string> EnumerateDirectories(string path) => [];
}

/// <summary>File and folder dialogs that return preset paths.</summary>
internal sealed class FakeImportPicker : IImportPicker
{
    public IReadOnlyList<string> Files { get; set; } = [];

    public IReadOnlyList<string> Folders { get; set; } = [];

    public int FileDialogs { get; private set; }

    public Task<IReadOnlyList<string>> PickFilesAsync()
    {
        FileDialogs++;
        return Task.FromResult(Files);
    }

    public Task<IReadOnlyList<string>> PickFoldersAsync() => Task.FromResult(Folders);

    /// <summary>Start paths of Browse... calls, in order.</summary>
    public List<string?> BrowseStarts { get; } = [];

    /// <summary>What Browse... returns (null = cancelled); a pending source keeps the dialog "open".</summary>
    public TaskCompletionSource<string?>? BrowseResult { get; set; }

    /// <summary>What Browse... of a program returns.</summary>
    public string? Program { get; set; }

    public Task<string?> PickProgramAsync(string title) => Task.FromResult(Program);

    /// <summary>What the sound dialog returns.</summary>
    public string? Sound { get; set; }

    public Task<string?> PickSoundAsync() => Task.FromResult(Sound);

    /// <summary>What the Read tab Browse... returns, and the folders it started in.</summary>
    public string? MediaFile { get; set; }

    public List<string?> MediaStarts { get; } = [];

    public Task<string?> PickMediaFileAsync(string? startFolder)
    {
        MediaStarts.Add(startFolder);
        return Task.FromResult(MediaFile);
    }

    public Task<string?> PickFolderAsync(string? startPath)
    {
        BrowseStarts.Add(startPath);
        return BrowseResult?.Task ?? Task.FromResult<string?>(null);
    }

    /// <summary>What Watch folders > Add folder... returns (null = cancelled).</summary>
    public string? WatchFolder { get; set; }

    public Task<IReadOnlyList<string>> PickWatchFoldersAsync() => Task.FromResult<IReadOnlyList<string>>(WatchFolders ?? (WatchFolder is null ? [] : [WatchFolder]));

    /// <summary>Several folders chosen at once (wins over <see cref="WatchFolder"/>).</summary>
    public IReadOnlyList<string>? WatchFolders { get; set; }

    /// <summary>Owners of the export folder dialogs, in order.</summary>
    public List<Avalonia.Controls.Window?> ExportOwners { get; } = [];

    public Task<string?> PickExportFolderAsync(string? startPath, Avalonia.Controls.Window? owner)
    {
        ExportOwners.Add(owner);
        BrowseStarts.Add(startPath);
        return BrowseResult?.Task ?? Task.FromResult<string?>(null);
    }

    /// <summary>What File > Export settings... and Import settings... return (null = cancelled).</summary>
    public string? SettingsExportPath { get; set; }

    public string? SettingsImportPath { get; set; }

    /// <summary>Start folder and suggested name of each settings dialog, in order.</summary>
    public List<(string? Start, string? Name)> SettingsDialogs { get; } = [];

    public Task<string?> PickSettingsExportAsync(string? startFolder, string suggestedName)
    {
        SettingsDialogs.Add((startFolder, suggestedName));
        return Task.FromResult(SettingsExportPath);
    }

    public Task<string?> PickSettingsImportAsync(string? startFolder)
    {
        SettingsDialogs.Add((startFolder, null));
        return Task.FromResult(SettingsImportPath);
    }
}

/// <summary>Windows Credential Manager stand-in: remembers what would be stored (the password only to prove where it went).</summary>
internal sealed class FakeCredentialStore : INetworkCredentialStore
{
    public Dictionary<string, (string User, string Password)> Saved { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void Save(string server, string userName, string password) => Saved[server] = (userName, password);

    public string? GetUserName(string server) => Saved.TryGetValue(server, out var c) ? c.User : null;

    public bool Delete(string server) => Saved.Remove(server);
}

/// <summary>Login prompt and connection test stand-in. <see cref="OnPrompt"/> decides what the "user" does in the prompt.</summary>
internal sealed class FakeNetworkConnector : INetworkConnector
{
    public List<string> Prompts { get; } = [];

    public Func<string, ConnectResult> OnPrompt { get; set; } = _ => ConnectResult.UserCancelled();

    public Func<string, string?, string?, ConnectResult> OnTest { get; set; } = (s, _, _) => ConnectResult.Ok($"Connected to {s}.");

    public ConnectResult PromptLogin(string sharePath, IntPtr owner)
    {
        lock (Prompts)
        {
            Prompts.Add(sharePath);
        }

        return OnPrompt(sharePath);
    }

    public ConnectResult TestConnection(string server, string? userName, string? password) => OnTest(server, userName, password);
}

internal sealed class FakeOwnerWindow : IOwnerWindow
{
    public IntPtr Handle => IntPtr.Zero;
}

/// <summary>Renames recorded in memory; <see cref="Existing"/> names are refused like on disk, <see cref="Gate"/> holds the run.</summary>
internal sealed class FakeFileRenamer : IFileRenamer
{
    public List<(string OldPath, string NewPath)> Renamed { get; } = [];

    public HashSet<string> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Files open in another program (path -> programs Windows names), refused like a sharing violation.</summary>
    public Dictionary<string, string[]> InUse { get; } = new(StringComparer.OrdinalIgnoreCase);

    public ManualResetEventSlim? Gate { get; set; }

    public IReadOnlyList<RenameOutcome> Rename(IReadOnlyList<(string OldPath, string NewPath)> items, IProgress<int>? progress, CancellationToken cancellationToken)
    {
        Gate?.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
        var outcomes = new List<RenameOutcome>();
        foreach (var (oldPath, newPath) in items)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                break;
            }

            if (InUse.TryGetValue(oldPath, out var programs))
            {
                outcomes.Add(new RenameOutcome(oldPath, newPath, false, SeekAndDecode.Core.Renaming.RenameMessages.InUse(programs)));
                continue;
            }

            if (Existing.Contains(newPath))
            {
                outcomes.Add(new RenameOutcome(oldPath, newPath, false, $"\"{Path.GetFileName(newPath)}\" already exists (never overwritten)"));
                continue;
            }

            lock (Renamed)
            {
                Renamed.Add((oldPath, newPath));
            }

            outcomes.Add(new RenameOutcome(oldPath, newPath, true, null));
        }

        return outcomes;
    }
}

/// <summary>Bug reports kept in memory.</summary>
internal sealed class FakeBugReportStore : SeekAndDecode.Infrastructure.BugReports.IBugReportStore
{
    public Dictionary<string, string> Saved { get; } = [];

    public List<string> Log { get; } = ["2026-11-03 [INFO ] started", "2026-11-03 [WARN ] Not renamed: a -> b"];

    public string Folder => @"C:\Data\bug-reports";

    public int EnsureFolderCalls { get; private set; }

    public void EnsureFolder() => EnsureFolderCalls++;

    public string Save(string fileName, string content)
    {
        var path = Path.Combine(Folder, fileName);
        lock (Saved)
        {
            for (var i = 2; Saved.ContainsKey(path); i++)
            {
                path = Path.Combine(Folder, $"{Path.GetFileNameWithoutExtension(fileName)}-{i}.md");
            }

            Saved[path] = content;
        }

        return path;
    }

    public IReadOnlyList<string> ReadLogTail(int count) => [.. Log.TakeLast(count)];
}

/// <summary>The Save dialog and the file of "Export rejected", in memory.</summary>
internal sealed class FakeRejectedExportTarget : IRejectedExportTarget
{
    /// <summary>What the dialog answers; null = cancelled.</summary>
    public string? Picked { get; set; }

    public Exception? WriteError { get; set; }

    public Dictionary<string, string> Written { get; } = [];

    public Task<string?> PickCsvAsync(string suggestedName) => Task.FromResult(Picked);

    public Task WriteAsync(string path, string text)
    {
        if (WriteError is not null)
        {
            return Task.FromException(WriteError);
        }

        Written[path] = text;
        return Task.CompletedTask;
    }
}

/// <summary>Copy and Move in memory: files the test says exist, folders that exist, files open in a program; records what was done.</summary>
internal sealed class FakeFileTransfer : IFileTransfer
{
    public HashSet<string> Existing { get; } = new(StringComparer.OrdinalIgnoreCase);

    public HashSet<string> MissingFolders { get; } = new(StringComparer.OrdinalIgnoreCase);

    public Dictionary<string, string[]> InUse { get; } = new(StringComparer.OrdinalIgnoreCase);

    public List<TransferItem> Done { get; } = [];

    public ManualResetEventSlim? Gate { get; set; }

    public bool Exists(string path) => Existing.Contains(path);

    public bool FolderExists(string path) => !MissingFolders.Contains(path);

    public TransferOutcome Transfer(TransferItem item, IProgress<long>? bytes, CancellationToken cancellationToken)
    {
        Gate?.Wait(TimeSpan.FromSeconds(10), CancellationToken.None);
        if (cancellationToken.IsCancellationRequested)
        {
            return new TransferOutcome(item, false, null, Cancelled: true);
        }

        if (InUse.TryGetValue(item.Source, out var programs))
        {
            return new TransferOutcome(item, false, SeekAndDecode.Core.Renaming.RenameMessages.InUse(programs, "try"));
        }

        if (!item.Replace && Existing.Contains(item.Target))
        {
            return new TransferOutcome(item, false, $"\"{Path.GetFileName(item.Target)}\" already exists there (never overwritten)");
        }

        lock (Done)
        {
            Done.Add(item);
            Existing.Add(item.Target);
            if (item.Move)
            {
                Existing.Remove(item.Source);
            }
        }

        bytes?.Report(1);
        return new TransferOutcome(item, true, null);
    }
}
