using System.ComponentModel;
using System.Runtime.InteropServices;
using SeekAndDecode.Core.Listing;
using SeekAndDecode.Infrastructure.IO;

namespace SeekAndDecode.Infrastructure.Network;

/// <summary>Result of a connection attempt or login prompt.</summary>
public sealed record ConnectResult(bool Success, bool Cancelled, string Message)
{
    public static ConnectResult Ok(string message) => new(true, false, message);

    public static ConnectResult UserCancelled() => new(false, true, "Cancelled.");

    public static ConnectResult Fail(string message) => new(false, false, message);
}

/// <summary>
/// Passwords for network shares in Windows Credential Manager (spec/30): encrypted per Windows user, used by Windows itself for SMB
/// (so Explorer gets them too). The app never reads a password back; it only writes, checks for, and deletes entries.
/// </summary>
public interface INetworkCredentialStore
{
    /// <summary>Saves (or replaces) the credential Windows uses for <paramref name="server"/>.</summary>
    void Save(string server, string userName, string password);

    /// <summary>The user name stored for <paramref name="server"/>, or null when Windows has none.</summary>
    string? GetUserName(string server);

    /// <summary>Deletes the credential; true when one existed.</summary>
    bool Delete(string server);
}

/// <summary>Connections to shares: the standard Windows login prompt and the "Test connection" check.</summary>
public interface INetworkConnector
{
    /// <summary>
    /// Shows the standard Windows credential prompt for <paramref name="sharePath"/> (with "Remember my credentials") and connects.
    /// Blocking: call it on a background thread. <paramref name="owner"/> is the main window handle.
    /// </summary>
    ConnectResult PromptLogin(string sharePath, IntPtr owner);

    /// <summary>Checks that <paramref name="server"/> accepts the user name and password (or the saved ones when null). Blocking.</summary>
    ConnectResult TestConnection(string server, string? userName, string? password);
}

public sealed class WindowsCredentialStore : INetworkCredentialStore
{
    public void Save(string server, string userName, string password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        ArgumentNullException.ThrowIfNull(userName);
        ArgumentNullException.ThrowIfNull(password);
        var target = Marshal.StringToHGlobalUni(server);
        var user = Marshal.StringToHGlobalUni(userName);
        var blob = Marshal.StringToHGlobalUni(password);
        try
        {
            var credential = new NativeMethods.Credential
            {
                Type = NativeMethods.CredTypeDomainPassword,
                TargetName = target,
                UserName = user,
                CredentialBlob = blob,
                CredentialBlobSize = password.Length * 2,
                Persist = NativeMethods.CredPersistLocalMachine,
            };
            if (!NativeMethods.CredWrite(ref credential, 0))
            {
                throw new Win32Exception(Marshal.GetLastWin32Error(), "Windows Credential Manager refused to save the password");
            }
        }
        finally
        {
            Marshal.ZeroFreeGlobalAllocUnicode(blob);
            Marshal.FreeHGlobal(user);
            Marshal.FreeHGlobal(target);
        }
    }

    public string? GetUserName(string server)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        if (!NativeMethods.CredRead(server, NativeMethods.CredTypeDomainPassword, 0, out var pointer))
        {
            return null;
        }

        try
        {
            var credential = Marshal.PtrToStructure<NativeMethods.Credential>(pointer);
            return Marshal.PtrToStringUni(credential.UserName);
        }
        finally
        {
            NativeMethods.CredFree(pointer);
        }
    }

    public bool Delete(string server)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        if (NativeMethods.CredDelete(server, NativeMethods.CredTypeDomainPassword, 0))
        {
            return true;
        }

        var error = Marshal.GetLastWin32Error();
        return error == NativeMethods.ErrorNotFound
            ? false
            : throw new Win32Exception(error, "Windows Credential Manager refused to delete the password");
    }
}

public sealed class WindowsNetworkConnector : INetworkConnector
{
    public ConnectResult PromptLogin(string sharePath, IntPtr owner)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(sharePath);
        var code = WithResource(sharePath, NativeMethods.ResourceTypeDisk, (ref NativeMethods.NetResource r) =>
            NativeMethods.WNetAddConnection3(owner, ref r, null, null, NativeMethods.ConnectInteractive | NativeMethods.ConnectPrompt));
        return code switch
        {
            0 => ConnectResult.Ok("Connected."),
            NativeMethods.ErrorCancelled => ConnectResult.UserCancelled(),
            _ => ConnectResult.Fail(Describe(code)),
        };
    }

    public ConnectResult TestConnection(string server, string? userName, string? password)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(server);
        var ipc = $@"\\{server}\IPC$";
        var code = WithResource(ipc, NativeMethods.ResourceTypeAny, (ref NativeMethods.NetResource r) =>
            NativeMethods.WNetAddConnection2(ref r, password, string.IsNullOrEmpty(userName) ? null : userName, NativeMethods.ConnectTemporary));
        if (code == 0)
        {
            _ = NativeMethods.WNetCancelConnection2(ipc, 0, true);
            return ConnectResult.Ok($"Connected to {server}.");
        }

        return ConnectResult.Fail(Describe(code));
    }

    private delegate int ResourceCall(ref NativeMethods.NetResource resource);

    private static int WithResource(string remoteName, int type, ResourceCall call)
    {
        var remote = Marshal.StringToHGlobalUni(remoteName);
        try
        {
            var resource = new NativeMethods.NetResource { Type = type, RemoteName = remote };
            return call(ref resource);
        }
        finally
        {
            Marshal.FreeHGlobal(remote);
        }
    }

    /// <summary>User-facing text for a WNet error code, with the advice that applies.</summary>
    public static string Describe(int code)
    {
        var reason = IoErrorClassifier.ReasonFor(code);
        var text = new Win32Exception(code).Message.Trim();
        var advice = code switch
        {
            1219 => " Windows is already connected to this server with another user name: close the open connections (or sign out and in again) and retry.",
            _ => reason switch
            {
                SkipReason.LoginRequired => " Check the user name and password.",
                SkipReason.GuestAccessBlocked => " Windows blocks guest access to shared folders: use a user name and password.",
                SkipReason.NetworkUnavailable => " Check the address and that the server is switched on and reachable.",
                _ => "",
            },
        };
        return $"{text} (error {code}).{advice}";
    }
}
