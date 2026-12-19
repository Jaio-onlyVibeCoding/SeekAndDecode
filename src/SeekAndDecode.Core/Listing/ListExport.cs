using System.Text;
using SeekAndDecode.Core.Media;

namespace SeekAndDecode.Core.Listing;

/// <summary>A list ready to export: the titles and one row of cells per file, as the file list shows them.</summary>
public sealed record ListTable(IReadOnlyList<string> Titles, IReadOnlyList<string[]> Rows);

/// <summary>
/// What "Export selected" and "Export group" of the Export list button write (requests 7): the visible columns in their order, one row per
/// file in the order of the list, copied as lines like Export rejected or saved as a .csv file. Export group puts the group first.
/// </summary>
public static class ListExport
{
    public const string SelectedFileName = "checked-files.csv";
    public const string GroupFileName = "files-by-group.csv";
    public const string GroupTitle = "Group";

    /// <summary>The cells of <paramref name="files"/> under <paramref name="columns"/>, with the text each cell of the list shows.</summary>
    public static ListTable Table(IReadOnlyList<ListColumn> columns, IEnumerable<FileNode> files)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(files);
        return new ListTable([.. columns.Select(ListColumns.Title)], [.. files.Select(f => Cells(columns, f).ToArray())]);
    }

    /// <summary>Like <see cref="Table"/> with the group of each file in a first column.</summary>
    public static ListTable GroupTable(IReadOnlyList<ListColumn> columns, IEnumerable<(string Group, FileNode File)> files)
    {
        ArgumentNullException.ThrowIfNull(columns);
        ArgumentNullException.ThrowIfNull(files);
        return new ListTable(
            [GroupTitle, .. columns.Select(ListColumns.Title)],
            [.. files.Select(f => Cells(columns, f.File).Prepend(f.Group).ToArray())]);
    }

    /// <summary>The titles, then one line per file with no line break inside it, the cells divided by " // " as in Export rejected.</summary>
    public static string ToText(ListTable table)
    {
        ArgumentNullException.ThrowIfNull(table);
        var text = new StringBuilder();
        foreach (var row in table.Rows.Prepend([.. table.Titles]))
        {
            text.AppendLine(CsvText.OneLine(string.Join(RejectedExport.TextSeparator, row)));
        }

        return text.ToString();
    }

    /// <summary>A title row, then one row per file. <paramref name="separator"/> is the list separator of Windows, the one Excel expects.</summary>
    public static string ToCsv(ListTable table, string separator)
    {
        ArgumentNullException.ThrowIfNull(table);
        ArgumentException.ThrowIfNullOrEmpty(separator);
        var csv = new StringBuilder();
        CsvText.AppendRow(csv, separator, table.Titles);
        foreach (var row in table.Rows)
        {
            CsvText.AppendRow(csv, separator, row);
        }

        return csv.ToString();
    }

    private static IEnumerable<string> Cells(IReadOnlyList<ListColumn> columns, FileNode file) =>
        columns.Select(c => c == ListColumn.Name ? file.Name : ListColumns.ReadFile(file, c).Text);
}
