namespace SeekAndDecode.Payload;

/// <summary>Access to the embedded ffmpeg zip. Touching this type loads (and, in the single-file exe, decompresses) the assembly.</summary>
public static class ToolArchive
{
    public const string ResourceName = "SeekAndDecode.Tools.ffmpeg.zip";

    /// <summary>Null when the build has no embedded package.</summary>
    public static Stream? Open() => typeof(ToolArchive).Assembly.GetManifestResourceStream(ResourceName);
}
