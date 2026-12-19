using SeekAndDecode.Core.Collections;

namespace SeekAndDecode.Core.Settings;

/// <summary>What one file extension plays with (spec/50): its own program or the default player, or no player at all.</summary>
/// <param name="Extension">Without the dot, lower case.</param>
/// <param name="PlayerPath">Empty: the default player.</param>
/// <param name="Arguments">Used with <paramref name="PlayerPath"/> only.</param>
/// <param name="Disabled">No player action for these files. Saved as "disabled" so that a missing key means on.</param>
public sealed record PlayerOverride(string Extension, string PlayerPath = "", string Arguments = "", bool Disabled = false);

/// <summary>Settings > Players and MediaInfo (spec/50). Everything empty means the bundled mpv and MediaInfo found by itself.</summary>
public sealed record PlayerSettings
{
    /// <summary>Empty: the bundled mpv.</summary>
    public string DefaultPlayerPath { get; init; } = "";

    public string DefaultPlayerArguments { get; init; } = "";

    public EquatableArray<PlayerOverride> Overrides { get; init; }

    /// <summary>Empty: looked for in the usual install folders.</summary>
    public string MediaInfoPath { get; init; } = "";

    /// <summary>A path copied from Explorer has quotes around it; a program with a path that can never work stays as typed, so the row says it is not found.</summary>
    public PlayerSettings Normalized() => this with
    {
        DefaultPlayerPath = CleanPath(DefaultPlayerPath),
        DefaultPlayerArguments = (DefaultPlayerArguments ?? "").Trim(),
        MediaInfoPath = CleanPath(MediaInfoPath),
        Overrides = new EquatableArray<PlayerOverride>(Overrides
            .Where(o => o is not null)
            .Select(o => new PlayerOverride(CleanExtension(o.Extension), CleanPath(o.PlayerPath), (o.Arguments ?? "").Trim(), o.Disabled))
            .Where(o => o.Extension.Length > 0)
            .DistinctBy(o => o.Extension, StringComparer.Ordinal)),
    };

    public static string CleanExtension(string? extension)
    {
        var clean = (extension ?? "").Trim().TrimStart('*').TrimStart('.').ToLowerInvariant();
        return clean.All(c => char.IsLetterOrDigit(c) || c is '_' or '-') ? clean : "";
    }

    private static string CleanPath(string? path) => (path ?? "").Trim().Trim('"').Trim();
}
