using System.ComponentModel;

namespace SeekAndDecode.Infrastructure.Processes;

/// <summary>
/// Why a program did not start, in words the user can act on (user bug 2026-11-15, decision R3-1): Windows Security (Microsoft Defender,
/// Smart App Control, an app control policy) refusing a program gives only a short system text, and the app showed nothing useful.
/// </summary>
public static class BlockedStart
{
    /// <summary>The words that mark a start blocked by Windows: the status bar and the error window look for them.</summary>
    public const string Marker = "Windows Security";

    public const string Where = "Open Windows Security > Virus & threat protection > Protection history, allow the program there, then use Help > Diagnostics > Run self-check again.";

    // Win32 error codes of a refused start
    private const int FileNotFound = 2;
    private const int PathNotFound = 3;
    private const int AccessDenied = 5;
    private const int VirusInfected = 225;
    private const int VirusDeleted = 226;
    private const int DisabledByPolicy = 1260;
    private const int SystemIntegrityPolicy = 4551;

    /// <summary>The text for a start that failed with this exception: an explanation when Windows blocked it, else the system text.</summary>
    public static string Describe(Exception exception, string fileName)
    {
        ArgumentNullException.ThrowIfNull(exception);
        return exception is Win32Exception win32 ? Describe(win32.NativeErrorCode, win32.Message, fileName) : exception.Message;
    }

    public static string Describe(int nativeErrorCode, string systemMessage, string fileName)
    {
        var name = Path.GetFileName(fileName);
        var folder = Path.GetDirectoryName(fileName) ?? "";
        return nativeErrorCode switch
        {
            VirusInfected or VirusDeleted => $"{Marker} blocked {name}: it reported a threat in the file. {Where}{Lines(name, folder)}",
            DisabledByPolicy or SystemIntegrityPolicy => $"{Marker} (Smart App Control or an app control policy) blocked {name}. {Where}{Lines(name, folder)}",
            AccessDenied => $"Windows refused to start {name} (access denied): {Marker} may be blocking it. {Where}{Lines(name, folder)}",
            FileNotFound or PathNotFound => $"{name} is missing: {Marker} may have removed it. {Where}{Lines(name, folder)}",
            _ => systemMessage,
        };
    }

    /// <summary>The program and its folder on their own lines (decision R3-1).</summary>
    private static string Lines(string name, string folder) =>
        $"{Environment.NewLine}{Environment.NewLine}Program   {name}{Environment.NewLine}Folder    {folder}";

    /// <summary>True when the text says Windows blocked or removed a program.</summary>
    public static bool IsBlocked(string? text) => text?.Contains(Marker, StringComparison.Ordinal) == true;
}
