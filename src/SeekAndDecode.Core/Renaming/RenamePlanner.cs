using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SeekAndDecode.Core.Collections;
using SeekAndDecode.Core.FileNames;

namespace SeekAndDecode.Core.Renaming;

public enum RenameCase
{
    Keep,
    Lower,
    Upper,
    Title,
}

public enum NumberPosition
{
    End,
    Start,
}

/// <summary>"Find" replaced with "Replace with" (spec/35); an empty "Find" does nothing.</summary>
public sealed record RenameReplacement(string Find, string ReplaceWith);

/// <summary>
/// The batch rename rules (spec/35), applied in this order: new name (basic mode), replacements, trim spaces, case, prefix and suffix, numbering.
/// They change the name without the extension, which stays as it is.
/// </summary>
public sealed record RenameOptions
{
    /// <summary>
    /// Basic mode: the whole new name (without the extension). Empty = keep the current name. With more than one file, numbers are
    /// added automatically so the names stay different. The other rules apply after it.
    /// </summary>
    public string BaseName { get; init; } = "";

    public EquatableArray<RenameReplacement> Replacements { get; init; }

    public bool MatchCase { get; init; }

    /// <summary>"Find" is a .NET regular expression; "Replace with" may use $1.</summary>
    public bool UseRegex { get; init; }

    /// <summary>Removes spaces at both ends and turns runs of spaces into one.</summary>
    public bool TrimSpaces { get; init; }

    public RenameCase Case { get; init; }

    public string Prefix { get; init; } = "";

    public string Suffix { get; init; } = "";

    public bool Numbering { get; init; }

    public int NumberStart { get; init; } = 1;

    public int NumberStep { get; init; } = 1;

    /// <summary>Minimum digits, padded with zeros (1 to 9).</summary>
    public int NumberDigits { get; init; } = 3;

    public NumberPosition NumberPosition { get; init; } = NumberPosition.End;

    public string NumberSeparator { get; init; } = "_";

    public static RenameOptions None { get; } = new();
}

public enum RenameStatus
{
    /// <summary>Will be renamed.</summary>
    Ready,

    /// <summary>The rules do not change this name.</summary>
    Unchanged,

    /// <summary>The new name is not allowed on Windows (or too long).</summary>
    Invalid,

    /// <summary>Two files of the batch would get the same name in the same folder.</summary>
    Duplicate,
}

/// <summary>One line of the preview: old and new name with what will happen.</summary>
public sealed record RenameProposal(string OldPath, string NewPath, RenameStatus Status, string Message)
{
    public string OldName => Path.GetFileName(OldPath);

    public string NewName => Path.GetFileName(NewPath);

    public bool WillRename => Status == RenameStatus.Ready;
}

/// <summary>Computes new names and checks them (pure: whether a name already exists on disk is checked when renaming).</summary>
public static class RenamePlanner
{
    /// <summary>Longest full path accepted for a new name, so that other software can still open the file.</summary>
    public const int MaxPathLength = 259;

    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(500);

    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL", "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>
    /// The preview for <paramref name="paths"/> in this order (numbering follows it). <paramref name="error"/> is set when a regular
    /// expression is not valid; then nothing is ready.
    /// </summary>
    public static IReadOnlyList<RenameProposal> Plan(IReadOnlyList<string> paths, RenameOptions options, out string? error)
    {
        ArgumentNullException.ThrowIfNull(paths);
        ArgumentNullException.ThrowIfNull(options);
        error = null;
        if (!string.IsNullOrWhiteSpace(options.BaseName) && paths.Count > 1 && !options.Numbering)
        {
            options = options with { Numbering = true };
        }

        List<(Regex Regex, string ReplaceWith)>? regexes = null;
        if (options.UseRegex)
        {
            regexes = [];
            foreach (var r in options.Replacements.Where(r => !string.IsNullOrEmpty(r.Find)))
            {
                try
                {
                    var flags = RegexOptions.CultureInvariant | (options.MatchCase ? RegexOptions.None : RegexOptions.IgnoreCase);
                    regexes.Add((new Regex(r.Find, flags, RegexTimeout), r.ReplaceWith ?? ""));
                }
                catch (ArgumentException ex)
                {
                    error = $"The regular expression \"{r.Find}\" is not valid ({ex.Message.Split('\n')[0].Trim()}).";
                    return [.. paths.Select(p => new RenameProposal(p, p, RenameStatus.Unchanged, "No change"))];
                }
            }
        }

        var proposals = new List<RenameProposal>(paths.Count);
        for (var i = 0; i < paths.Count; i++)
        {
            var oldPath = paths[i];
            string newName;
            try
            {
                newName = NewName(Path.GetFileName(oldPath), options, i, regexes);
            }
            catch (RegexMatchTimeoutException)
            {
                proposals.Add(new RenameProposal(oldPath, oldPath, RenameStatus.Invalid, "The regular expression took too long"));
                continue;
            }

            proposals.Add(Propose(oldPath, newName));
        }

        return MarkDuplicates(proposals);
    }

    /// <summary>One file renamed to a typed name (in the list).</summary>
    public static RenameProposal PlanSingle(string oldPath, string newName)
    {
        ArgumentNullException.ThrowIfNull(oldPath);
        return Propose(oldPath, newName ?? "");
    }

