namespace SeekAndDecode.Core.Paths;

/// <summary>Name and folder of a Windows path, by text only (no disk access, unlike System.IO.Path on odd inputs).</summary>
public static class PathText
{
    /// <summary>"clip.mov" from "D:\M\clip.mov".</summary>
    public static string FileName(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        return path[(path.LastIndexOf('\\') + 1)..];
    }

    /// <summary>"D:\M" from "D:\M\clip.mov"; "" when there is no folder.</summary>
    public static string Folder(string path)
    {
        ArgumentNullException.ThrowIfNull(path);
        var slash = path.LastIndexOf('\\');
        return slash < 0 ? "" : path[..slash];
    }
}
