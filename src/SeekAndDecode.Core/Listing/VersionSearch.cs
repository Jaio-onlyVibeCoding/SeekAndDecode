using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using SeekAndDecode.Core.Settings;

namespace SeekAndDecode.Core.Listing;

/// <summary>
/// What <see cref="VersionSearch.Find"/> found: the lower versions, the highest of each set, how many sets, and the files that share their
/// number with another file of their set (requests 6: both get a check mark and an alert), with the alert text.
/// </summary>
public sealed record VersionPick(IReadOnlyList<FileNode> Older, IReadOnlyList<FileNode> Latest, int Sets)
{
    public static VersionPick None { get; } = new([], [], 0);

    public IReadOnlyDictionary<FileNode, string> Twins { get; init; } = new Dictionary<FileNode, string>();
}

/// <summary>
/// Versioning (spec/30, decisions R2-8, R5-2, requests 6): a version tag is the suffix begin and a number at the end of the name, before the
/// extension, optionally followed by one of the suffix ends ("_v002", "_v002_frame458" with the defaults). Files are versions of one file when
/// they have the same name before the tag, in the same folder unless Across folders is on; a name without a tag is version 0; the extension
/// does not count, except the extensions kept apart, which make sets of their own. The number compares as a number (_v10 is higher than _v9,
/// _V2 than _v01). Pure.
/// </summary>
public static class VersionSearch
{
    /// <summary>More digits than this (leading zeros apart) is not a version number.</summary>
    private const int MaxDigits = 9;

    private static readonly TimeSpan MatchTimeout = TimeSpan.FromMilliseconds(200);

    /// <summary>The last pattern built: the button and the Try box use the same settings many times in a row.</summary>
    private static PatternCache? _lastPattern;

    private sealed record PatternCache(VersioningSettings Options, Regex Pattern);

    /// <summary>The name before the version tag and the version number, or null when the name has no tag (it is then version 0).</summary>
    public static (string Base, int Version)? Parse(string fileName, VersioningSettings options)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        ArgumentNullException.ThrowIfNull(options);
        if (!options.IsOn)
        {
            return null;
        }

        Match match;
        try
        {
            match = Pattern(options).Match(Stem(fileName));
        }
        catch (RegexMatchTimeoutException)
        {
            return null;
        }

        if (!match.Success)
        {
            return null;
        }

