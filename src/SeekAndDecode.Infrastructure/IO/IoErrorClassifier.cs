using System.ComponentModel;
using SeekAndDecode.Core.Listing;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>Maps I/O exceptions (local disks and SMB shares) to user-facing reasons.</summary>
public static class IoErrorClassifier
{
    public static IoFailure Classify(Exception exception)
    {
        ArgumentNullException.ThrowIfNull(exception);
        var code = Win32Code(exception);
        var reason = ReasonFor(code, exception);
        return new IoFailure(reason, MessageFor(code, exception));
    }

    /// <summary>Maps a Win32 error code; <paramref name="exception"/> decides when the code is unknown.</summary>
    public static SkipReason ReasonFor(int code, Exception? exception = null) => code switch
    {
        2 or 3 or 15 or 161 or 123 => SkipReason.NotFound, // file/path not found, invalid drive, bad pathname, invalid name
        5 => SkipReason.AccessDenied,
        86 or 1219 or 1244 or 1326 or 1327 or 1330 or 1331 or 1907 or 1909 or 2242 => SkipReason.LoginRequired,
        1272 => SkipReason.GuestAccessBlocked, // ERROR_SMB_GUEST_LOGON_BLOCKED
        21 or 51 or 53 or 54 or 55 or 59 or 64 or 67 or 121 or 1203 or 1222 or 1231 or 1232 or 1311 or 2250 or 1236 or 1240 =>
            SkipReason.NetworkUnavailable,
        _ => exception switch
        {
            UnauthorizedAccessException => SkipReason.AccessDenied,
            FileNotFoundException or DirectoryNotFoundException or DriveNotFoundException => SkipReason.NotFound,
            _ => SkipReason.Unreadable,
        },
    };

    private static int Win32Code(Exception exception) => exception switch
    {
        Win32Exception win32 => win32.NativeErrorCode,
        _ when (exception.HResult & 0xFFFF0000) == 0x80070000 => exception.HResult & 0xFFFF,
        _ => 0,
    };

    private static string MessageFor(int code, Exception exception)
    {
        var message = exception.Message.Trim();
        return code == 0 ? message : $"{message} (error {code})";
    }
}
