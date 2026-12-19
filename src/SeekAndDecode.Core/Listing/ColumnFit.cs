namespace SeekAndDecode.Core.Listing;

/// <summary>What a double click on the handle of a column looks at (spec/40): the cells likely to be the widest, as measuring a text is the slow part.</summary>
public static class ColumnFit
{
    /// <summary>The widest text is among the longest ones: this many are measured, whatever the length of the list.</summary>
    public const int MaxMeasured = 500;

    /// <summary>The items with the highest rough width, at most <see cref="MaxMeasured"/>.</summary>
    public static IReadOnlyList<T> Widest<T>(IEnumerable<T> items, Func<T, double> roughWidth)
    {
        ArgumentNullException.ThrowIfNull(items);
        ArgumentNullException.ThrowIfNull(roughWidth);
        return [.. items.OrderByDescending(roughWidth).Take(MaxMeasured)];
    }
}