        var digits = match.Groups["v"].Value.TrimStart('0');
        return digits.Length > MaxDigits
            ? null
            : (match.Groups["base"].Value, digits.Length == 0 ? 0 : int.Parse(digits, CultureInfo.InvariantCulture));
    }

    /// <summary>The name without its extension.</summary>
    public static string Stem(string fileName)
    {
        ArgumentNullException.ThrowIfNull(fileName);
        var dot = fileName.LastIndexOf('.');
        return dot > 0 ? fileName[..dot] : fileName;
    }

    /// <summary>A name as the settings expect it, for the messages: "name_v01".</summary>
    public static string Example(VersioningSettings options)
    {
        ArgumentNullException.ThrowIfNull(options);
        return $"name{options.SuffixBegin}01";
    }

    /// <summary>The message after the Versioning button.</summary>
    public static string Describe(VersionPick pick, VersioningSettings options)
    {
        ArgumentNullException.ThrowIfNull(pick);
        ArgumentNullException.ThrowIfNull(options);
        if (!options.IsOn)
        {
            return "Versioning is off: set a suffix begin in Settings > Versioning.";
        }

        if (pick.Sets == 0)
        {
            var where = options.AcrossFolders ? "" : " in the same folder";
            return $"No versions among the files shown: no names{where} that differ only by the version ({Example(options)}, {Example(options).Replace("01", "02", StringComparison.Ordinal)}...).";
        }

        var sets = pick.Sets == 1 ? "1 file" : $"{pick.Sets} files";
        var twins = pick.Twins.Count == 0 ? ""
            : $" {pick.Twins.Count} files share their version number with another one: all checked and marked with an alert.";
        if (options.Check == VersioningCheck.Latest)
        {
            var latest = pick.Latest.Count == 1 ? "1 latest version" : $"{pick.Latest.Count} latest versions";
            return $"{latest} of {sets} checked; the older versions are left unchecked.{twins}";
        }

        var older = pick.Older.Count == 1 ? "1 older version" : $"{pick.Older.Count} older versions";
        return $"{older} of {sets} checked; the latest version of each is left unchecked.{twins}";
    }

    /// <summary>
    /// Sets among <paramref name="files"/> with at least two different numbers or two tagged files with the same number: every lower version is
    /// older, the highest (all of them on a tie) the latest; tagged files that share a number in a set are twins.
    /// </summary>
    public static VersionPick Find(IEnumerable<FileNode> files, VersioningSettings options)
    {
        ArgumentNullException.ThrowIfNull(files);
        ArgumentNullException.ThrowIfNull(options);
        if (!options.IsOn)
        {
            return VersionPick.None;
        }

        var separate = options.SeparateExtensionSet();
        var sets = new Dictionary<string, List<(FileNode File, int Version, bool Tagged)>>(StringComparer.Ordinal);
        foreach (var file in files)
        {
            // A name without a tag is version 0 (requests 6): "clip.png" is older than "clip_v01.mov"
            var tag = Parse(file.Name, options);
            var parsed = tag ?? (Stem(file.Name), 0);

            // Windows folders ignore capital letters; the name before the tag follows the setting
            var slash = file.Path.LastIndexOf('\\');
            var folder = options.AcrossFolders ? "" : (slash < 0 ? "" : file.Path[..slash]).ToUpperInvariant();
            var name = options.CaseSensitive ? parsed.Item1 : parsed.Item1.ToUpperInvariant();
            var extension = Path.GetExtension(file.Name).ToLowerInvariant();
            var key = string.Join('\0', folder, name, separate.Contains(extension) ? extension : "");
            if (!sets.TryGetValue(key, out var set))
            {
                sets[key] = set = [];
            }

            set.Add((file, parsed.Item2, tag is not null));
        }

        var older = new List<FileNode>();
        var latest = new List<FileNode>();
        var twins = new Dictionary<FileNode, string>();
        var count = 0;
        foreach (var set in sets.Values)
        {
            var highest = set.Max(v => v.Version);
            // Twins are tagged files with the same number (_V2, _v02); clip.png and clip.mov, both without tag, are not
            var sameNumber = set.Where(v => v.Tagged).GroupBy(v => v.Version).Where(g => g.Count() > 1).ToList();
            var differs = set.Any(v => v.Version != highest);
            if (!differs && !set.Any(v => v.Tagged))
            {
                continue; // clip.png and clip.mov alone are not versions
            }

            if (!differs && sameNumber.Count == 0)
            {
                continue;
            }

            count++;
            foreach (var (file, version, _) in set)
            {
                (version == highest ? latest : older).Add(file);
            }

            foreach (var group in sameNumber)
            {
                foreach (var (file, _, _) in group)
                {
                    var others = group.Where(g => g.File != file).Select(g => g.File.Name).ToList();
                    var shown = string.Join(", ", others.Take(3)) + (others.Count > 3 ? $" and {others.Count - 3} more" : "");
                    twins[file] = $"Same version number ({group.Key}) as {shown}: check which one to keep.";
                }
            }
        }

        return count == 0 ? VersionPick.None : new VersionPick(older, latest, count) { Twins = twins };
    }

    /// <summary>
    /// "(?&lt;base&gt;.+)" + begin + "(?&lt;v&gt;\d+)" + an optional suffix end, to the end of the name; &lt;n&gt; in a suffix end is any whole
    /// number. The name before the tag is as long as it can be, so the last tag counts ("clip_v2_v03": version 3 of "clip_v2").
    /// </summary>
    private static Regex Pattern(VersioningSettings options)
    {
        if (_lastPattern is { } last && last.Options == options)
        {
            return last.Pattern;
        }

        var ends = options.SuffixEnds.Where(e => e.Length > 0).Select(EndPattern).ToList();
        var text = new StringBuilder("^(?<base>.+)").Append(Regex.Escape(options.SuffixBegin)).Append(@"(?<v>\d+)");
        if (ends.Count > 0)
        {
            text.Append("(?:").Append(string.Join('|', ends)).Append(")?");
        }

        text.Append('$');
        var flags = RegexOptions.CultureInvariant | RegexOptions.Singleline | (options.CaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
        var pattern = new Regex(text.ToString(), flags, MatchTimeout);
        _lastPattern = new PatternCache(options, pattern);
        return pattern;
    }

    private static string EndPattern(string end) =>
        string.Join(@"\d+", end.Split(VersioningSettings.NumberMark).Select(Regex.Escape));
}
