using SeekAndDecode.Core;

namespace SeekAndDecode.Infrastructure;

/// <summary>
/// Private data folders of the app (spec/10): %LOCALAPPDATA%\SeekAndDecode by default.
/// Nothing is ever written next to the exe. Tests and --selftest pass their own root.
/// </summary>
public sealed class AppDataLocation
{
    public AppDataLocation(string root)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(root);
        Root = Path.GetFullPath(root);
    }

    public static AppDataLocation Default { get; } = new(Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductInfo.DataFolderName));

    public string Root { get; }

    public string BinFolder => Path.Combine(Root, "bin");

    /// <summary>SeekAndDecode-Minigame.exe, the app exe under the name of the minigame process (spec/90).</summary>
    public string MinigameFolder => Path.Combine(Root, "minigame");

    public string LogsFolder => Path.Combine(Root, "logs");

    /// <summary>Files the bundled player reads, as the picture for audio files (spec/50).</summary>
    public string PlayerFolder => Path.Combine(Root, "player");

    /// <summary>Bug reports written from the Bug Report page (spec/20), one Markdown file each.</summary>
    public string BugReportsFolder => Path.Combine(Root, "bug-reports");

    public string SettingsFile => Path.Combine(Root, "settings.json");

    /// <summary>Analysis results kept between sessions, only when the user asks for it (spec/40).</summary>
    public string AnalysisCacheFile => Path.Combine(Root, "analysis-cache.bin");

    /// <summary>Analysis results of the files of watched folders (spec/30 "Watch folders"), kept apart from the analysis cache.</summary>
    public string WatchCacheFile => Path.Combine(Root, "watch-cache.bin");

    /// <summary>The history of each watched folder, the "Log WF&lt;id&gt;" buttons (decision R2-5).</summary>
    public string WatchLogFile => Path.Combine(Root, "watch-log.json");

    /// <summary>The temporary conversion outputs not finished yet, deleted at the next start after a crash (spec/70).</summary>
    public string PartialOutputsJournal => Path.Combine(Root, "partial-outputs.txt");

    public string SettingsBackupFile => SettingsFile + ".bak";

    public string SettingsTempFile => SettingsFile + ".tmp";
}
