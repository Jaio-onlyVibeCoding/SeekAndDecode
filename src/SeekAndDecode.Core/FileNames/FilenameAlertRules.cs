namespace SeekAndDecode.Core.FileNames;

/// <summary>
/// Filename alert criteria (spec/45). Serializable and part of the settings; defaults = spec/45 "Default criteria"
/// plus decision 10 (folder-name and path-length checks off).
/// </summary>
public sealed record FilenameAlertRules
{
    public const string DefaultAllowedSymbols = ".-_";
    public const string DefaultAlertColor = "#FFB020";
    public const int MinLengthLimit = 1;
    public const int MaxLengthLimit = 32767;

    /// <summary>Master switch "Enable filename alerts".</summary>
    public bool Enabled { get; init; } = true;

    /// <summary>Any whitespace (leading/trailing, non-breaking spaces included).</summary>
    public bool CheckSpaces { get; init; } = true;

    /// <summary>Accented or other non-ASCII characters (NFC and NFD forms, emoji, CJK, ...).</summary>
    public bool CheckNonAscii { get; init; } = true;

    /// <summary>Symbols outside ASCII letters, digits and <see cref="AllowedSymbols"/>.</summary>
    public bool CheckDisallowedSymbols { get; init; } = true;

    /// <summary>Symbols allowed besides letters and digits, as a plain string of characters (default <c>.-_</c>).</summary>
    public string AllowedSymbols { get; init; } = DefaultAllowedSymbols;

    public bool CheckMaxNameLength { get; init; }

    /// <summary>Maximum file name length in characters (UTF-16 code units, as Windows counts them).</summary>
    public int MaxNameLength { get; init; } = 100;

    public bool CheckMaxPathLength { get; init; }

    /// <summary>Maximum full path length in characters.</summary>
    public int MaxPathLength { get; init; } = 260;

    /// <summary>Characters always flagged, even when otherwise allowed. Empty = criterion off.</summary>
    public string ExtraForbiddenCharacters { get; init; } = "";

    /// <summary>Advanced custom regular expression; every match is flagged. Empty = criterion off; an invalid pattern is ignored.</summary>
    public string CustomPattern { get; init; } = "";

    /// <summary>Also check folder names (applied by the list, not by the checker).</summary>
    public bool CheckFolderNames { get; init; }

    /// <summary>Alert colour as <c>#RRGGBB</c>.</summary>
    public string AlertColor { get; init; } = DefaultAlertColor;

    public static FilenameAlertRules Defaults { get; } = new();
}
