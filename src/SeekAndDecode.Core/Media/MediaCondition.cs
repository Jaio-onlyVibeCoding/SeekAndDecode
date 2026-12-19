using System.Globalization;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Core.Media;

/// <summary>
/// One comparison on a media value, shared by the highlight rules (spec/40) and the filter (spec/30).
/// An empty value (not applicable or not reported) passes only the negative text operators ("is not", "does not contain").
/// </summary>
public static class MediaCondition
{
    /// <summary>Frame rates compare with a tolerance: 29.97 also means 30000/1001.</summary>
    public const double FrameRateTolerance = 0.01;

    /// <summary>The duration is shown rounded to the second: what is typed compares like what is shown.</summary>
    private const double DurationTolerance = 0.5;

    private const double NumberTolerance = 1e-6;

    /// <summary>How an operator reads in the boxes of a condition and in the tooltips of the rules.</summary>
    public static string OperatorLabel(FilterOperator op) => op switch
    {
        FilterOperator.Contains => "contains",
        FilterOperator.DoesNotContain => "does not contain",
        FilterOperator.StartsWith => "starts with",
        FilterOperator.EndsWith => "ends with",
        FilterOperator.Is => "is",
        FilterOperator.IsNot => "is not",
        FilterOperator.MatchesPattern => "matches pattern (* ?)",
        FilterOperator.MatchesRegex => "matches regular expression",
        FilterOperator.AtLeast => "is at least",
        FilterOperator.AtMost => "is at most",
        FilterOperator.Between => "is between",
        FilterOperator.Yes => "yes",
        FilterOperator.No => "no",
        _ => op.ToString(),
    };

    /// <summary>The operators offered for a field, the default first.</summary>
    public static IReadOnlyList<FilterOperator> OperatorsFor(MediaField field) => MediaValues.KindOf(field) switch
    {
        MediaValueKind.Text => [FilterOperator.Is, FilterOperator.IsNot, FilterOperator.Contains, FilterOperator.DoesNotContain],
        MediaValueKind.Number => [FilterOperator.AtLeast, FilterOperator.AtMost, FilterOperator.Between, FilterOperator.Is],
        _ => [FilterOperator.Yes, FilterOperator.No],
    };

    /// <summary>The operators of the highlight rules (spec/40), the default first. Filters keep <see cref="OperatorsFor"/>.</summary>
    public static IReadOnlyList<FilterOperator> RuleOperatorsFor(MediaField field) => MediaValues.KindOf(field) switch
    {
        MediaValueKind.Text => [FilterOperator.Is, FilterOperator.IsNot],
        MediaValueKind.Number => [FilterOperator.AtLeast, FilterOperator.AtMost, FilterOperator.Between, FilterOperator.Is, FilterOperator.IsNot],
        _ => [FilterOperator.Yes, FilterOperator.No],
    };

    /// <summary>A rule saved with an operator that rules no longer offer: "contains" becomes "is", "does not contain" becomes "is not", the value stays.</summary>
    public static FilterOperator RuleOperator(MediaField field, FilterOperator op)
    {
        var allowed = RuleOperatorsFor(field);
        var mapped = (MediaValues.KindOf(field), op) switch
        {
            (MediaValueKind.Text, FilterOperator.Contains) => FilterOperator.Is,
            (MediaValueKind.Text, FilterOperator.DoesNotContain) => FilterOperator.IsNot,
            _ => op,
        };
        return allowed.Contains(mapped) ? mapped : allowed[0];
    }

    /// <summary>Like <see cref="Compile"/> for a highlight rule: its operators, among them "is not" on numbers.</summary>
    public static Func<MediaInfo, bool>? CompileRule(MediaField field, FilterOperator op, string? value, string? value2, out string? error) =>
        CompileWith(field, RuleOperator(field, op), value, value2, out error);

    /// <summary>
    /// A test for the values typed. Null test and null error: the value is still empty, so the condition does nothing yet.
    /// An operator that does not suit the field falls back to the field's default.
    /// </summary>
    public static Func<MediaInfo, bool>? Compile(MediaField field, FilterOperator op, string? value, string? value2, out string? error)
    {
        var allowed = OperatorsFor(field);
        return CompileWith(field, allowed.Contains(op) ? op : allowed[0], value, value2, out error);
    }

    private static Func<MediaInfo, bool>? CompileWith(MediaField field, FilterOperator op, string? value, string? value2, out string? error)
    {
        error = null;
        switch (MediaValues.KindOf(field))
        {
            case MediaValueKind.YesNo:
            {
                var wanted = op == FilterOperator.Yes;
                return info => MediaValues.Read(info, field).Flag == wanted;
            }

            case MediaValueKind.Text:
                return CompileText(field, op, value);
            default:
                return CompileNumber(field, op, value, value2, out error);
        }
    }

    private static Func<MediaInfo, bool>? CompileText(MediaField field, FilterOperator op, string? value)
    {
        var wanted = Normalize(field, value);
        if (wanted.Length == 0)
        {
            return null;
        }

        // * stands for any characters, also none (user 2026-11-16): "NotchLC*".
        var contains = op is FilterOperator.Contains or FilterOperator.DoesNotContain;
        var matches = StarPattern.Matcher(wanted, contains ? StarPart.Anywhere : StarPart.Whole);
        return op is FilterOperator.IsNot or FilterOperator.DoesNotContain
            ? info => !matches(Normalize(field, MediaValues.Read(info, field).Text))
            : info => matches(Normalize(field, MediaValues.Read(info, field).Text));
    }

