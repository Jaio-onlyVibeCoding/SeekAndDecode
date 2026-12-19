using System.Text;

namespace SeekAndDecode.Core.Media;

/// <summary>The cells of the .csv files and of the copied lists the exports write (spec/40, requests 7).</summary>
internal static class CsvText
{
    /// <summary>A name pasted with a line break must not split the line of its file.</summary>
    public static string OneLine(string text) => text.ReplaceLineEndings(" ");

    public static void AppendRow(StringBuilder csv, string separator, IEnumerable<string> cells) =>
        csv.AppendJoin(separator, cells.Select(c => Cell(c, separator))).Append("\r\n");

    /// <summary>
    /// Quotes when needed. A file name starting like a formula gets an apostrophe in front: a spreadsheet must not run it. A lone "-" (a value
    /// the file does not have) cannot be a formula and stays as it is.
    /// </summary>
    public static string Cell(string value, string separator)
    {
        var safe = value.Length > 0 && value != "-" && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;
        return safe.Contains(separator, StringComparison.Ordinal) || safe.IndexOfAny(['"', '\r', '\n']) >= 0
            ? $"\"{safe.Replace("\"", "\"\"", StringComparison.Ordinal)}\""
            : safe;
    }
}
