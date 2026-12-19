using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace SeekAndDecode.Core.FileNames;

/// <summary>
/// Pure filename-alert logic (spec/45). The name is checked as stored: NFD is not converted to NFC, and both forms count as accented
/// (a base letter followed by combining marks is one text element containing non-ASCII code units).
/// </summary>
public sealed class FilenameChecker
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(200);

    private readonly FilenameAlertRules _rules;
    private readonly Regex? _custom;
    private volatile bool _patternGaveUp;

    private FilenameChecker(FilenameAlertRules rules)
    {
        _rules = rules;
        _custom = TryCreateRegex(rules.CustomPattern, out var regex, out _) ? regex : null;
    }

    /// <summary>Prepares the rules once (the custom pattern is compiled) for checking many names.</summary>
    public static FilenameChecker Create(FilenameAlertRules rules) => new(rules ?? throw new ArgumentNullException(nameof(rules)));

    /// <summary>Checks one name with <paramref name="rules"/>. <paramref name="fullPath"/> is only used by the path-length criterion.</summary>
    public static FilenameCheckResult Check(string name, FilenameAlertRules rules, string? fullPath = null) =>
        Create(rules).Check(name, fullPath);

    /// <summary>True when <paramref name="pattern"/> is empty or a valid regular expression; otherwise <paramref name="error"/> says why.</summary>
    public static bool IsValidPattern(string? pattern, out string? error)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            error = null;
            return true;
        }

        return TryCreateRegex(pattern, out _, out error);
    }

    /// <summary>The custom pattern ran out of time on a name and is no longer used by this checker: the other checks go on.</summary>
    public bool PatternGaveUp => _patternGaveUp;

    public FilenameCheckResult Check(string name, string? fullPath = null)
    {
        ArgumentNullException.ThrowIfNull(name);
        if (!_rules.Enabled || name.Length == 0)
        {
            return FilenameCheckResult.None;
        }

        var issues = new List<FilenameIssue>();
        CheckCharacters(name, issues);
        CheckCustomPattern(name, issues);
        CheckLengths(name, fullPath, issues);
        return issues.Count == 0 ? FilenameCheckResult.None : new FilenameCheckResult(issues);
    }

    private void CheckCharacters(string name, List<FilenameIssue> issues)
    {
        var position = 0;
        var enumerator = StringInfo.GetTextElementEnumerator(name);
        while (enumerator.MoveNext())
        {
            position++;
            var element = enumerator.GetTextElement();
            var index = enumerator.ElementIndex;
            var kind = Classify(element);
            if (kind is { } k)
            {
                issues.Add(new FilenameIssue(k, index, element.Length, position, element));
            }
        }
    }

    private FilenameIssueKind? Classify(string element)
    {
        if (_rules.ExtraForbiddenCharacters.Length > 0 && element.Any(c => _rules.ExtraForbiddenCharacters.Contains(c, StringComparison.Ordinal)))
        {
            return FilenameIssueKind.ExtraForbidden;
        }

        if (element.All(char.IsWhiteSpace))
        {
            return _rules.CheckSpaces ? FilenameIssueKind.Space : null;
        }

        if (element.Any(c => c > '\u007F'))
        {
            if (_rules.CheckNonAscii)
            {
                return FilenameIssueKind.NonAscii;
            }

            // Non-ASCII letters and digits are accepted when the accent criterion is off; other non-ASCII symbols (emoji) are still symbols.
            // A lone surrogate (Windows allows it in a name) decodes to the replacement character, which is a symbol
            Rune.DecodeFromUtf16(element, out var first, out _);
            return _rules.CheckDisallowedSymbols && !Rune.IsLetterOrDigit(first) ? FilenameIssueKind.DisallowedSymbol : null;
        }

        var c0 = element[0];
        if (char.IsAsciiLetterOrDigit(c0) || _rules.AllowedSymbols.Contains(c0, StringComparison.Ordinal))
        {
            return null;
        }

        return _rules.CheckDisallowedSymbols ? FilenameIssueKind.DisallowedSymbol : null;
    }

    private void CheckCustomPattern(string name, List<FilenameIssue> issues)
    {
        if (_custom is null || _patternGaveUp)
        {
            return;
        }

        try
        {
            foreach (Match match in _custom.Matches(name))
            {
                if (match.Length > 0)
                {
                    issues.Add(new FilenameIssue(FilenameIssueKind.CustomPattern, match.Index, match.Length, PositionOf(name, match.Index), match.Value));
                }
            }
        }
        catch (RegexMatchTimeoutException)
        {
            // A pathological pattern must never freeze the list, and one timeout per name would (4,999 names x 200 ms on the UI thread):
            // the matches found so far are kept and the pattern is not tried again until the rules change.
            _patternGaveUp = true;
        }
    }

    private void CheckLengths(string name, string? fullPath, List<FilenameIssue> issues)
    {
        if (_rules.CheckMaxNameLength && name.Length > _rules.MaxNameLength)
        {
            var limit = Math.Max(0, _rules.MaxNameLength);
            issues.Add(new FilenameIssue(FilenameIssueKind.NameTooLong, limit, name.Length - limit, PositionOf(name, limit), name[limit..]));
        }

        if (_rules.CheckMaxPathLength && fullPath is not null && fullPath.Length > _rules.MaxPathLength)
        {
            issues.Add(new FilenameIssue(FilenameIssueKind.PathTooLong, 0, name.Length, 1, fullPath));
        }
    }

    private static int PositionOf(string name, int utf16Index)
    {
        if (utf16Index <= 0)
        {
            return 1;
        }

        return new StringInfo(name[..Math.Min(utf16Index, name.Length)]).LengthInTextElements + 1;
    }

    private static bool TryCreateRegex(string? pattern, out Regex? regex, out string? error)
    {
        regex = null;
        error = null;
        if (string.IsNullOrEmpty(pattern))
        {
            return false;
        }

        try
        {
            regex = new Regex(pattern, RegexOptions.CultureInvariant, RegexTimeout);
            return true;
        }
        catch (ArgumentException ex)
        {
            error = ex.Message;
            return false;
        }
    }
}
