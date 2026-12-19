using System.Globalization;

namespace SeekAndDecode.Core.FileNames;

public enum FilenameIssueKind
{
    Space,
    NonAscii,
    DisallowedSymbol,
    ExtraForbidden,
    CustomPattern,
    NameTooLong,
    PathTooLong,
}

/// <summary>
/// One problem found in a name. <see cref="Index"/>/<see cref="Length"/> are UTF-16 offsets into the checked name (for colouring);
/// <see cref="Position"/> is the 1-based character position as the user counts it (text elements, so an emoji or e + accent is one).
/// For <see cref="FilenameIssueKind.PathTooLong"/> the offsets cover the whole name.
/// </summary>
public sealed record FilenameIssue(FilenameIssueKind Kind, int Index, int Length, int Position, string Text)
{
    /// <summary>Short reason for tooltips, e.g. "symbol not allowed: &amp;".</summary>
    public string Reason => Kind switch
    {
        FilenameIssueKind.Space => Text == " " ? "contains a space" : $"contains a whitespace character ({CodePoints(Text)})",
        FilenameIssueKind.NonAscii => $"accented or non-ASCII character: {Text}",
        FilenameIssueKind.DisallowedSymbol => IsVisible(Text) ? $"symbol not allowed: {Text}" : $"control character not allowed ({CodePoints(Text)})",
        FilenameIssueKind.ExtraForbidden => $"forbidden character: {Text}",
        FilenameIssueKind.CustomPattern => $"matches the custom pattern: {Text}",
        FilenameIssueKind.NameTooLong => "name too long",
        FilenameIssueKind.PathTooLong => "full path too long",
        _ => Kind.ToString(),
    };

    /// <summary>One-word label for the "Name alerts" column ("space, accent").</summary>
    public string ShortLabel => ShortLabelOf(Kind);

    public static string ShortLabelOf(FilenameIssueKind kind) => kind switch
    {
        FilenameIssueKind.Space => "space",
        FilenameIssueKind.NonAscii => "accent",
        FilenameIssueKind.DisallowedSymbol => "symbol",
        FilenameIssueKind.ExtraForbidden => "forbidden",
        FilenameIssueKind.CustomPattern => "pattern",
        FilenameIssueKind.NameTooLong => "length",
        FilenameIssueKind.PathTooLong => "path",
        _ => kind.ToString(),
    };

    private static bool IsVisible(string text) => !text.Any(char.IsControl);

    private static string CodePoints(string text) =>
        string.Join(" ", text.EnumerateRunes().Select(r => "U+" + r.Value.ToString("X4", CultureInfo.InvariantCulture)));
}
