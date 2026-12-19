using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Tools;

/// <summary>A program that opens a file. Never a shell string: the arguments are a list (spec/50).</summary>
public sealed record PlayerCommand(string Program, string DisplayName, bool IsBundled, EquatableArray<string> Arguments)
{
    /// <summary>
    /// mpv (spec/50), without the user's own mpv settings: a window also for audio, staying open at the end and also after a file it cannot read, an image stays on the screen,
    /// titled by mpv with the name of the file (a name is never read as options or properties). The window opens at most at 60% of the monitor; below that a window pixel is a
    /// video pixel at any Windows scale. The control bar keeps its size in any window. <c>--</c>: a name starting with a dash is a file.
    /// The bar's own previous and next buttons are active only with a looping playlist, and <c>--keep-open=always</c> keeps that from restarting the file at its end: they ask the
    /// list of the app instead. The last frame turns the loop off, as with the loop on a seek to the end lands on the first frame. Each custom button is one option, so that its
    /// command may hold anything.
    /// </summary>
    private static readonly string[] _bundledOptions =
    [
        "--no-config",
        "--idle=yes",
        "--force-window=yes",
        "--keep-open=always",
        "--loop-playlist=inf",
        "--title=${filename}",
        "--image-display-duration=inf",
        "--autofit-larger=60%x60%",
        "--hidpi-window-scale=no",
        "--script-opts-append=osc-vidscale=no",
        "--script-opts-append=osc-scalewindowed=1.5",
        "--script-opts-append=osc-scalefullscreen=1.5",
        "--script-opts-append=osc-playlist_prev_mbtn_left_command=" + PlayerList.PreviousCommand,
        "--script-opts-append=osc-playlist_next_mbtn_left_command=" + PlayerList.NextCommand,
        "--script-opts-append=osc-custom_button_1_content=1:1",
        "--script-opts-append=osc-custom_button_1_mbtn_left_command=" + OneToOneCommand,
        "--script-opts-append=osc-custom_button_2_content=\u27F2",
        "--script-opts-append=osc-custom_button_2_mbtn_left_command=cycle-values loop-file inf no",
        "--script-opts-append=osc-custom_button_3_content=\u23EE",
        "--script-opts-append=osc-custom_button_3_mbtn_left_command=set pause yes; seek 0 absolute+exact",
        "--script-opts-append=osc-custom_button_4_content=\u23ED",
        "--script-opts-append=osc-custom_button_4_mbtn_left_command=set pause yes; no-osd set loop-file no; seek 100 absolute-percent+exact",
        "--script-opts-append=osc-custom_button_5_content=\u25A6",
        "--script-opts-append=osc-custom_button_5_mbtn_left_command=set background tiles; show-text \"Alpha on: checkerboard\"",
        "--script-opts-append=osc-custom_button_6_content=\u25A0",
        "--script-opts-append=osc-custom_button_6_mbtn_left_command=set background color; show-text \"Alpha off: black\"",
        "--input-conf=memory://1 " + OneToOneCommand + "\nRIGHT repeatable frame-step\nLEFT repeatable frame-back-step\n" + ListKeys,
        "--",
    ];

    /// <summary>All that mpv binds to its playlist: with a looping playlist of one file they would restart it.</summary>
    private const string ListKeys =
        "< " + PlayerList.PreviousCommand + "\nPREV " + PlayerList.PreviousCommand + "\nMBTN_BACK " + PlayerList.PreviousCommand +
        "\n> " + PlayerList.NextCommand + "\nNEXT " + PlayerList.NextCommand + "\nMBTN_FORWARD " + PlayerList.NextCommand + "\nENTER " + PlayerList.NextCommand;

    /// <summary>Two states: mpv's own third value of this option looks like no change.</summary>
    private const string OneToOneCommand = "cycle-values video-unscaled yes no";

    /// <summary>
    /// The picture the bundled mpv shows when a file has no picture of its own (spec/50, user 2026-12-07); null: the window stays black.
    /// mpv takes it as cover art: a picture inside the file comes first and a real video track always wins over it.
    /// </summary>
    public string? AudioPicture { get; init; }

