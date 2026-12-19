using System.Runtime.InteropServices;

namespace SeekAndDecode.Infrastructure.Shell;

/// <summary>
/// The program Windows uses for https links (shlwapi, read-only). Starting it directly opens a link in the browser: handing the link to
/// the shell may open a store app registered for that website instead (the LinkedIn app for linkedin.com).
/// </summary>
public static partial class DefaultBrowser
{
    private const int AssocFIsProtocol = 0x1000;
    private const int AssocStrExecutable = 2;
    private const int BufferLength = 1024;

    /// <summary>Full path of the default browser, or null when Windows has no usable answer (the caller falls back to the shell).</summary>
    public static string? FindExecutable()
    {
        try
        {
            var buffer = new char[BufferLength];
            var length = BufferLength;
            var result = AssocQueryString(AssocFIsProtocol, AssocStrExecutable, "https", "open", buffer, ref length);
            if (result != 0 || length <= 1)
            {
                return null;
            }

            var path = new string(buffer, 0, length - 1);
            return IsUsable(path, File.Exists) ? path : null;
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ArgumentException)
        {
            return null;
        }
    }

    /// <summary>An existing .exe that is not the Windows "Open with" chooser (its answer when no browser is set).</summary>
    public static bool IsUsable(string? path, Func<string, bool> fileExists)
    {
        ArgumentNullException.ThrowIfNull(fileExists);
        return !string.IsNullOrWhiteSpace(path)
            && Path.IsPathFullyQualified(path)
            && string.Equals(Path.GetExtension(path), ".exe", StringComparison.OrdinalIgnoreCase)
            && !string.Equals(Path.GetFileName(path), "OpenWith.exe", StringComparison.OrdinalIgnoreCase)
            && fileExists(path);
    }

    [LibraryImport("shlwapi.dll", EntryPoint = "AssocQueryStringW", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int AssocQueryString(int flags, int str, string assoc, string? extra, [Out] char[] buffer, ref int length);
}
