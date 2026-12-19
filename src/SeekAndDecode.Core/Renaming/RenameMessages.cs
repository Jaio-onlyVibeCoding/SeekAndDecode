namespace SeekAndDecode.Core.Renaming;

/// <summary>Texts of rename results that need more than a fixed string (spec/35).</summary>
public static class RenameMessages
{
    /// <summary>Start of the message for a file that is open in another program; the dialog uses it to offer Task Manager.</summary>
    public const string InUsePrefix = "Open in ";

    /// <summary>
    /// "Open in Adobe Premiere Pro (Premiere.exe): close the file there, then rename again", or "another program" when Windows does
    /// not say which one. At most three programs are named.
    /// </summary>
    public static string InUse(IReadOnlyList<string>? programs, string action = "rename")
    {
        var names = (programs ?? []).Where(p => !string.IsNullOrWhiteSpace(p)).Select(p => p.Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var who = names.Count switch
        {
            0 => "another program",
            <= 3 => string.Join(", ", names),
            _ => $"{string.Join(", ", names.Take(3))} and {names.Count - 3} more",
        };
        return $"{InUsePrefix}{who}: close the file there, then {action} again";
    }

    /// <summary>Short text for the Status column (user 2026-11-04): the full reason stays in the tooltip and under the result.</summary>
    public const string InUseStatus = "Open in a program";

    /// <summary>Status column text for a file the last run could not rename.</summary>
    public static string FailedStatus(string error) => IsInUse(error) ? InUseStatus : $"Not renamed: {error}";

    public static bool IsInUse(string? error) => error is not null && error.StartsWith(InUsePrefix, StringComparison.Ordinal);
}
