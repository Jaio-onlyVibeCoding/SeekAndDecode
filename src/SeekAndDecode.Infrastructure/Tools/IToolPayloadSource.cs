using SeekAndDecode.Core.Tools;

namespace SeekAndDecode.Infrastructure.Tools;

/// <summary>The ffmpeg package embedded in the exe: a manifest plus a zip archive with the files at its root.</summary>
public interface IToolPayloadSource
{
    /// <summary>Null when this build has no embedded package (debug builds use tools/ffmpeg instead).</summary>
    ToolPayloadManifest? Manifest { get; }

    /// <summary>Why <see cref="Manifest"/> is null.</summary>
    string? ManifestError { get; }

    Stream OpenArchive();
}

/// <summary>Where the tools live once prepared.</summary>
public sealed record ToolPaths(string Folder)
{
    public string Ffmpeg => Path.Combine(Folder, "ffmpeg.exe");

    public string Ffprobe => Path.Combine(Folder, "ffprobe.exe");

    public string Player => Path.Combine(Folder, "mpv.exe");

    public string MediaInfo => Path.Combine(Folder, "mediainfo", "MediaInfo.exe");
}

public enum ToolOrigin
{
    /// <summary>Extracted during this start.</summary>
    ExtractedNow,

    /// <summary>A complete copy was already in the cache folder.</summary>
    AlreadyExtracted,

    /// <summary>Development build: the repo's tools/ffmpeg folder (or SAD_FFMPEG_DIR).</summary>
    DevelopmentFolder,
}

public sealed record ToolPreparation(ToolPaths? Paths, ToolOrigin? Origin, string? Error)
{
    public bool Succeeded => Paths is not null && Error is null;

    public static ToolPreparation Failed(string error) => new(null, null, error);
}
