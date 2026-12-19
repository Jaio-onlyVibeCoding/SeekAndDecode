namespace SeekAndDecode.Core.Listing;

/// <summary>
/// One line of a Details window, split in columns for easy reading (decision R3-1): when (may be empty), what happened, the file or folder
/// name and the folder it is in. A line without a path (for example "... and 12 more") has only <see cref="What"/>. Pure.
/// </summary>
public sealed record FileDetailRow(string When, string What, string Name, string Folder)
{
    /// <summary>The path split into name and folder: "\\server\share\a.mov" = "a.mov" in "\\server\share"; a share root keeps its whole path as name.</summary>
    public static FileDetailRow ForPath(string when, string what, string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var trimmed = Path.TrimEndingDirectorySeparator(path);
        var name = Path.GetFileName(trimmed);
        var folder = Path.GetDirectoryName(trimmed);
        return string.IsNullOrEmpty(name) || string.IsNullOrEmpty(folder)
            ? new FileDetailRow(when, what, path, "")
            : new FileDetailRow(when, what, name, folder);
    }

    public static FileDetailRow Note(string what) => new("", what, "", "");

    /// <summary>The whole line as one text (copy, log, tests).</summary>
    public override string ToString() =>
        string.Join("  ", new[] { When, What, Folder.Length > 0 ? Path.Combine(Folder, Name) : Name }.Where(s => s.Length > 0));
}
