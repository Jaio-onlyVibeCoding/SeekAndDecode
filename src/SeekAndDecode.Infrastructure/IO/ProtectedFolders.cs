namespace SeekAndDecode.Infrastructure.IO;

/// <summary>
/// The folders that Windows Security "Controlled folder access" protects (spec/70, decision R1-7): Documents, Pictures, Videos, Music,
/// Desktop and Favorites, of the user and the public ones. A write refused there is most likely that protection.
/// </summary>
public static class ProtectedFolders
{
    public const string Hint = "Windows Security may be blocking Seek and Decode (Controlled folder access): allow it in Windows Security > " +
        "Virus & threat protection > Ransomware protection > Allow an app through Controlled folder access, or save in another folder.";

    private static readonly Lazy<string[]> Roots = new(() =>
    [
        .. new[]
        {
            Environment.SpecialFolder.MyDocuments, Environment.SpecialFolder.MyPictures, Environment.SpecialFolder.MyVideos,
            Environment.SpecialFolder.MyMusic, Environment.SpecialFolder.Desktop, Environment.SpecialFolder.DesktopDirectory,
            Environment.SpecialFolder.Favorites, Environment.SpecialFolder.CommonDocuments, Environment.SpecialFolder.CommonPictures,
            Environment.SpecialFolder.CommonVideos, Environment.SpecialFolder.CommonMusic, Environment.SpecialFolder.CommonDesktopDirectory,
        }
        .Select(f => Environment.GetFolderPath(f, Environment.SpecialFolderOption.DoNotVerify))
        .Where(p => !string.IsNullOrEmpty(p))
        .Distinct(StringComparer.OrdinalIgnoreCase),
    ]);

    /// <summary>The path is one of the protected folders or inside one.</summary>
    public static bool IsProtected(string? path) => IsUnder(path, Roots.Value);

    /// <summary>Testable form: <paramref name="roots"/> are the protected folders.</summary>
    public static bool IsUnder(string? path, IEnumerable<string> roots)
    {
        ArgumentNullException.ThrowIfNull(roots);
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(path).TrimEnd('\\');
        }
        catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
        {
            return false;
        }

        return roots.Select(r => r.TrimEnd('\\')).Any(r =>
            full.Equals(r, StringComparison.OrdinalIgnoreCase) || full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The message for a write refused at <paramref name="path"/>: the hint under a protected folder, otherwise <paramref name="otherwise"/>.</summary>
    public static string DeniedMessage(string? path, string otherwise) => IsProtected(path) ? Hint : otherwise;
}