    /// <summary>
    /// The picture to give mpv with <paramref name="kind"/>, or null. Never for an image file: mpv would show the picture instead of the image.
    /// Video files get it too, as an .mp4 may turn out to hold audio only; their video track wins.
    /// </summary>
    public string? AudioPictureFor(MediaKind kind) => IsBundled && kind != MediaKind.Image ? AudioPicture : null;

    /// <summary>The bundled mpv: its options, then the file. Another player: its own arguments, then the file.</summary>
    public IReadOnlyList<string> ArgumentsFor(string file) => ArgumentsFor(file, MediaKind.Image);

    /// <summary>
    /// As <see cref="ArgumentsFor(string)"/>, with the picture for audio files of <see cref="AudioPictureFor"/> given to this file only (mpv's per-file group
    /// <c>--{ ... --}</c>), so that a file loaded later in the same window by the next and previous buttons does not keep it. The group has no <c>--</c> before
    /// the file: the app passes full paths, which never start with a dash; a name that does goes without the picture.
    /// </summary>
    public IReadOnlyList<string> ArgumentsFor(string file, MediaKind kind)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        if (!IsBundled)
        {
            return [.. Arguments, file];
        }

        return AudioPictureFor(kind) is { } picture && !file.StartsWith('-')
            ? [.. _bundledOptions.AsSpan(0, _bundledOptions.Length - 1), "--{", "--cover-art-files-append=" + picture, file, "--}"]
            : [.. _bundledOptions, file];
    }
}

/// <summary>What is really on this machine for the current settings. Read in the background: a program on a dead share must not hold the UI.</summary>
public sealed record ToolAvailability
{
    /// <summary>Null: not ready yet or not available, see <see cref="ToolsPreparing"/>.</summary>
    public string? BundledPlayerPath { get; init; }

    public bool ToolsPreparing { get; init; }

    /// <summary>The MediaInfo set in Settings, or the installed one, or the bundled one; null when there is none.</summary>
    public string? MediaInfoPath { get; init; }

    /// <summary><see cref="MediaInfoPath"/> is the one that comes with this app.</summary>
    public bool IsBundledMediaInfo { get; init; }

    /// <summary>The picture the bundled mpv shows for a file with no picture of its own (spec/50); null: none, the window stays black.</summary>
    public string? PlayerAudioPicture { get; init; }

    /// <summary>The player programs of the settings that were found.</summary>
    public IReadOnlySet<string> FoundPrograms { get; init; } = new HashSet<string>();
}

/// <summary>An icon or a button: can it be used, and what its tooltip says.</summary>
public readonly record struct ToolAction(bool IsEnabled, string Tip);

/// <summary>The player of a file. Without a command it is greyed out and the tip says why.</summary>
public sealed record PlayerAction(bool IsEnabled, string Tip, PlayerCommand? Command);

/// <summary>Which program opens what, and how the icons say it (spec/30, spec/50). No I/O: <see cref="ToolAvailability"/> has what was found.</summary>
public static class ExternalActions
{
    public const string BundledPlayerName = "mpv";

    public const string DifferentPlayersTip = "The checked files use different players";

    public const string NoCheckedFilesTip = "Check the files to open first";

    /// <summary>The app asks first above this many player windows open together (decision 11, user 2026-11-06).</summary>
    public const int MaxWindowsWithoutAsking = 5;

    /// <summary>Counts the windows still open as well as the new ones, so the sixth asks also when the files are opened one at a time.</summary>
    public static bool AsksBeforeOpening(int alreadyOpen, int toOpen) => alreadyOpen + toOpen > MaxWindowsWithoutAsking;

    /// <summary>The question for files opened together; with windows open it says how many, as they are the reason for asking.</summary>
    public static string OpenManyQuestion(int alreadyOpen, int toOpen, string player) => alreadyOpen == 0
        ? $"Open {toOpen:N0} files in {player}? Each file opens in its own window."
        : toOpen == 1
            ? $"{alreadyOpen:N0} player windows are already open. Open another one in {player}?"
            : $"{alreadyOpen:N0} player windows are already open. Open {toOpen:N0} more in {player}? Each file opens in its own window.";

