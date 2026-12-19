using System.Text.Json;

namespace SeekAndDecode.Core.Tools;

/// <summary>
/// What the next and previous buttons of the player get: the file to load, or a message for its window. Exactly one is set.
/// <paramref name="AudioPicture"/>: with a file, the picture mpv shows when the file has none of its own (<see cref="PlayerCommand.AudioPictureFor"/>).
/// </summary>
public sealed record PlayerListStep(string? File, string? Message, string? AudioPicture = null);

/// <summary>The window of a player asks for the file next to the one it plays. Called from a background thread; the answer comes from the list as it is now.</summary>
public delegate Task<PlayerListStep> PlayerListQuestion(string current, bool forward);

/// <summary>A button of the player asking for a file in the list (spec/50): the message mpv sends and what goes back. No I/O.</summary>
public static class PlayerList
{
    private const string MessageName = "seekanddecode";
    private const string NextWord = "next";
    private const string PreviousWord = "previous";

    public const string NextCommand = "script-message " + MessageName + " " + NextWord + " ${path:}";
    public const string PreviousCommand = "script-message " + MessageName + " " + PreviousWord + " ${path:}";

    /// <summary>The file above or below in the list as shown: filters, sorting and closed folders count, because the user goes by what the list shows.</summary>
    public static PlayerListStep Step(IEnumerable<string> shownFiles, string current, bool forward)
    {
        ArgumentNullException.ThrowIfNull(shownFiles);
        ArgumentNullException.ThrowIfNull(current);
        var files = shownFiles as IList<string> ?? [.. shownFiles];
        var index = -1;
        for (var i = 0; i < files.Count && index < 0; i++)
        {
            if (string.Equals(files[i], current, StringComparison.OrdinalIgnoreCase))
            {
                index = i;
            }
        }

        if (index < 0)
        {
            return new PlayerListStep(null, "This file is not in the list");
        }

        var neighbour = forward ? index + 1 : index - 1;
        return neighbour < 0 ? new PlayerListStep(null, "First file in the list")
            : neighbour >= files.Count ? new PlayerListStep(null, "Last file in the list")
            : new PlayerListStep(files[neighbour], null);
    }

    /// <summary>A line from mpv: is it a button asking for a file? <paramref name="current"/> is empty when mpv could not load the last file. Anything else on the line is ignored.</summary>
    public static bool TryReadRequest(string line, out bool forward, out string current)
    {
        ArgumentNullException.ThrowIfNull(line);
        forward = false;
        current = "";
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("event", out var name) || name.ValueKind != JsonValueKind.String || name.GetString() != "client-message"
                || !root.TryGetProperty("args", out var args) || args.ValueKind != JsonValueKind.Array || args.GetArrayLength() < 2
                || args[0].ValueKind != JsonValueKind.String || args[0].GetString() != MessageName
                || args[1].ValueKind != JsonValueKind.String)
            {
                return false;
            }

            var word = args[1].GetString();
            if (word is not (NextWord or PreviousWord))
            {
                return false;
            }

            forward = word == NextWord;
            current = args.GetArrayLength() > 2 && args[2].ValueKind == JsonValueKind.String ? args[2].GetString() ?? "" : "";
            return true;
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>A line from mpv saying that a file could not be played; <see cref="IsFileLoaded"/> says the opposite.</summary>
    public static bool IsLoadFailure(string line) => ReadsEvent(line, "end-file", "error");

    public static bool IsFileLoaded(string line) => ReadsEvent(line, "file-loaded", null);

    private static bool ReadsEvent(string line, string name, string? reason)
    {
        ArgumentNullException.ThrowIfNull(line);
        try
        {
            using var document = JsonDocument.Parse(line);
            var root = document.RootElement;
            return root.ValueKind == JsonValueKind.Object
                && root.TryGetProperty("event", out var found) && found.ValueKind == JsonValueKind.String && found.GetString() == name
                && (reason is null || (root.TryGetProperty("reason", out var why) && why.ValueKind == JsonValueKind.String && why.GetString() == reason));
        }
        catch (JsonException)
        {
            return false;
        }
    }

    /// <summary>On the video when a file of the list could not be read and the next one plays instead.</summary>
    public static string SkippedMessage(string file)
    {
        ArgumentNullException.ThrowIfNull(file);
        return $"Skipped, cannot be read: {file[(file.LastIndexOfAny(['\\', '/']) + 1)..]}";
    }

    /// <summary>
    /// The line to send to mpv for an answer. The picture for audio files is an option of that file only (index -1: no place in the playlist, as replace
    /// ignores it), so the next file does not keep it. Its path goes in mpv's <c>%length%</c> form: a comma or an equals sign in it stays part of the path.
    /// </summary>
    public static string CommandFor(PlayerListStep step)
    {
        ArgumentNullException.ThrowIfNull(step);
        string[] command = step.File is not { } file ? ["show-text", step.Message ?? ""]
            : step.AudioPicture is { Length: > 0 } picture ? ["loadfile", file, "replace", "-1", "cover-art-files-append=" + Quoted(picture)]
            : ["loadfile", file, "replace"];
        return JsonSerializer.Serialize(new Dictionary<string, string[]> { ["command"] = command });
    }

    /// <summary>mpv's quoting of a value in a list of options: its length in UTF-8 bytes between percent signs, then the value as it is.</summary>
    public static string Quoted(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return $"%{System.Text.Encoding.UTF8.GetByteCount(value)}%{value}";
    }

    /// <summary>
    /// The arguments with the pipe mpv listens on, among its options: before the first <c>--</c> (end of the options) or <c>--{</c> (the options of one file),
    /// as after those it would be a file or an option of that file only.
    /// </summary>
    public static IReadOnlyList<string> WithPipe(IReadOnlyList<string> arguments, string pipeName)
    {
        ArgumentNullException.ThrowIfNull(arguments);
        ArgumentException.ThrowIfNullOrEmpty(pipeName);
        var result = arguments.ToList();
        var end = result.FindIndex(a => a is "--" or "--{");
        result.Insert(end < 0 ? result.Count : end, $@"--input-ipc-server=\\.\pipe\{pipeName}");
        return result;
    }
}
