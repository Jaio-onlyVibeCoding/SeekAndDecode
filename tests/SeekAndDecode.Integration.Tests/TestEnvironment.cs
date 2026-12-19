namespace SeekAndDecode.Integration.Tests;

/// <summary>Locates the pinned ffmpeg and the generated assets (env vars first, then the repo layout).</summary>
internal static class TestEnvironment
{
    public static string FfmpegDir => Resolve("SAD_FFMPEG_DIR", Path.Combine("tools", "ffmpeg"));

    public static string AssetsDir => Resolve("SAD_ASSETS_DIR", Path.Combine("tests", "assets"));

    /// <summary>The app exe built with the same configuration as the tests (the solution build makes it), for the minigame process.</summary>
    public static string AppExe => Resolve("SAD_APP_EXE", Path.Combine("src", "SeekAndDecode.App", "bin", Configuration, "net10.0", "SeekAndDecode.exe"));

    private static string Configuration => new DirectoryInfo(AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar)).Parent!.Name;

    /// <summary>The repo's artifacts folder (git-ignored), for measurements a test reports.</summary>
    public static string ArtifactsDir => Directory.CreateDirectory(Resolve("SAD_ARTIFACTS_DIR", "artifacts")).FullName;

    private static string Resolve(string envVar, string relativeToRepo)
    {
        var fromEnv = Environment.GetEnvironmentVariable(envVar);
        if (!string.IsNullOrWhiteSpace(fromEnv))
        {
            return fromEnv;
        }

        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "global.json")))
            {
                return Path.Combine(dir.FullName, relativeToRepo);
            }
        }

        throw new InvalidOperationException(
            $"{envVar} is not set and the repo root was not found. Run scripts/verify.ps1.");
    }
}
