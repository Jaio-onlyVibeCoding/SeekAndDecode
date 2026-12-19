using System.Globalization;

namespace SeekAndDecode.Core.FileNames;

/// <summary>The issues found in one name, with the texts the list shows (tooltip, short summary).</summary>
public sealed class FilenameCheckResult
{
    public static FilenameCheckResult None { get; } = new([]);

    public FilenameCheckResult(IReadOnlyList<FilenameIssue> issues)
    {
        Issues = issues ?? throw new ArgumentNullException(nameof(issues));
    }

    public IReadOnlyList<FilenameIssue> Issues { get; }

    public bool HasIssues => Issues.Count > 0;

    /// <summary>Distinct short labels in criterion order, e.g. "space, accent".</summary>
    public string ShortSummary =>
        string.Join(", ", Issues.Select(i => i.Kind).Distinct().Order().Select(FilenameIssue.ShortLabelOf));

    /// <summary>Tooltip text: one line per reason with the 1-based positions, e.g. "symbol not allowed: &amp; (position 4, 9)".</summary>
    public string Describe()
    {
        var lines = Issues
            .GroupBy(i => (i.Kind, i.Reason))
            .OrderBy(g => g.Key.Kind)
            .ThenBy(g => g.Min(i => i.Position))
            .Select(g => g.Key.Kind is FilenameIssueKind.NameTooLong or FilenameIssueKind.PathTooLong
                ? g.Key.Reason
                : $"{g.Key.Reason} (position {string.Join(", ", g.Select(i => i.Position.ToString(CultureInfo.InvariantCulture)))})");
        return string.Join(Environment.NewLine, lines);
    }

    /// <summary>
    /// Splits the name into runs for drawing: each run is either plain or flagged. Flagged runs never overlap
    /// (the first issue that covers a character wins). A whole-name issue (path too long) does not colour characters.
    /// </summary>
    public IReadOnlyList<NameRun> GetRuns(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        var flagged = new FilenameIssue?[name.Length];
        foreach (var issue in Issues)
        {
            if (issue.Kind is FilenameIssueKind.PathTooLong)
            {
                continue;
            }

            for (var i = issue.Index; i < issue.Index + issue.Length && i < name.Length; i++)
            {
                flagged[i] ??= issue;
            }
        }

        var runs = new List<NameRun>();
        var start = 0;
        for (var i = 1; i <= name.Length; i++)
        {
            if (i == name.Length || (flagged[i] is null) != (flagged[start] is null))
            {
                runs.Add(new NameRun(name[start..i], flagged[start] is not null));
                start = i;
            }
        }

        return runs;
    }
}

/// <summary>A piece of a name: plain or drawn in the alert colour.</summary>
public sealed record NameRun(string Text, bool IsFlagged);
