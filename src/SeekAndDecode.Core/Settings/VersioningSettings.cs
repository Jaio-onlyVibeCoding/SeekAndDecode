using SeekAndDecode.Core.Collections;

namespace SeekAndDecode.Core.Settings;

/// <summary>What the Versioning button checks (decision R5-2): the older versions of each file, or only the latest one.</summary>
public enum VersioningCheck
{
    /// <summary>Every version except the highest gets a check mark; the highest is unchecked.</summary>
    Older,

    /// <summary>Only the highest version gets a check mark; the older ones are unchecked.</summary>
    Latest,
}

/// <summary>
/// Settings > Versioning (decision R5-2, after the file versioning of PIXERA; requests 6): a version tag is the suffix begin and a number at
/// the end of the name, before the extension, optionally followed by one of the suffix ends ("clip_v002.mov", "clip_v002_frame458.mov" with
/// the defaults). Files with the same name before the tag are versions of one file, in the same folder unless Across folders is on, whatever
/// their extension except the ones kept apart; a name without the tag is version 0.
/// </summary>
public sealed record VersioningSettings
{
    public const string DefaultSuffixBegin = "_v";

    /// <summary>In a suffix end, any whole number: "_frame&lt;n&gt;" matches "_frame458" and "_frame1134".</summary>
    public const string NumberMark = "<n>";

    public const string DefaultSuffixEnd = "_frame" + NumberMark;

    /// <summary>The default of Kept apart; only a default of the field, the user can clear it.</summary>
    public const string DefaultSeparateExtensions = "wav, mp3";

    /// <summary>Longer suffixes are cut: a file name has room for little more.</summary>
    public const int MaxSuffixLength = 32;

    /// <summary>At most this many suffix ends.</summary>
    public const int MaxSuffixEnds = 8;

    /// <summary>At most this many extensions are kept apart.</summary>
    public const int MaxSeparateExtensions = 32;

    /// <summary>The text just before the number; empty turns versioning off.</summary>
    public string SuffixBegin { get; init; } = DefaultSuffixBegin;

    /// <summary>
    /// The texts that may follow the number at the end of the name, one or the other (requests 6); the number may also end the name.
    /// <see cref="NumberMark"/> stands for any whole number.
    /// </summary>
    public EquatableArray<string> SuffixEnds { get; init; } = [DefaultSuffixEnd];

    /// <summary>
    /// The extensions kept apart (requests 6): files with one of them are versions only of files with the same extension. Written "wav, mp3";
    /// any other extension does not count.
    /// </summary>
    public string SeparateExtensions { get; init; } = DefaultSeparateExtensions;

    /// <summary>Files in different folders can be versions of one file (requests 6); off: only in the same folder.</summary>
    public bool AcrossFolders { get; init; }

    /// <summary>The suffixes and the names match only with the same capital letters (off: "_V2" and "_v01" are both versions).</summary>
    public bool CaseSensitive { get; init; }

    public VersioningCheck Check { get; init; } = VersioningCheck.Older;

    /// <summary>Versioning is off without a suffix begin.</summary>
    public bool IsOn => SuffixBegin.Length > 0;

    /// <summary>The extensions kept apart, lower case with their dot.</summary>
    public IReadOnlySet<string> SeparateExtensionSet() =>
        new HashSet<string>(SplitExtensions(SeparateExtensions).Select(e => "." + e), StringComparer.Ordinal);

    /// <summary>".WAV mp3;.wav" gives "wav", "mp3": separators are spaces, commas and semicolons; dots and capital letters do not count.</summary>
    public static IReadOnlyList<string> SplitExtensions(string? text) =>
        [.. (text ?? "").Split([' ', ',', ';', '\t'], StringSplitOptions.RemoveEmptyEntries)
            .Select(e => e.TrimStart('.').ToLowerInvariant())
            .Where(e => e.Length > 0 && e.Length <= MaxSuffixLength && e.IndexOfAny(['\\', '/', '*', '?', '.']) < 0)
            .Distinct(StringComparer.Ordinal)
            .Take(MaxSeparateExtensions)];

    /// <summary>Missing values from an old file get the defaults, long texts are cut, empty and repeated suffix ends go, an unknown choice is Older.</summary>
    public VersioningSettings Normalized() => this with
    {
        SuffixBegin = Cut(SuffixBegin),
        SuffixEnds = [.. SuffixEnds.Select(Cut).Where(e => e.Length > 0).Distinct(StringComparer.Ordinal).Take(MaxSuffixEnds)],
        SeparateExtensions = string.Join(", ", SplitExtensions(SeparateExtensions)),
        Check = Enum.IsDefined(Check) ? Check : VersioningCheck.Older,
    };

    private static string Cut(string? text) => text is null ? "" : text.Length > MaxSuffixLength ? text[..MaxSuffixLength] : text;
}
