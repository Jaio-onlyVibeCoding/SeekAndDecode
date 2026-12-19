using System.Runtime.InteropServices;

namespace SeekAndDecode.Infrastructure.IO;

/// <summary>
/// The standard Windows folder dialog (IFileOpenDialog with FOS_PICKFOLDERS) opened at any start path, also a bare <c>\\server</c>
/// (Windows then lists its shares). Avalonia's picker cannot start there: it only accepts folders that exist, and checks that on the
/// calling thread. The dialog runs on its own STA thread, like Avalonia's, so the UI thread never waits on a slow server.
/// </summary>
public static class WindowsFolderDialog
{
    private const uint FosPickFolders = 0x20;
    private const uint FosForceFileSystem = 0x40;
    private const uint FosPathMustExist = 0x800;
    private const uint FosNoChangeDir = 0x8;
    private const uint FosDontAddToRecent = 0x2000000;
    private const int ErrorCancelled = unchecked((int)0x800704C7);
    private const uint SigdnFileSysPath = 0x80058000;

    /// <summary>Returns the chosen folder, or null when the user cancels. Errors (bad start path excepted) end the task with an exception.</summary>
    public static Task<string?> PickFolderAsync(IntPtr owner, string title, string? startPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            return Task.FromException<string?>(new PlatformNotSupportedException("The folder dialog needs Windows."));
        }

        var tcs = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                tcs.SetResult(Show(owner, title, startPath));
            }
            catch (Exception ex)
            {
                tcs.SetException(ex);
            }
        })
        {
            IsBackground = true,
            Name = "Folder dialog",
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return tcs.Task;
    }

    private static string? Show(IntPtr owner, string title, string? startPath)
    {
        if (!OperatingSystem.IsWindows())
        {
            throw new PlatformNotSupportedException();
        }

        var dialog = (IFileOpenDialog)new FileOpenDialogCoClass();
        try
        {
            dialog.GetOptions(out var options);
            dialog.SetOptions(options | FosPickFolders | FosForceFileSystem | FosPathMustExist | FosNoChangeDir | FosDontAddToRecent);
            dialog.SetTitle(title);
            if (!string.IsNullOrWhiteSpace(startPath))
            {
                var iid = typeof(IShellItem).GUID;
                // A start path Windows cannot resolve (server down, typo) is ignored: the dialog opens at its usual place.
                if (SHCreateItemFromParsingName(startPath.Trim(), IntPtr.Zero, ref iid, out var folder) == 0 && folder is not null)
                {
                    dialog.SetFolder(folder);
                    Marshal.ReleaseComObject(folder);
                }
            }

            var hr = dialog.Show(owner);
            if (hr == ErrorCancelled)
            {
                return null;
            }

            Marshal.ThrowExceptionForHR(hr);
            dialog.GetResult(out var item);
            try
            {
                item.GetDisplayName(SigdnFileSysPath, out var pointer);
                try
                {
                    return Marshal.PtrToStringUni(pointer);
                }
                finally
                {
                    Marshal.FreeCoTaskMem(pointer);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        finally
        {
            Marshal.ReleaseComObject(dialog);
        }
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int SHCreateItemFromParsingName(string path, IntPtr bindContext, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out IShellItem? item);

    [ComImport]
    [Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    private class FileOpenDialogCoClass
    {
    }

    // Vtable order matters: IModalWindow.Show, then IFileDialog, then IFileOpenDialog. Unused methods are declared to keep the order.
    [ComImport]
    [Guid("D57C7288-D4AD-4768-BE02-9D969532D960")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOpenDialog
    {
        [PreserveSig]
        int Show(IntPtr parent);

        void SetFileTypes(uint count, IntPtr filterSpec);

        void SetFileTypeIndex(uint index);

        void GetFileTypeIndex(out uint index);

        void Advise(IntPtr events, out uint cookie);

        void Unadvise(uint cookie);

        void SetOptions(uint options);

        void GetOptions(out uint options);

        void SetDefaultFolder(IShellItem item);

        void SetFolder(IShellItem item);

        void GetFolder(out IShellItem item);

        void GetCurrentSelection(out IShellItem item);

        void SetFileName([MarshalAs(UnmanagedType.LPWStr)] string name);

        void GetFileName([MarshalAs(UnmanagedType.LPWStr)] out string name);

        void SetTitle([MarshalAs(UnmanagedType.LPWStr)] string title);

        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)] string text);

        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)] string label);

        void GetResult(out IShellItem item);

        void AddPlace(IShellItem item, int place);

        void SetDefaultExtension([MarshalAs(UnmanagedType.LPWStr)] string extension);

        void Close(int hr);

        void SetClientGuid(ref Guid guid);

        void ClearClientData();

        void SetFilter(IntPtr filter);

        void GetResults(out IntPtr items);

        void GetSelectedItems(out IntPtr items);
    }

    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr bindContext, ref Guid handler, ref Guid iid, out IntPtr result);

        void GetParent(out IShellItem parent);

        void GetDisplayName(uint form, out IntPtr name);

        void GetAttributes(uint mask, out uint attributes);

        void Compare(IShellItem other, uint hint, out int order);
    }
}
