using System.Text;

namespace SeekAndDecode.Core.Media;

/// <summary>A rejected file as "Export rejected" sees it.</summary>
public sealed record RejectedFile(string Name, MediaInfo Media);

/// <summary>What the "Export rejected" button writes (spec/40): the list to copy and the .csv file, one row per file.</summary>
public static class RejectedExport
{
    public const string DefaultFileName = "rejected-files.csv";

    private const string CsvExtension = ".csv";

    internal const string TextSeparator = " // ";

    /// <summary>One line per file, with no line break inside it: "name // rule: this file has value // ...". No group is named, so a rule several groups failed shows once.</summary>
    public static string ToText(AcceptedMatcher matcher, IEnumerable<RejectedFile> files)
    {
        ArgumentNullException.ThrowIfNull(matcher);
        ArgumentNullException.ThrowIfNull(files);
        var text = new StringBuilder();
        foreach (var file in files)
        {
            var reasons = matcher.FailuresOf(file.Media).SelectMany(g => g.Rules).Select(f => f.ExportReason).Distinct(StringComparer.Ordinal);
            text.AppendLine(CsvText.OneLine(string.Join(TextSeparator, reasons.Prepend(file.Name))));
        }

        return text.ToString();
    }

    /// <summary>
    /// Columns Name, Actual value, Required value, one row per file, with no group named: a column tested twice shows once under Actual value, and
    /// so does a rule several groups failed under Required value. <paramref name="separator"/> is the list separator of Windows, the one Excel expects when it opens a file.
    /// </summary>
    public static string ToCsv(AcceptedMatcher matcher, IEnumerable<RejectedFile> files, string separator)
    {
        ArgumentNullException.ThrowIfNull(matcher);
        ArgumentNullException.ThrowIfNull(files);
        ArgumentException.ThrowIfNullOrEmpty(separator);
        var csv = new StringBuilder();
        CsvText.AppendRow(csv, separator, ["Name", "Actual value", "Required value"]);
        foreach (var file in files)
        {
            var failures = matcher.FailuresOf(file.Media);
            var actual = failures
                .SelectMany(g => g.Rules)
                .DistinctBy(f => f.Rule.Field)
                .Select(f => $"{MediaValues.DisplayName(f.Rule.Field)}: {f.Actual}");
            var required = failures.SelectMany(g => g.Rules).Select(f => f.Required).Distinct(StringComparer.Ordinal);
            CsvText.AppendRow(csv, separator, [file.Name, string.Join("; ", actual), string.Join("; ", required)]);
        }

        return csv.ToString();
    }

    /// <summary>The file always ends in .csv, so the export can never write over a media file, whatever name was typed.</summary>
    public static string CsvPath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return path.EndsWith(CsvExtension, StringComparison.OrdinalIgnoreCase) ? path : path + CsvExtension;
    }
}