    /// <summary>"1920 x 1080" and "1920X1080" mean the same resolution.</summary>
    private static string Normalize(MediaField field, string? text)
    {
        var trimmed = (text ?? "").Trim();
        return field == MediaField.Resolution ? trimmed.Replace(" ", "", StringComparison.Ordinal) : trimmed;
    }

    private static Func<MediaInfo, bool>? CompileNumber(MediaField field, FilterOperator op, string? value, string? value2, out string? error)
    {
        error = null;
        var first = (value ?? "").Trim();
        if (first.Length == 0)
        {
            return null;
        }

        if (!TryParseFor(field, first, out var low))
        {
            error = NotANumber(field, first);
            return null;
        }

        var tolerance = field switch
        {
            MediaField.FrameRate => FrameRateTolerance,
            MediaField.DurationSeconds => DurationTolerance,
            _ => NumberTolerance,
        };
        switch (op)
        {
            case FilterOperator.AtMost:
                return info => MediaValues.Read(info, field).Number is { } n && n <= low + tolerance;
            case FilterOperator.Is:
                return info => MediaValues.Read(info, field).Number is { } n && Math.Abs(n - low) <= tolerance;
            case FilterOperator.IsNot:
                return info => MediaValues.Read(info, field).Number is { } n && Math.Abs(n - low) > tolerance;
            case FilterOperator.Between:
            {
                var second = (value2 ?? "").Trim();
                if (second.Length == 0)
                {
                    return null;
                }

                if (!TryParseFor(field, second, out var high))
                {
                    error = NotANumber(field, second);
                    return null;
                }

                var (min, max) = low <= high ? (low, high) : (high, low);
                return info => MediaValues.Read(info, field).Number is { } n && n >= min - tolerance && n <= max + tolerance;
            }

            default:
                return info => MediaValues.Read(info, field).Number is { } n && n >= low - tolerance;
        }
    }

    private static string NotANumber(MediaField field, string text) => field == MediaField.DurationSeconds
        ? $"\"{text}\" is not a duration: write it like 00:04:31, 4:31 or 271 (seconds)."
        : $"\"{text}\" is not a number for {MediaValues.DisplayName(field)}. Use a dot for decimals, like 29.97.";

    private static bool TryParseFor(MediaField field, string text, out double number) =>
        field == MediaField.DurationSeconds ? TryParseDuration(text, out number) : TryParseNumber(text, out number);

    /// <summary>"00:04:31", "4:31", "1:02:05.5" or plain seconds.</summary>
    public static bool TryParseDuration(string? text, out double seconds)
    {
        seconds = 0;
        var parts = (text ?? "").Trim().Split(':');
        if (parts.Length == 1)
        {
            return TryParseNumber(parts[0], out seconds);
        }

        if (parts.Length > 3)
        {
            return false;
        }

        foreach (var (part, index) in parts.Select((p, i) => (p, i)))
        {
            var isLast = index == parts.Length - 1;
            var style = isLast ? NumberStyles.AllowDecimalPoint : NumberStyles.None;
            if (!double.TryParse(part, style, CultureInfo.InvariantCulture, out var value) || (index > 0 && value >= 60))
            {
                seconds = 0;
                return false;
            }

            seconds = (seconds * 60) + value;
        }

        return true;
    }

    /// <summary>A comma only separates groups of three digits: "29,97" must not silently become 2997.</summary>
    private static bool HasValidThousands(string text)
    {
        var comma = text.IndexOf(',');
        if (comma < 0)
        {
            return true;
        }

        var integerEnd = comma;
        while (integerEnd < text.Length && (char.IsAsciiDigit(text[integerEnd]) || text[integerEnd] == ','))
        {
            integerEnd++;
        }

        var groups = text[..integerEnd].Split(',');
        return groups[0].Length is >= 1 and <= 3 && groups[0].All(char.IsAsciiDigit) && groups.Skip(1).All(g => g.Length == 3);
    }

    /// <summary>"1920", "29.97", "1,920" (thousands), "8 Mb/s", "128 kb/s", "48 kHz".</summary>
    public static bool TryParseNumber(string? text, out double number)
    {
        number = 0;
        var trimmed = (text ?? "").Trim();
        if (!HasValidThousands(trimmed))
        {
            return false;
        }

        var t = trimmed.Replace(",", "", StringComparison.Ordinal);
        var end = 0;
        while (end < t.Length && (char.IsAsciiDigit(t[end]) || t[end] == '.'))
        {
            end++;
        }

        if (end == 0 || !double.TryParse(t.AsSpan(0, end), NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var parsed))
        {
            return false;
        }

        var unit = t[end..].Trim();
        double? factor = unit.Length == 0
            ? 1
            : unit.ToUpperInvariant() switch
            {
                "K" or "KB/S" or "KBPS" or "KHZ" or "KBIT/S" => 1_000d,
                "M" or "MB/S" or "MBPS" or "MHZ" or "MBIT/S" => 1_000_000d,
                "G" or "GB/S" or "GBPS" or "GBIT/S" => 1_000_000_000d,
                "B/S" or "BPS" or "HZ" or "FPS" or "S" or "PX" => 1d,
                _ => null,
            };
        if (factor is null)
        {
            return false;
        }

        number = parsed * factor.Value;
        return true;
    }
}
