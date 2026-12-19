using System.Runtime.InteropServices;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>
/// Which programs keep a file open, through the Windows Restart Manager (rstrtmgr.dll, part of Windows: no new dependency). Used to say
/// why a rename failed (spec/35). Read-only: it only asks Windows, it never closes anything. Any failure gives an empty list.
/// </summary>
public static class FileLockInfo
{
    /// <summary>Windows error codes for "the file is in use": sharing violation, lock violation.</summary>
    public static bool IsInUse(IOException ex)
    {
        ArgumentNullException.ThrowIfNull(ex);
        var code = ex.HResult & 0xFFFF;
        return code is 32 or 33;
    }

    /// <summary>"Adobe Premiere Pro (Premiere.exe)"-style names of the programs that have the file open; empty when unknown.</summary>
    public static IReadOnlyList<string> WhoIsUsing(string path)
    {
        ArgumentException.ThrowIfNullOrEmpty(path);
        try
        {
            if (RmStartSession(out var session, 0, Guid.NewGuid().ToString("N")) != 0)
            {
                return [];
            }

            try
            {
                if (RmRegisterResources(session, 1, [path], 0, null, 0, null) != 0)
                {
                    return [];
                }

                uint needed = 0;
                uint count = 0;
                var result = RmGetList(session, out needed, ref count, null, out _);
                if (result != ErrorMoreData || needed == 0)
                {
                    return [];
                }

                var infos = new RmProcessInfo[needed];
                count = needed;
                if (RmGetList(session, out needed, ref count, infos, out _) != 0)
                {
                    return [];
                }

                return [.. infos.Take((int)count).Select(Describe).Where(n => n.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase)];
            }
            finally
            {
                _ = RmEndSession(session);
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or ExternalException)
        {
            return [];
        }
    }

    private static string Describe(RmProcessInfo info)
    {
        var app = (info.strAppName ?? "").Trim();
        string exe;
        try
        {
            using var process = System.Diagnostics.Process.GetProcessById(info.Process.dwProcessId);
            exe = process.ProcessName + ".exe";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            exe = "";
        }

        if (app.Length == 0)
        {
            return exe;
        }

        return exe.Length == 0 || string.Equals(app, exe, StringComparison.OrdinalIgnoreCase) ? app : $"{app} ({exe})";
    }

    private const int ErrorMoreData = 234;

    [StructLayout(LayoutKind.Sequential)]
    private struct RmUniqueProcess
    {
        public int dwProcessId;
        public System.Runtime.InteropServices.ComTypes.FILETIME ProcessStartTime;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct RmProcessInfo
    {
        public RmUniqueProcess Process;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string strAppName;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string strServiceShortName;

        public int ApplicationType;
        public uint AppStatus;
        public uint TSSessionId;

        [MarshalAs(UnmanagedType.Bool)]
        public bool bRestartable;
    }

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmStartSession(out uint pSessionHandle, int dwSessionFlags, string strSessionKey);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmEndSession(uint pSessionHandle);

    [DllImport("rstrtmgr.dll", CharSet = CharSet.Unicode)]
    private static extern int RmRegisterResources(
        uint pSessionHandle, uint nFiles, string[] rgsFilenames, uint nApplications, RmUniqueProcess[]? rgApplications, uint nServices,
        string[]? rgsServiceNames);

    [DllImport("rstrtmgr.dll")]
    private static extern int RmGetList(
        uint dwSessionHandle, out uint pnProcInfoNeeded, ref uint pnProcInfo, [In, Out] RmProcessInfo[]? rgAffectedApps, out uint lpdwRebootReasons);
}
