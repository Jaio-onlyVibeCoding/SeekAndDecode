namespace SeekAndDecode.Core.Listing;

/// <summary>Sorts names like Windows Explorer: case-insensitive, digit runs compared as numbers ("clip2" before "clip10").</summary>
public sealed class NaturalNameComparer : IComparer<string>
{
    public static NaturalNameComparer Instance { get; } = new();

    public int Compare(string? x, string? y)
    {
        if (ReferenceEquals(x, y))
        {
            return 0;
        }

        if (x is null)
        {
            return -1;
        }

        if (y is null)
        {
            return 1;
        }

        int i = 0, j = 0;
        while (i < x.Length && j < y.Length)
        {
            if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
            {
                var result = CompareNumbers(x, ref i, y, ref j);
                if (result != 0)
                {
                    return result;
                }

                continue;
            }

            var c = string.Compare(x, i, y, j, 1, StringComparison.OrdinalIgnoreCase);
            if (c != 0)
            {
                return c;
            }

            i++;
            j++;
        }

        var lengthOrder = (x.Length - i).CompareTo(y.Length - j);
        return lengthOrder != 0 ? lengthOrder : string.CompareOrdinal(x, y);
    }

    private static int CompareNumbers(string x, ref int i, string y, ref int j)
    {
        var startX = i;
        var startY = j;
        while (i < x.Length && char.IsAsciiDigit(x[i]))
        {
            i++;
        }

        while (j < y.Length && char.IsAsciiDigit(y[j]))
        {
            j++;
        }

        var spanX = x.AsSpan(startX, i - startX).TrimStart('0');
        var spanY = y.AsSpan(startY, j - startY).TrimStart('0');
        if (spanX.Length != spanY.Length)
        {
            return spanX.Length.CompareTo(spanY.Length);
        }

        var digits = spanX.SequenceCompareTo(spanY);
        return digits != 0 ? Math.Sign(digits) : (i - startX).CompareTo(j - startY);
    }
}
