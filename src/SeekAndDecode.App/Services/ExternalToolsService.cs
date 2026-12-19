using SeekAndDecode.Core.Settings;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Logging;
using SeekAndDecode.Infrastructure.Shell;

namespace SeekAndDecode.App.Services;

/// <summary>The settings of the players and what was found for exactly those settings, always read together.</summary>
public sealed record ExternalToolsSnapshot(PlayerSettings Players, ToolAvailability Available);

/// <summary>
/// Which player and MediaInfo programs are on this machine (spec/50). Looked for in the background at the start and when the programs in the settings or the tools
/// change, never for each row: a program on a dead share must not hold the list. One lookup runs at a time and the last request is the one published,
/// so typing a path on a dead share does not pile up threads and an answer for older settings never stays on screen.
/// </summary>
public sealed class ExternalToolsService
{
    private readonly SettingsService _settings;
    private readonly IToolsService _tools;
    private readonly IExternalToolDetector _detector;
    private readonly IAppLog _log;
    private readonly Func<Func<ToolAvailability>, Task<ToolAvailability>> _run;
    private readonly Lock _gate = new();
    private PlayerSettings _requested;
    private PlayerSettings? _next;
    private Task _lookup = Task.CompletedTask;
    private bool _lookupRunning;
    private ExternalToolsSnapshot _current;

    public ExternalToolsService(SettingsService settings, IToolsService tools, IExternalToolDetector detector, IAppLog log, Func<Func<ToolAvailability>, Task<ToolAvailability>>? run = null)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tools = tools ?? throw new ArgumentNullException(nameof(tools));
        _detector = detector ?? throw new ArgumentNullException(nameof(detector));
        _log = log ?? throw new ArgumentNullException(nameof(log));
        _run = run ?? Task.Run;
        _requested = settings.Current.Players.Normalized();
        _current = new ExternalToolsSnapshot(_requested, WithBundledTools(new ToolAvailability(), _requested));
        settings.Changed += (_, _) => OnSettingsChanged();
        settings.Reset += (_, _) => OnSettingsChanged();
        tools.StateChanged += (_, _) => _ = RefreshAsync();
        _ = RefreshAsync();
    }

    public ExternalToolsSnapshot Current => Volatile.Read(ref _current);

    /// <summary>May be raised on a background thread; UI subscribers marshal to the UI thread.</summary>
    public event EventHandler? Changed;

    /// <summary>Looks again, also with the same settings: a program did not start and may have gone since the last look.</summary>
    public Task RefreshAsync() => Request(_settings.Current.Players.Normalized());

    private void OnSettingsChanged()
    {
        var players = _settings.Current.Players.Normalized();
        lock (_gate)
        {
            if (players == _requested)
            {
                return;
            }

            // Only the arguments changed: the same programs, nothing to look for
            if (!_lookupRunning && SamePrograms(players, _requested))
            {
                _requested = players;
                Volatile.Write(ref _current, _current with { Players = players });
            }
            else
            {
                _ = Request(players);
                return;
            }
        }

        Changed?.Invoke(this, EventArgs.Empty);
    }

    private static bool SamePrograms(PlayerSettings a, PlayerSettings b) =>
        a.MediaInfoPath == b.MediaInfoPath && Programs(a).SetEquals(Programs(b));

    private static HashSet<string> Programs(PlayerSettings players) =>
        new(players.Overrides.Select(o => o.PlayerPath).Append(players.DefaultPlayerPath).Where(p => p.Length > 0), StringComparer.OrdinalIgnoreCase);

    private Task Request(PlayerSettings players)
    {
        lock (_gate)
        {
            _requested = players;
            _next = players;
            if (!_lookupRunning)
            {
                _lookupRunning = true;
                _lookup = LookUntilLatestAsync();
            }

            return _lookup;
        }
    }

    private async Task LookUntilLatestAsync()
    {
        while (true)
        {
            PlayerSettings players;
            lock (_gate)
            {
                if (_next is null)
                {
                    _lookupRunning = false;
                    return;
                }

                players = _next;
                _next = null;
            }

            try
            {
                var available = await _run(() => Look(players)).ConfigureAwait(false);
                bool latest;
                lock (_gate)
                {
                    latest = _next is null;
                    if (latest)
                    {
                        Volatile.Write(ref _current, new ExternalToolsSnapshot(players, available));
                    }
                }

                if (latest)
                {
                    Changed?.Invoke(this, EventArgs.Empty);
                }
            }
#pragma warning disable CA1031 // This loop has no caller to catch for it: whatever goes wrong, the next request must still run and nothing may reach the process
            catch (Exception ex)
#pragma warning restore CA1031
            {
                _log.Error("Looking for the player and MediaInfo programs failed", ex);
            }
        }
    }

    private ToolAvailability Look(PlayerSettings players)
    {
        var found = new HashSet<string>(Programs(players).Where(_detector.ProgramExists), StringComparer.OrdinalIgnoreCase);
        var mediaInfo = players.MediaInfoPath.Length == 0
            ? _detector.FindMediaInfo()
            : _detector.ProgramExists(players.MediaInfoPath) ? players.MediaInfoPath : null;
        return WithBundledTools(new ToolAvailability { FoundPrograms = found, MediaInfoPath = mediaInfo, PlayerAudioPicture = _detector.PlayerAudioPicture() }, players);
    }

    private ToolAvailability WithBundledTools(ToolAvailability available, PlayerSettings players)
    {
        var state = _tools.State;
        var ready = state.Phase != ToolsPhase.Preparing;

        // A path set in Settings that is not there stays an error: the user chose that one
        var bundledMediaInfo = available.MediaInfoPath is null && players.MediaInfoPath.Length == 0 && ready && state.Report?.MediaInfoPresent != false
            ? state.Paths?.MediaInfo
            : null;
        return available with
        {
            ToolsPreparing = !ready,
            BundledPlayerPath = ready && state.Report?.PlayerPresent != false ? state.Paths?.Player : null,
            MediaInfoPath = available.MediaInfoPath ?? bundledMediaInfo,
            IsBundledMediaInfo = bundledMediaInfo is not null,
        };
    }
}
