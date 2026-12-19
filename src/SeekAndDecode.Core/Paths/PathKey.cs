namespace SeekAndDecode.Core.Paths;

/// <summary>
/// Duplicate detection for full paths (spec/30, spec/70): Windows paths are case-insensitive, <c>\\?\</c> prefixes, forward slashes
/// and trailing separators do not make a different path. A mapped drive and its UNC path still count as different (documented limit).
/// </summary>
public static class PathKey
{
    public static StringComparer Comparer => StringComparer.OrdinalIgnoreCase;

    /// <summary>The canonical text used as key; compare keys with <see cref="Comparer"/>.</summary>
    public static string Normalize(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var text = path.Replace('/', '\\');
        if (text.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase))
        {
            text = @"\\" + text[8..];
        }
        else if (text.StartsWith(@"\\?\", StringComparison.Ordinal))
        {
            text = text[4..];
        }

        var isUnc = text.StartsWith(@"\\", StringComparison.Ordinal);
        var body = isUnc ? text[2..] : text;
        var parts = body.Split('\\', StringSplitOptions.RemoveEmptyEntries);
        var joined = string.Join('\\', parts);
        if (isUnc)
        {
            return @"\\" + joined;
        }

        // Keep the root separator of a drive root ("D:\").
        return parts.Length == 1 && joined.Length == 2 && joined[1] == ':' ? joined + "\\" : joined;
    }

    public static bool AreEqual(string a, string b) => Comparer.Equals(Normalize(a), Normalize(b));

    /// <summary><c>\\server\share</c> of a UNC path, or null.</summary>
    public static string? ShareRoot(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var key = Normalize(path);
        if (!key.StartsWith(@"\\", StringComparison.Ordinal))
        {
            return null;
        }

        var parts = key[2..].Split('\\');
        return parts.Length >= 2 && parts[0].Length > 0 && parts[1].Length > 0 ? $@"\\{parts[0]}\{parts[1]}" : null;
    }
}
