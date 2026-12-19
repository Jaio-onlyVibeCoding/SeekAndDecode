namespace SeekAndDecode.Core.Listing;

/// <summary>The order the user chose by clicking a column title (spec/30).</summary>
public sealed record ListSort(ListColumn Column, bool Descending = false)
{
    /// <summary>The next state of a click on a title: ascending, descending, back to the original order.</summary>
    public static ListSort? Next(ListSort? current, ListColumn column) => current switch
    {
        { Descending: false } when current.Column == column => new ListSort(column, Descending: true),
        { Descending: true } when current.Column == column => null,
        _ => new ListSort(column),
    };

    /// <summary>
    /// The files in this order. Numbers compare as numbers and texts in natural order; a file without a value goes last in both directions;
    /// equal values keep the natural order of the names.
    /// </summary>
    public IReadOnlyList<FileNode> Apply(IEnumerable<FileNode> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        var keyed = files.Select(f => (File: f, Key: KeyOf(f))).ToList();
        keyed.Sort(Compare);
        return keyed.ConvertAll(k => k.File);
    }

    private int Compare((FileNode File, SortKey Key) x, (FileNode File, SortKey Key) y)
    {
        if (x.Key.IsMissing != y.Key.IsMissing)
        {
            return x.Key.IsMissing ? 1 : -1;
        }

        var result = x.Key.IsMissing ? 0 : CompareValues(x.Key, y.Key);
        if (Descending)
        {
            result = -result;
        }

        // Never equal, as List.Sort is not stable: the same list always gives the same rows
        return result != 0 ? result : CompareNames(x.File, y.File);
    }

    private static int CompareValues(SortKey x, SortKey y)
    {
        if (x.Number is { } a && y.Number is { } b)
        {
            return a.CompareTo(b);
        }

        // Numbers before a text such as "?"
        return x.Number is not null ? -1 : y.Number is not null ? 1 : NaturalNameComparer.Instance.Compare(x.Text, y.Text);
    }

    private static int CompareNames(FileNode x, FileNode y)
    {
        var byName = NaturalNameComparer.Instance.Compare(x.Name, y.Name);
        return byName != 0 ? byName : string.CompareOrdinal(x.Path, y.Path);
    }

    private SortKey KeyOf(FileNode file)
    {
        switch (Column)
        {
            case ListColumn.Name:
                return new SortKey(false, null, file.Name);
            case ListColumn.Size:
                return new SortKey(false, file.Size, "");
        }

        if (file.Media is { Width: { } width, Height: { } height } && Column == ListColumn.Resolution)
        {
            return new SortKey(false, (double)width * height, "");
        }

        if (file.Media is { Width: { } w, Height: { } h } && h > 0 && Column == ListColumn.AspectRatio)
        {
            return new SortKey(false, (double)w / h, "");
        }

        // "?" is not a value either: the metadata cannot tell
        if (file.Media is { } media && ListColumns.MediaFieldOf(Column) is { } field && Media.MediaValues.IsNotKnown(media, field))
        {
            return new SortKey(true, null, "");
        }

        var value = ListColumns.ReadFile(file, Column);
        return value.IsEmpty ? new SortKey(true, null, "") : new SortKey(false, value.Number, value.Text);
    }

    private readonly record struct SortKey(bool IsMissing, double? Number, string Text);
}