    /// <summary>Why <paramref name="name"/> cannot be a Windows file name, or null when it can.</summary>
    public static string? ValidateName(string name)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return "The name is empty";
        }

        var bad = name.FirstOrDefault(c => c < 32 || "<>:\"/\\|?*".Contains(c, StringComparison.Ordinal));
        if (bad != default)
        {
            return bad < 32 ? "Control characters are not allowed" : $"\"{bad}\" is not allowed in file names";
        }

        if (name.EndsWith('.') || name.EndsWith(' '))
        {
            return "A name cannot end with a dot or a space";
        }

        var stem = name.Split('.')[0].TrimEnd();
        if (ReservedNames.Contains(stem))
        {
            return $"\"{stem}\" is a reserved Windows name";
        }

        return null;
    }

    /// <summary>
    /// Replacements that fix the flagged characters of names with alerts (the "Fix names" button, spec/35): spaces become "_",
    /// accented letters lose the accent when that leaves a plain letter, other flagged characters become "_".
    /// </summary>
    public static IReadOnlyList<RenameReplacement> SuggestFixes(IEnumerable<FilenameCheckResult> alerts)
    {
        ArgumentNullException.ThrowIfNull(alerts);
        var fixable = new[]
        {
            FilenameIssueKind.Space, FilenameIssueKind.NonAscii, FilenameIssueKind.DisallowedSymbol, FilenameIssueKind.ExtraForbidden,
        };
        return [.. alerts
            .SelectMany(a => a.Issues)
            .Where(i => fixable.Contains(i.Kind) && i.Text.Length > 0)
            .Select(i => (i.Kind, i.Text))
            .DistinctBy(i => i.Text, StringComparer.Ordinal)
            .OrderBy(i => i.Kind)
            .ThenBy(i => i.Text, StringComparer.Ordinal)
            .Select(i => new RenameReplacement(i.Text, i.Kind == FilenameIssueKind.NonAscii ? WithoutAccent(i.Text) : "_"))];
    }

    private static string WithoutAccent(string text)
    {
        var plain = new string([.. text.Normalize(NormalizationForm.FormD)
            .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)]);
        return plain.Length > 0 && plain.All(c => c < 128 && char.IsLetterOrDigit(c)) ? plain : "_";
    }

    private static string NewName(string oldName, RenameOptions o, int index, List<(Regex Regex, string ReplaceWith)>? regexes)
    {
        var dot = oldName.LastIndexOf('.');
        var hasExtension = dot > 0;
        var stem = hasExtension ? oldName[..dot] : oldName;
        var extension = hasExtension ? oldName[dot..] : "";
        if (!string.IsNullOrWhiteSpace(o.BaseName))
        {
            stem = o.BaseName.Trim();
        }

        if (regexes is not null)
        {
            foreach (var (regex, replaceWith) in regexes)
            {
                stem = regex.Replace(stem, replaceWith);
            }
        }
        else
        {
            var comparison = o.MatchCase ? StringComparison.Ordinal : StringComparison.OrdinalIgnoreCase;
            foreach (var r in o.Replacements.Where(r => !string.IsNullOrEmpty(r.Find)))
            {
                stem = stem.Replace(r.Find, r.ReplaceWith ?? "", comparison);
            }
        }

        if (o.TrimSpaces)
        {
            stem = Regex.Replace(stem.Trim(), " {2,}", " ", RegexOptions.None, RegexTimeout);
        }

        stem = o.Case switch
        {
            RenameCase.Lower => stem.ToLowerInvariant(),
            RenameCase.Upper => stem.ToUpperInvariant(),
            RenameCase.Title => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(stem.ToLowerInvariant()),
            _ => stem,
        };

        stem = (o.Prefix ?? "") + stem + (o.Suffix ?? "");
        if (o.Numbering)
        {
            var number = ((long)o.NumberStart + ((long)index * o.NumberStep)).ToString(CultureInfo.InvariantCulture)
                .PadLeft(Math.Clamp(o.NumberDigits, 1, 9), '0');
            var separator = o.NumberSeparator ?? "";
            stem = o.NumberPosition == NumberPosition.Start ? number + separator + stem : stem + separator + number;
        }

        return stem + extension;
    }

    private static RenameProposal Propose(string oldPath, string newName)
    {
        var folder = Path.GetDirectoryName(oldPath) ?? "";
        var newPath = Path.Join(folder, newName);
        if (string.Equals(newName, Path.GetFileName(oldPath), StringComparison.Ordinal))
        {
            return new RenameProposal(oldPath, oldPath, RenameStatus.Unchanged, "No change");
        }

        if (ValidateName(newName) is { } problem)
        {
            return new RenameProposal(oldPath, newPath, RenameStatus.Invalid, problem);
        }

        if (newPath.Length > MaxPathLength)
        {
            return new RenameProposal(oldPath, newPath, RenameStatus.Invalid, $"The full path would be longer than {MaxPathLength} characters");
        }

        return new RenameProposal(oldPath, newPath, RenameStatus.Ready, "Will be renamed");
    }

    private static List<RenameProposal> MarkDuplicates(List<RenameProposal> proposals)
    {
        // A new name equal to another file's new name, or to the current name of a file of the batch that keeps it
        var taken = proposals
            .Where(p => p.Status != RenameStatus.Invalid)
            .GroupBy(p => p.NewPath, StringComparer.OrdinalIgnoreCase)
            .Where(g => g.Count() > 1)
            .Select(g => g.Key)
            .ToHashSet(StringComparer.OrdinalIgnoreCase);
        var kept = proposals.Where(p => p.Status != RenameStatus.Ready).Select(p => p.OldPath).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return [.. proposals.Select(p => p.Status == RenameStatus.Ready && (taken.Contains(p.NewPath) || kept.Contains(p.NewPath))
            ? p with { Status = RenameStatus.Duplicate, Message = "Another file of the list would get the same name" }
            : p)];
    }
}
