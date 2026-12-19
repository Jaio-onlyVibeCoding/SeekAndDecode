using System.Runtime.InteropServices;

namespace SeekAndDecode.Infrastructure.Network;

/// <summary>Windows Credential Manager (advapi32) and network connection (mpr) functions.</summary>
internal static partial class NativeMethods
{
    public const int CredTypeDomainPassword = 2;
    public const int CredPersistLocalMachine = 2;
    public const int ResourceTypeDisk = 1;
    public const int ResourceTypeAny = 0;
    public const int ConnectInteractive = 0x08;
    public const int ConnectPrompt = 0x10;
    public const int ConnectTemporary = 0x04;
    public const int ErrorNotFound = 1168;
    public const int ErrorCancelled = 1223;

    [StructLayout(LayoutKind.Sequential)]
    public struct Credential
    {
        public int Flags;
        public int Type;
        public IntPtr TargetName;
        public IntPtr Comment;
        public long LastWritten;
        public int CredentialBlobSize;
        public IntPtr CredentialBlob;
        public int Persist;
        public int AttributeCount;
        public IntPtr Attributes;
        public IntPtr TargetAlias;
        public IntPtr UserName;
    }

    [StructLayout(LayoutKind.Sequential)]
    public struct NetResource
    {
        public int Scope;
        public int Type;
        public int DisplayType;
        public int Usage;
        public IntPtr LocalName;
        public IntPtr RemoteName;
        public IntPtr Comment;
        public IntPtr Provider;
    }

    [LibraryImport("advapi32.dll", EntryPoint = "CredWriteW", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CredWrite(ref Credential credential, int flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredReadW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CredRead(string target, int type, int flags, out IntPtr credential);

    [LibraryImport("advapi32.dll", EntryPoint = "CredDeleteW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    [return: MarshalAs(UnmanagedType.Bool)]
    public static partial bool CredDelete(string target, int type, int flags);

    [LibraryImport("advapi32.dll", EntryPoint = "CredFree")]
    public static partial void CredFree(IntPtr buffer);

    [LibraryImport("mpr.dll", EntryPoint = "WNetAddConnection2W", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int WNetAddConnection2(ref NetResource resource, string? password, string? userName, int flags);

    [LibraryImport("mpr.dll", EntryPoint = "WNetAddConnection3W", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int WNetAddConnection3(IntPtr owner, ref NetResource resource, string? password, string? userName, int flags);

    [LibraryImport("mpr.dll", EntryPoint = "WNetCancelConnection2W", StringMarshalling = StringMarshalling.Utf16)]
    public static partial int WNetCancelConnection2(string name, int flags, [MarshalAs(UnmanagedType.Bool)] bool force);
}
