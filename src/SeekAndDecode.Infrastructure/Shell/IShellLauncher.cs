using System.ComponentModel;
using System.Diagnostics;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Shell;

/// <summary>How opening a file or folder in another program went.</summary>
public enum LaunchResult
{
    Opened,

    /// <summary>The file or folder is not there any more; nothing was started.</summary>
    NotFound,

    /// <summary>Windows refused or the program could not start: the reason is in the log.</summary>
    Failed,
}

/// <summary>Opens things with Windows (spec/10). Always argument arrays, never shell strings.</summary>
public interface IShellLauncher
{
    /// <summary>Opens a folder in Explorer, creating it first if needed. Returns false (logged) on failure.</summary>
    bool OpenFolder(string folder);

    /// <summary>
    /// Opens a Command Prompt window running <c>ping -t host</c> (spec/30, Settings > Network shares > Ping). The window stays open after
    /// Ctrl+C. Only plain host names and IPv4 addresses are accepted. Returns false (logged) on failure.
    /// </summary>
    bool OpenPingWindow(string host);

    /// <summary>
    /// Opens a web page in the default browser (About > LinkedIn profile). Only absolute https links without spaces or quotes are
    /// accepted. Returns false (logged) on failure.
    /// </summary>
    bool OpenLink(string link);

    /// <summary>
    /// Opens Windows Task Manager, where the user can close the program that keeps a file open (rename failed, spec/35). The app never
    /// closes other programs itself. Returns false (logged) on failure.
    /// </summary>
    bool OpenTaskManager();

    /// <summary>Opens Explorer on the folder of a file with the file selected (spec/30). Can wait on a slow share: call it off the UI thread.</summary>
    LaunchResult ShowFileInExplorer(string file);

    /// <summary>Opens a folder in Explorer, never creating it (spec/30). Can wait on a slow share: call it off the UI thread.</summary>
    LaunchResult ShowFolderInExplorer(string folder);

    /// <summary>Starts a program on a file, such as MediaInfo (spec/50). It stays open after this app closes. Can wait on a slow share: call it off the UI thread.</summary>
    LaunchResult OpenFileInProgram(string program, IReadOnlyList<string> arguments, string file);

    /// <summary>
    /// Starts a player on a file, like <see cref="OpenFileInProgram"/>, and counts it in <see cref="OpenPlayerWindows"/> while it runs. With <paramref name="list"/>, the bundled mpv:
    /// its next and previous buttons ask that question and load the answer in the same window. <paramref name="audioPicture"/>: the picture <paramref name="arguments"/>
    /// give this file (<see cref="PlayerCommand.AudioPictureFor"/>), given again when the window goes back to it after a file that could not be read.
    /// </summary>
    LaunchResult OpenFileInPlayer(string program, IReadOnlyList<string> arguments, string file, PlayerListQuestion? list = null, string? audioPicture = null);

    /// <summary>The players started here and still running. A player that hands the file to an instance already open ends at once and does not count.</summary>
    int OpenPlayerWindows { get; }
}

public sealed partial class ShellLauncher : IShellLauncher
{
    private readonly IAppLog _log;

    public ShellLauncher(IAppLog log) => _log = log ?? throw new ArgumentNullException(nameof(log));

    /// <summary>
    /// The host goes on a cmd.exe command line, where characters such as &amp; | ^ % would be interpreted: only letters, digits, dot,
    /// hyphen and underscore are let through (enough for computer names, DNS names and IPv4 addresses).
    /// </summary>
    public static bool IsSafePingHost(string? host) =>
        !string.IsNullOrEmpty(host) && host.Length <= 253 && !host.StartsWith('-') && host.All(c => char.IsAsciiLetterOrDigit(c) || c is '.' or '-' or '_');

    /// <summary>Only absolute https links, with no whitespace, quotes or control characters, reach the shell.</summary>
    public static bool IsSafeLink(string? link) =>
        !string.IsNullOrEmpty(link) && link.Length <= 2000
        && !link.Any(c => char.IsWhiteSpace(c) || char.IsControl(c) || c is '"' or '\'' or '<' or '>' or '`')
        && Uri.TryCreate(link, UriKind.Absolute, out var uri)
        && uri.Scheme == Uri.UriSchemeHttps;

    public bool OpenTaskManager()
    {
        try
        {
            // Shell execute: Task Manager asks for elevation by itself when Windows needs it
            var taskmgr = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "Taskmgr.exe");
            using var process = Process.Start(new ProcessStartInfo(taskmgr) { UseShellExecute = true });
            _log.Info("Task Manager opened.");
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Error("Could not open Task Manager.", ex);
            return false;
        }
    }

    public bool OpenLink(string link)
    {
        if (!IsSafeLink(link))
        {
            _log.Warn($"Link not opened: \"{link}\" is not an https link.");
            return false;
        }

        if (DefaultBrowser.FindExecutable() is { } browser && TryStartBrowser(browser, link))
        {
            return true;
        }

        try
        {
            // No browser program found: the shell decides (it may pick a store app registered for the website)
            using var process = Process.Start(new ProcessStartInfo(link) { UseShellExecute = true });
            _log.Info($"Opened link {link}.");
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Error($"Could not open the link {link}.", ex);
            return false;
        }
    }

    /// <summary>The link is one argument and passed <see cref="IsSafeLink"/>: it starts with https:// and cannot be read as an option.</summary>
    private bool TryStartBrowser(string browser, string link)
    {
        try
        {
            var startInfo = new ProcessStartInfo(browser) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(browser) ?? "" };
            startInfo.ArgumentList.Add(link);
            using var process = Process.Start(startInfo);
            _log.Info($"Opened link {link} in {Path.GetFileName(browser)}.");
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Warn($"Could not start {browser} for the link: {ex.Message}");
            return false;
        }
    }

    public bool OpenFolder(string folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(folder);
        try
        {
            Directory.CreateDirectory(folder);
            var explorer = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe");
            var startInfo = new ProcessStartInfo(explorer) { UseShellExecute = false };
            startInfo.ArgumentList.Add(folder);
            using var process = Process.Start(startInfo);
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Error($"Could not open folder {folder}.", ex);
            return false;
        }
    }

    public bool OpenPingWindow(string host)
    {
        if (!IsSafePingHost(host))
        {
            _log.Warn($"Ping not started: \"{host}\" is not a plain host name or IP address.");
            return false;
        }

        try
        {
            // cmd /k keeps the window open after Ctrl+C stops ping. The app has no console, so Windows gives cmd a new window.
            var cmd = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System), "cmd.exe");
            var startInfo = new ProcessStartInfo(cmd) { UseShellExecute = false, CreateNoWindow = false };
            startInfo.ArgumentList.Add("/k");
            startInfo.ArgumentList.Add("ping");
            startInfo.ArgumentList.Add("-t");
            startInfo.ArgumentList.Add(host);
            using var process = Process.Start(startInfo);
            _log.Info($"Ping window opened for {host}.");
            return true;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Error($"Could not open the ping window for {host}.", ex);
            return false;
        }
    }
}
