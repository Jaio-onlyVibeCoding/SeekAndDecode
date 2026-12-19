namespace SeekAndDecode.Core.Listing;

/// <summary>One edit that turns the old visible rows into the new ones.</summary>
public readonly record struct ListEdit(bool IsInsert, int Index, ListRow Row);

/// <summary>
/// Computes insert/remove edits between two flattened row lists, so the UI collection is updated in place
/// (no reset: scroll position and focus survive a batch import). Rows are matched by node; both lists are in tree order,
/// so rows present in both keep their relative order and a single linear pass is enough.
/// </summary>
public static class ListDiff
{
    /// <summary>
    /// Edits to apply in order to a list equal to <paramref name="oldRows"/>. Indices refer to the list as it is when the edit is applied.
    /// A row whose depth changed (folder moved under a new root) is removed and inserted again.
    /// </summary>
    public static List<ListEdit> Compute(IReadOnlyList<ListRow> oldRows, IReadOnlyList<ListRow> newRows)
    {
        ArgumentNullException.ThrowIfNull(oldRows);
        ArgumentNullException.ThrowIfNull(newRows);
        var (oldSet, newSet) = StableRows(oldRows, newRows);
        var edits = new List<ListEdit>();
        int i = 0, j = 0, position = 0;
        while (i < oldRows.Count || j < newRows.Count)
        {
            if (i < oldRows.Count && !newSet.Contains(oldRows[i]))
            {
                edits.Add(new ListEdit(false, position, oldRows[i]));
                i++;
            }
            else if (j < newRows.Count && !oldSet.Contains(newRows[j]))
            {
                edits.Add(new ListEdit(true, position, newRows[j]));
                position++;
                j++;
            }
            else
            {
                // Both rows exist in both lists; in tree order they are the same row. If not (order changed), fall back to a full replace.
                if (!oldRows[i].Equals(newRows[j]))
                {
                    return FullReplace(oldRows, newRows);
                }

                i++;
                j++;
                position++;
            }
        }

        return edits;
    }

    /// <summary>
    /// The rows kept in place: those in both lists, less the fewest that changed order (a sort, or a check in the "Selected" view, decision
    /// R5-2), which count as removed and inserted again. They are the longest run of shared rows whose old positions rise in the new order
    /// (O(n log n)). Both returned sets hold only the kept rows, so the pass above treats every other row as removed or inserted.
    /// </summary>
    private static (HashSet<ListRow> Old, HashSet<ListRow> New) StableRows(IReadOnlyList<ListRow> oldRows, IReadOnlyList<ListRow> newRows)
    {
        var oldIndex = new Dictionary<ListRow, int>(oldRows.Count);
        for (var k = 0; k < oldRows.Count; k++)
        {
            oldIndex.TryAdd(oldRows[k], k);
        }

        // Old positions of the shared rows, in the new order
        var shared = new List<(ListRow Row, int Old)>();
        foreach (var row in newRows)
        {
            if (oldIndex.TryGetValue(row, out var old))
            {
                shared.Add((row, old));
            }
        }

        // Longest increasing subsequence of the old positions (patience sorting with back links)
        var tails = new List<int>();
        var previous = new int[shared.Count];
        for (var k = 0; k < shared.Count; k++)
        {
            int low = 0, high = tails.Count;
            while (low < high)
            {
                var middle = (low + high) / 2;
                if (shared[tails[middle]].Old < shared[k].Old)
                {
                    low = middle + 1;
                }
                else
                {
                    high = middle;
                }
            }

            previous[k] = low > 0 ? tails[low - 1] : -1;
            if (low == tails.Count)
            {
                tails.Add(k);
            }
            else
            {
                tails[low] = k;
            }
        }

        var stable = new HashSet<ListRow>();
        for (var k = tails.Count > 0 ? tails[^1] : -1; k >= 0; k = previous[k])
        {
            stable.Add(shared[k].Row);
        }

        return (stable, stable);
    }

    private static List<ListEdit> FullReplace(IReadOnlyList<ListRow> oldRows, IReadOnlyList<ListRow> newRows)
    {
        var edits = new List<ListEdit>(oldRows.Count + newRows.Count);
        for (var k = oldRows.Count - 1; k >= 0; k--)
        {
            edits.Add(new ListEdit(false, k, oldRows[k]));
        }

        edits.AddRange(newRows.Select((row, k) => new ListEdit(true, k, row)));
        return edits;
    }

    /// <summary>Applies <paramref name="edits"/> to <paramref name="target"/> (used by tests and by the view model's collection).</summary>
    public static void Apply(IList<ListRow> target, IEnumerable<ListEdit> edits)
    {
        ArgumentNullException.ThrowIfNull(target);
        ArgumentNullException.ThrowIfNull(edits);
        foreach (var edit in edits)
        {
            if (edit.IsInsert)
            {
                target.Insert(edit.Index, edit.Row);
            }
            else
            {
                target.RemoveAt(edit.Index);
            }
        }
    }
}
