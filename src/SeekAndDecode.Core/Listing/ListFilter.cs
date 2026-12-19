using System.Globalization;
using System.Text.RegularExpressions;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Listing;

/// <summary>What a filter condition looks at (spec/30 "Filter"). The media fields need the analysis of the file (spec/40).</summary>
public enum FilterField
{
    Name,
    Extension,
    Type,
    Folder,
    Size,
    NameAlerts,
    Checked,
    VideoCodec,
    AudioCodec,
    Resolution,
    Width,
    Height,
    TotalPixels,
    AspectRatio,
    FrameRate,
    Bitrate,
    SampleRate,
    AlphaChannel,
    BitDepth,
    Interlaced,
    DurationSeconds,
    DurationFrames,
    HasAudio,
    AudioChannels,
}

/// <summary>What a filter says about a file: its value may not be known yet.</summary>
public enum FilterOutcome
{
    Match,
    NoMatch,

    /// <summary>A media condition decides and the file has no analysis (not done yet, or failed): left out and counted.</summary>
    Unknown,
}

public enum FilterOperator
{
    Contains,
    DoesNotContain,
    StartsWith,
    EndsWith,
    Is,
    IsNot,

    /// <summary>Whole name against a pattern with <c>*</c> and <c>?</c>.</summary>
    MatchesPattern,

    /// <summary>.NET regular expression, case-insensitive.</summary>
    MatchesRegex,
    AtLeast,
    AtMost,
    Between,
    Yes,
    No,
}

/// <summary>Whether a file must pass every condition or at least one.</summary>
public enum FilterMatch
{
    All,
    Any,
}

/// <summary>One line of the advanced filter: field, operator and value(s) as typed.</summary>
public sealed record FilterCondition(FilterField Field, FilterOperator Operator, string Value = "", string Value2 = "")
{
    /// <summary>True when the operator needs no typed value (yes/no fields).</summary>
    public bool HasNoValue => Operator is FilterOperator.Yes or FilterOperator.No;
}

/// <summary>The advanced filter of the Files page (spec/30): conditions combined with all/any, optionally inverted.</summary>
public sealed record ListFilter
{
    public EquatableArray<FilterCondition> Conditions { get; init; }

    public FilterMatch Match { get; init; } = FilterMatch.All;

    /// <summary>Shows the files that do NOT pass the conditions.</summary>
    public bool Invert { get; init; }

    public static ListFilter Empty { get; } = new();

    /// <summary>The operators offered for a field, the default first.</summary>
    public static IReadOnlyList<FilterOperator> OperatorsFor(FilterField field) => field switch
    {
        FilterField.Name =>
        [
            FilterOperator.Contains, FilterOperator.DoesNotContain, FilterOperator.StartsWith, FilterOperator.EndsWith, FilterOperator.Is,
            FilterOperator.MatchesPattern, FilterOperator.MatchesRegex,
        ],
        FilterField.Extension => [FilterOperator.Is, FilterOperator.IsNot],
        FilterField.Type => [FilterOperator.Is, FilterOperator.IsNot],
        FilterField.Folder => [FilterOperator.Contains, FilterOperator.DoesNotContain, FilterOperator.StartsWith],
        FilterField.Size => [FilterOperator.AtLeast, FilterOperator.AtMost, FilterOperator.Between],
        FilterField.NameAlerts or FilterField.Checked => [FilterOperator.Yes, FilterOperator.No],
        _ => MediaFieldOf(field) is { } media ? MediaCondition.OperatorsFor(media) : [],
    };

    /// <summary>The media value behind a filter field; null for the fields that need no analysis.</summary>
    public static MediaField? MediaFieldOf(FilterField field) => field switch
    {
        FilterField.VideoCodec => MediaField.VideoCodec,
        FilterField.AudioCodec => MediaField.AudioCodec,
        FilterField.Resolution => MediaField.Resolution,
        FilterField.Width => MediaField.Width,
        FilterField.Height => MediaField.Height,
        FilterField.TotalPixels => MediaField.TotalPixels,
        FilterField.AspectRatio => MediaField.AspectRatio,
        FilterField.FrameRate => MediaField.FrameRate,
        FilterField.Bitrate => MediaField.Bitrate,
        FilterField.SampleRate => MediaField.SampleRate,
        FilterField.AlphaChannel => MediaField.AlphaChannel,
        FilterField.BitDepth => MediaField.BitDepth,
        FilterField.Interlaced => MediaField.Interlaced,
        FilterField.DurationSeconds => MediaField.DurationSeconds,
        FilterField.DurationFrames => MediaField.DurationFrames,
        FilterField.HasAudio => MediaField.HasAudio,
        FilterField.AudioChannels => MediaField.AudioChannels,
        _ => null,
    };
}

