namespace SeekAndDecode.App.Services;

/// <summary>Debug builds have no embedded ffmpeg: use SAD_FFMPEG_DIR or the repo's tools/ffmpeg (found via global.json).</summary>
public static class DevelopmentTools
{
    public static string? FindFolder()
    {
        var fromEnv = Environment.GetEnvironmentVariable("SAD_FFMPEG_DIR");
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "global.json")) && File.Exists(Path.Combine(dir.FullName, "SeekAndDecode.slnx")))
            {
                return Path.Combine(dir.FullName, "tools", "ffmpeg");
            }
        }

        return null;
    }
}
