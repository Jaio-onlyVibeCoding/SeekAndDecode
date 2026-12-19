using System.Text.RegularExpressions;

namespace SeekAndDecode.Core.Listing;

/// <summary>Which part of the text a filter value must match.</summary>
public enum StarPart
{
    /// <summary>"is": the whole text.</summary>
    Whole,

    /// <summary>"starts with".</summary>
    Start,

    /// <summary>"ends with".</summary>
    End,

    /// <summary>"contains".</summary>
    Anywhere,
}

/// <summary>
/// A value typed in a filter condition, where <c>*</c> stands for any characters, also none (user 2026-11-16): "NotchLC*", "*_v2", "A*B".
/// Case-insensitive. A value without <c>*</c> keeps the plain comparisons.
/// </summary>
public static class StarPattern
{
    public static bool HasStar(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return value.Contains('*', StringComparison.Ordinal);
    }

    /// <summary>The test for <paramref name="value"/>. A null text never matches.</summary>
    public static Func<string?, bool> Matcher(string value, StarPart part)
    {
        ArgumentNullException.ThrowIfNull(value);
        if (!HasStar(value))
        {
            return part switch
            {
                StarPart.Whole => t => string.Equals(t, value, StringComparison.OrdinalIgnoreCase),
                StarPart.Start => t => t is not null && t.StartsWith(value, StringComparison.OrdinalIgnoreCase),
                StarPart.End => t => t is not null && t.EndsWith(value, StringComparison.OrdinalIgnoreCase),
                _ => t => t is not null && t.Contains(value, StringComparison.OrdinalIgnoreCase),
            };
        }

        var body = string.Join(".*", value.Split('*').Select(Regex.Escape));
        var pattern = part switch
        {
            StarPart.Whole => "^" + body + "$",
            StarPart.Start => "^" + body,
            StarPart.End => body + "$",
            _ => body,
        };

        // Non-backtracking: the time grows with the length of the text only, whatever the user types, so no timeout is needed.
        var regex = new Regex(pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline | RegexOptions.NonBacktracking);
        return t => t is not null && regex.IsMatch(t);
    }
}