/// <summary>A filter ready to test files: the quick search text AND the advanced filter. Invalid conditions are skipped and reported.</summary>
public sealed class CompiledFilter
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);
    private readonly Func<FileNode, bool>? _quick;
    private readonly List<Compiled> _conditions;
    private readonly FilterMatch _match;
    private readonly bool _invert;

    private CompiledFilter(Func<FileNode, bool>? quick, List<Compiled> conditions, FilterMatch match, bool invert, List<string> errors)
    {
        _quick = quick;
        _conditions = conditions;
        _match = match;
        _invert = invert;
        Errors = errors;
    }

    /// <summary>Messages for conditions that were skipped (bad regular expression, size that cannot be read).</summary>
    public IReadOnlyList<string> Errors { get; }

    /// <summary>False when nothing would be hidden (no quick text and no usable condition).</summary>
    public bool IsActive => _quick is not null || _conditions.Count > 0;

    /// <summary>A condition looks at analysed values, so the result changes while the analysis goes on.</summary>
    public bool UsesMedia => _conditions.Exists(c => c.NeedsMedia);

    /// <summary>The analysis can change the outcome: also a Type condition, as an .mp4 with audio only turns out to be Audio.</summary>
    public bool FollowsAnalysis => _conditions.Exists(c => c.FollowsAnalysis);

    public static CompiledFilter Compile(ListFilter? filter, string? quickText, bool searchFolders = false)
    {
        filter ??= ListFilter.Empty;
        var errors = new List<string>();
        var conditions = new List<Compiled>();
        for (var i = 0; i < filter.Conditions.Count; i++)
        {
            var test = CompileCondition(filter.Conditions[i], out var error);
            if (error is not null)
            {
                errors.Add($"Condition {i + 1}: {error}");
            }
            else if (test is not null)
            {
                {
                    var needsMedia = ListFilter.MediaFieldOf(filter.Conditions[i].Field) is not null;
                    conditions.Add(new Compiled(test, needsMedia, needsMedia || filter.Conditions[i].Field == FilterField.Type, ListFilter.MediaFieldOf(filter.Conditions[i].Field)));
                }
            }
        }

        return new CompiledFilter(CompileQuick(quickText, searchFolders), conditions, filter.Match, filter.Invert && conditions.Count > 0, errors);
    }

    public bool Matches(FileNode file) => Evaluate(file) == FilterOutcome.Match;

    /// <summary>
    /// All: one failing condition rejects, otherwise an unknown value leaves the answer open. Any: one passing condition accepts,
    /// otherwise an unknown value leaves it open. Inverting keeps an open answer open: "is not HAP" never includes a file not analysed.
    /// </summary>
    public FilterOutcome Evaluate(FileNode file)
    {
        ArgumentNullException.ThrowIfNull(file);
        if (_quick is not null && !_quick(file))
        {
            return FilterOutcome.NoMatch;
        }

        if (_conditions.Count == 0)
        {
            return FilterOutcome.Match;
        }

        var all = _match == FilterMatch.All;
        var sawUnknown = false;
        foreach (var condition in _conditions)
        {
            if (condition.NeedsMedia && (file.Media is null || (condition.Field is { } field && MediaValues.IsNotKnown(file.Media, field))))
            {
                sawUnknown = true;
                continue;
            }

            if (condition.Test(file) != all)
            {
                // Failing with "all" or passing with "any": this condition settles the answer
                return !all != _invert ? FilterOutcome.Match : FilterOutcome.NoMatch;
            }
        }

        if (sawUnknown)
        {
            return FilterOutcome.Unknown;
        }

        return all != _invert ? FilterOutcome.Match : FilterOutcome.NoMatch;
    }

    /// <summary>
    /// Quick search: name contains the text, or matches it as a pattern when it has <c>*</c> or <c>?</c>. With <paramref name="folders"/> a file also
    /// passes when one of the folders above it in the list matches: the folder is shown with everything inside it (decision R1-2).
    /// </summary>
    private static Func<FileNode, bool>? CompileQuick(string? text, bool folders)
    {
        text = text?.Trim() ?? "";
        if (text.Length == 0)
        {
            return null;
        }

        Func<string, bool> matches;
        if (text.Contains('*', StringComparison.Ordinal) || text.Contains('?', StringComparison.Ordinal))
        {
            var regex = WildcardRegex(text);
            matches = regex.IsMatch;
        }
        else
        {
            matches = name => name.Contains(text, StringComparison.OrdinalIgnoreCase);
        }

        if (!folders)
        {
            return f => matches(f.Name);
        }

        // One answer per folder: a big folder is tested once, not once per file. Filters run on the UI thread only.
        var known = new Dictionary<FolderNode, bool>();
        bool FolderMatches(FolderNode? folder)
        {
            if (folder is null)
            {
                return false;
            }

            if (!known.TryGetValue(folder, out var hit))
            {
                // A root folder shows its full path as its name: only its own name counts, so "D" does not match everything on D:
                var name = folder.IsRoot ? Path.GetFileName(folder.Name.TrimEnd('\\', '/')) : folder.Name;
                hit = (name.Length > 0 && matches(name)) || FolderMatches(folder.Parent);
                known[folder] = hit;
            }

            return hit;
        }

        return f => matches(f.Name) || FolderMatches(f.Parent);
    }

    /// <summary>Null test and null error: the condition is incomplete (empty value) and is ignored, so a new row hides nothing.</summary>
    private static Func<FileNode, bool>? CompileCondition(FilterCondition condition, out string? error)
    {
        error = null;
        if (ListFilter.MediaFieldOf(condition.Field) is { } media)
        {
            var test = MediaCondition.Compile(media, condition.Operator, condition.Value, condition.Value2, out error);
            return test is null ? null : f => f.Media is { } info && test(info);
        }

        var value = (condition.Value ?? "").Trim();
        if (!condition.HasNoValue && value.Length == 0)
        {
            return null;
        }

        switch (condition.Field)
        {
            case FilterField.Name:
                return CompileName(condition.Operator, value, out error);
            case FilterField.Extension:
            {
                var set = value.Split([',', ';', ' '], StringSplitOptions.RemoveEmptyEntries)
                    .Select(e => e.Trim().TrimStart('*').TrimStart('.'))
                    .Where(e => e.Length > 0)
                    .ToHashSet(StringComparer.OrdinalIgnoreCase);
                var stars = set.Where(StarPattern.HasStar).Select(e => StarPattern.Matcher(e, StarPart.Whole)).ToList();
                Func<FileNode, bool> isIn = stars.Count == 0
                    ? f => set.Contains(ExtensionOf(f.Name))
                    : f => set.Contains(ExtensionOf(f.Name)) || stars.Exists(m => m(ExtensionOf(f.Name)));
                return condition.Operator == FilterOperator.IsNot ? f => !isIn(f) : isIn;
            }

            case FilterField.Type:
            {
                if (!Enum.TryParse<MediaKind>(value, ignoreCase: true, out var kind) || !Enum.IsDefined(kind))
                {
                    error = $"\"{value}\" is not a type (video, image or audio).";
                    return null;
                }

                return condition.Operator == FilterOperator.IsNot ? f => f.EffectiveKind != kind : f => f.EffectiveKind == kind;
            }

            case FilterField.Folder:
            {
                var matches = StarPattern.Matcher(value, condition.Operator == FilterOperator.StartsWith ? StarPart.Start : StarPart.Anywhere);
                return condition.Operator == FilterOperator.DoesNotContain ? f => !matches(FolderOf(f)) : f => matches(FolderOf(f));
            }

            case FilterField.Size:
                return CompileSize(condition, value, out error);
            case FilterField.NameAlerts:
                return condition.Operator == FilterOperator.No ? f => !f.Alerts.HasIssues : f => f.Alerts.HasIssues;
            case FilterField.Checked:
                return condition.Operator == FilterOperator.No ? f => !f.IsChecked : f => f.IsChecked;
            default:
                return null;
        }
    }

    private static Func<FileNode, bool>? CompileName(FilterOperator op, string value, out string? error)
    {
        error = null;
        switch (op)
        {
            case FilterOperator.DoesNotContain:
            {
                var contains = StarPattern.Matcher(value, StarPart.Anywhere);
                return f => !contains(f.Name);
            }

            case FilterOperator.StartsWith:
                return NameMatcher(value, StarPart.Start);
            case FilterOperator.EndsWith:
                return NameMatcher(value, StarPart.End);
            case FilterOperator.Is:
                return NameMatcher(value, StarPart.Whole);
            case FilterOperator.MatchesPattern:
            {
                var regex = WildcardRegex(value);
                return f => regex.IsMatch(f.Name);
            }

            case FilterOperator.MatchesRegex:
                try
                {
                    var regex = new Regex(value, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, RegexTimeout);
                    return f => SafeMatch(regex, f.Name);
                }
                catch (ArgumentException ex)
                {
                    error = $"the regular expression is not valid ({ex.Message.Split('\n')[0].Trim()}).";
                    return null;
                }

            default:
                return NameMatcher(value, StarPart.Anywhere);
        }
    }

    /// <summary>A name condition; <c>*</c> in the value stands for any characters (user 2026-11-16).</summary>
    private static Func<FileNode, bool> NameMatcher(string value, StarPart part)
    {
        var matches = StarPattern.Matcher(value, part);
        return f => matches(f.Name);
    }

    private static Func<FileNode, bool>? CompileSize(FilterCondition condition, string value, out string? error)
    {
        error = null;
        if (!TryParseSize(value, out var first))
        {
            error = $"\"{value}\" is not a size (examples: 700 MB, 1.5 GB, 500 KB).";
            return null;
        }

        switch (condition.Operator)
        {
            case FilterOperator.AtMost:
                return f => f.Size <= first;
            case FilterOperator.Between:
            {
                var second = (condition.Value2 ?? "").Trim();
                if (second.Length == 0)
                {
                    return null;
                }

                if (!TryParseSize(second, out var last))
                {
                    error = $"\"{second}\" is not a size (examples: 700 MB, 1.5 GB, 500 KB).";
                    return null;
                }

                var (min, max) = first <= last ? (first, last) : (last, first);
                return f => f.Size >= min && f.Size <= max;
            }

            default:
                return f => f.Size >= first;
        }
    }

    /// <summary>"700 MB", "1.5GB", "500 kb", "12345" (bytes). Base 1024 like the Size column; dot as decimal separator.</summary>
    public static bool TryParseSize(string? text, out long bytes)
    {
        bytes = 0;
        var t = (text ?? "").Trim().Replace(',', '.').ToUpperInvariant();
        var end = 0;
        while (end < t.Length && (char.IsDigit(t[end]) || t[end] == '.'))
        {
            end++;
        }

        if (end == 0 || !double.TryParse(t[..end], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var number))
        {
            return false;
        }

        var factor = t[end..].Trim() switch
        {
            "" or "B" or "BYTE" or "BYTES" => 1d,
            "K" or "KB" => 1024d,
            "M" or "MB" => 1024d * 1024,
            "G" or "GB" => 1024d * 1024 * 1024,
            "T" or "TB" => 1024d * 1024 * 1024 * 1024,
            _ => -1d,
        };
        if (factor < 0 || number * factor > long.MaxValue)
        {
            return false;
        }

        bytes = (long)Math.Round(number * factor);
        return true;
    }

    private static bool SafeMatch(Regex regex, string text)
    {
        try
        {
            return regex.IsMatch(text);
        }
        catch (RegexMatchTimeoutException)
        {
            return false;
        }
    }

    private static Regex WildcardRegex(string pattern) =>
        new("^" + Regex.Escape(pattern).Replace(@"\*", ".*", StringComparison.Ordinal).Replace(@"\?", ".", StringComparison.Ordinal) + "$",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Singleline);

    private static string ExtensionOf(string name)
    {
        var dot = name.LastIndexOf('.');
        return dot < 0 ? "" : name[(dot + 1)..];
    }

    private static string FolderOf(FileNode file) => file.Parent?.Path ?? "";

    private sealed record Compiled(Func<FileNode, bool> Test, bool NeedsMedia, bool FollowsAnalysis, MediaField? Field);
}

/// <summary>A filter saved with a name (Settings, spec/30).</summary>
public sealed record SavedFilter(string Name, ListFilter Filter);
