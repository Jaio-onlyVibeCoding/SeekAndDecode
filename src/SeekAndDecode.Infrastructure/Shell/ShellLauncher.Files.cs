using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using SeekAndDecode.Core.Tools;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Shell;

/// <summary>Files and folders opened in other programs (spec/30, spec/50).</summary>
public sealed partial class ShellLauncher
{
    private readonly List<Process> _players = [];

    /// <summary>
    /// How a program is started on a file. No shell and no command string: every argument travels on its own, so spaces, accents, commas and
    /// percent signs in a path mean nothing. No console window for a console program. The folder of the program as working
    /// folder, so that the folder of a source file is not held open while a player runs. Not in the job that kills ffmpeg and ffprobe when the app ends:
    /// a player is a window of the user's.
    /// </summary>
    public static ProcessStartInfo BuildProgramStart(string program, IReadOnlyList<string> arguments)
    {
        ArgumentException.ThrowIfNullOrEmpty(program);
        ArgumentNullException.ThrowIfNull(arguments);
        var startInfo = new ProcessStartInfo(program)
        {
            UseShellExecute = false,
            CreateNoWindow = true,
            WorkingDirectory = Path.GetDirectoryName(program) ?? "",
        };
        foreach (var argument in arguments)
        {
            startInfo.ArgumentList.Add(argument);
        }

        return startInfo;
    }

    public LaunchResult OpenFileInProgram(string program, IReadOnlyList<string> arguments, string file)
    {
        var result = Start(program, arguments, file, out var process);
        process?.Dispose();
        return result;
    }

    public LaunchResult OpenFileInPlayer(string program, IReadOnlyList<string> arguments, string file, PlayerListQuestion? list = null, string? audioPicture = null)
    {
        var pipeName = list is null ? null : $"SeekAndDecode.Player.{Guid.NewGuid():N}";
        var result = Start(program, pipeName is null ? arguments : PlayerList.WithPipe(arguments, pipeName), file, out var process);
        if (process is not null)
        {
            lock (_players)
            {
                _players.Add(process);
            }

            if (pipeName is not null)
            {
                _ = Task.Run(() => WatchPlayerAsync(pipeName, file, list!, audioPicture));
            }
        }

        return result;
    }

    public int OpenPlayerWindows
    {
        get
        {
            lock (_players)
            {
                _players.RemoveAll(p =>
                {
                    if (!HasEnded(p))
                    {
                        return false;
                    }

                    p.Dispose();
                    return true;
                });
                return _players.Count;
            }
        }
    }

    private static bool HasEnded(Process process)
    {
        try
        {
            return process.HasExited;
        }
        catch (Exception ex) when (ex is Win32Exception or InvalidOperationException)
        {
            return true;
        }
    }

    private LaunchResult Start(string program, IReadOnlyList<string> arguments, string file, out Process? process)
    {
        process = null;
        ArgumentException.ThrowIfNullOrEmpty(file);
        if (!File.Exists(file))
        {
            _log.Warn($"Not opened in {Path.GetFileName(program)}: {file} is not there any more.");
            return LaunchResult.NotFound;
        }

        try
        {
            process = Process.Start(BuildProgramStart(program, arguments));
            _log.Info($"Opened {file} in {Path.GetFileName(program)}.");
            return LaunchResult.Opened;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException or ArgumentException)
        {
            _log.Error($"Could not open {file} in {program}: {Processes.BlockedStart.Describe(ex, program)}", ex);
            return LaunchResult.Failed;
        }
    }

    public LaunchResult ShowFileInExplorer(string file)
    {
        ArgumentException.ThrowIfNullOrEmpty(file);
        if (!File.Exists(file))
        {
            _log.Warn($"Not shown in Explorer: {file} is not there any more.");
            return LaunchResult.NotFound;
        }

        var error = RunOnStaThread(() => SelectInExplorer(file));
        if (error == 0)
        {
            _log.Info($"Shown in Explorer: {file}.");
            return LaunchResult.Opened;
        }

        _log.Error($"Could not show {file} in Explorer (error 0x{error:X8}).");
        return LaunchResult.Failed;
    }

    public LaunchResult ShowFolderInExplorer(string folder)
    {
        ArgumentException.ThrowIfNullOrEmpty(folder);
        if (!Directory.Exists(folder))
        {
            _log.Warn($"Not opened in Explorer: {folder} is not there any more.");
            return LaunchResult.NotFound;
        }

        try
        {
            // The shell gets the path as one value. On the command line of explorer.exe a comma separates its switches, so D:\a,b would open another folder.
            using var process = Process.Start(new ProcessStartInfo(Path.EndsInDirectorySeparator(folder) ? folder : folder + Path.DirectorySeparatorChar) { UseShellExecute = true, Verb = "open" });
            _log.Info($"Opened in Explorer: {folder}.");
            return LaunchResult.Opened;
        }
        catch (Exception ex) when (ex is Win32Exception or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            _log.Error($"Could not open {folder} in Explorer.", ex);
            return LaunchResult.Failed;
        }
    }

    /// <summary>With no child items, the call opens the parent folder of this item and selects the item. Returns an HRESULT.</summary>
    private static int SelectInExplorer(string file)
    {
        var parsed = SHParseDisplayName(file, IntPtr.Zero, out var item, 0, out _);
        if (parsed != 0)
        {
            return parsed;
        }

        try
        {
            return SHOpenFolderAndSelectItems(item, 0, IntPtr.Zero, 0);
        }
        finally
        {
            Marshal.FreeCoTaskMem(item);
        }
    }

    private static readonly TimeSpan ExplorerAnswerTimeout = TimeSpan.FromMinutes(2);

    /// <summary>The shell wants COM ready on the calling thread, which a pool thread does not promise.</summary>
    private static int RunOnStaThread(Func<int> work)
    {
        const int timedOut = unchecked((int)0x800705B4); // HRESULT of ERROR_TIMEOUT
        if (!OperatingSystem.IsWindows())
        {
            return -1;
        }

        var result = 0;
        var thread = new Thread(() => result = work()) { IsBackground = true, Name = "Show in Explorer" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        // A share that never answers must not keep the indicator running for ever; the background thread ends with the app at the latest
        return thread.Join(ExplorerAnswerTimeout) ? result : timedOut;
    }

    [LibraryImport("shell32.dll", StringMarshalling = StringMarshalling.Utf16)]
    private static partial int SHParseDisplayName(string name, IntPtr bindContext, out IntPtr item, uint attributesIn, out uint attributesOut);

    [LibraryImport("shell32.dll")]
    private static partial int SHOpenFolderAndSelectItems(IntPtr folder, uint count, IntPtr items, uint flags);
}