    public static PlayerAction Player(PlayerSettings players, ToolAvailability available, string file)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(available);
        var extension = Path.GetExtension(file).TrimStart('.');
        var own = players.Overrides.FirstOrDefault(o => string.Equals(o.Extension, extension, StringComparison.OrdinalIgnoreCase));
        if (own is { Disabled: true })
        {
            return new PlayerAction(false, $"The player is turned off for .{extension.ToLowerInvariant()} files in Settings > Players and MediaInfo", null);
        }

        var hasOwnProgram = !string.IsNullOrEmpty(own?.PlayerPath);
        var program = hasOwnProgram ? own!.PlayerPath : players.DefaultPlayerPath;
        var arguments = hasOwnProgram ? own!.Arguments : players.DefaultPlayerArguments;
        if (string.IsNullOrEmpty(program))
        {
            return available.BundledPlayerPath is { } mpv
                ? new PlayerAction(true, $"Open in {BundledPlayerName}", new PlayerCommand(mpv, BundledPlayerName, true, default) { AudioPicture = available.PlayerAudioPicture })
                : new PlayerAction(false, available.ToolsPreparing ? "The player mpv is still being prepared" : "The player mpv is not available: see Diagnostics", null);
        }

        if (!available.FoundPrograms.Contains(program))
        {
            return new PlayerAction(false, $"Player not found: {program}", null);
        }

        var name = DisplayName(program);
        return new PlayerAction(true, $"Open in {name}", new PlayerCommand(program, name, false, new EquatableArray<string>(SplitArguments(arguments))));
    }

    /// <summary>The checked files can be opened together only when they all use the same player, which must be usable (spec/30).</summary>
    public static PlayerAction CheckedFiles(PlayerSettings players, ToolAvailability available, IEnumerable<string> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        PlayerAction? first = null;
        var byExtension = new Dictionary<string, PlayerAction>(StringComparer.OrdinalIgnoreCase);
        foreach (var file in files)
        {
            var extension = Path.GetExtension(file);
            if (!byExtension.TryGetValue(extension, out var action))
            {
                action = Player(players, available, file);
                byExtension[extension] = action;
            }

            if (first is null)
            {
                first = action;
            }
            else if (first.Command != action.Command || (first.Command is null && first.Tip != action.Tip))
            {
                return new PlayerAction(false, DifferentPlayersTip, null);
            }
        }

        return first ?? new PlayerAction(false, NoCheckedFilesTip, null);
    }

    public static ToolAction MediaInfo(PlayerSettings players, ToolAvailability available)
    {
        ArgumentNullException.ThrowIfNull(players);
        ArgumentNullException.ThrowIfNull(available);
        if (available.MediaInfoPath is not null)
        {
            return new ToolAction(true, "Open in MediaInfo");
        }

        return new ToolAction(false, !string.IsNullOrEmpty(players.MediaInfoPath) ? $"MediaInfo not found: {players.MediaInfoPath}"
            : available.ToolsPreparing ? "MediaInfo is still being prepared"
            : "MediaInfo is not available: see Diagnostics");
    }

    /// <summary>The name of a program for the tooltips, "vlc" for <c>C:\Program Files\VideoLAN\VLC\vlc.exe</c>.</summary>
    public static string DisplayName(string program) => Path.GetFileNameWithoutExtension(program);

    /// <summary>The arguments typed in Settings as a list: split at spaces, double quotes keep spaces together.</summary>
    public static IReadOnlyList<string> SplitArguments(string? text)
    {
        var parts = new List<string>();
        var current = new System.Text.StringBuilder();
        var inQuotes = false;
        var hasPart = false;
        foreach (var c in text ?? "")
        {
            if (c == '"')
            {
                inQuotes = !inQuotes;
                hasPart = true;
            }
            else if (char.IsWhiteSpace(c) && !inQuotes)
            {
                if (hasPart)
                {
                    parts.Add(current.ToString());
                    current.Clear();
                    hasPart = false;
                }
            }
            else
            {
                current.Append(c);
                hasPart = true;
            }
        }

        if (hasPart)
        {
            parts.Add(current.ToString());
        }

        return parts;
    }
}
