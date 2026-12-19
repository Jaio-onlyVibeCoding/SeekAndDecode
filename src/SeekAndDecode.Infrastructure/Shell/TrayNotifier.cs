using System.Collections.Concurrent;
using System.Runtime.InteropServices;
using SeekAndDecode.Infrastructure.Logging;

namespace SeekAndDecode.Infrastructure.Shell;

/// <summary>A Windows notification (spec/30 "Watch folders", decision R1-7). Never throws.</summary>
public interface IDesktopNotifier
{
    /// <summary>The user clicked a notification; raised on a background thread.</summary>
    event EventHandler? Clicked;

    void Show(string title, string text);
}

/// <summary>
/// Notifications through the notification area icon (Shell_NotifyIcon with a balloon), which Windows 10 and 11 show as a normal notification;
/// it needs no package identity or Start menu shortcut, unlike the toast API, so it works for a portable exe. The icon is added only while a
/// notification is shown. One background thread owns a message-only window; nothing here ever runs on the UI thread.
/// </summary>
public sealed class TrayNotifier : IDesktopNotifier, IDisposable
{
    private const int WmApp = 0x8000;
    private const int CallbackMessage = WmApp + 1;
    private const int ShowMessage = WmApp + 2;
    private const int QuitMessage = WmApp + 3;
    private const int NinBalloonHide = 0x0403;
    private const int NinBalloonTimeout = 0x0404;
    private const int NinBalloonUserClick = 0x0405;
    private const int NimAdd = 0, NimModify = 1, NimDelete = 2, NimSetVersion = 4;
    private const int NifMessage = 0x1, NifIcon = 0x2, NifTip = 0x4, NifInfo = 0x10;
    private const int NiifInfo = 0x1;
    private const int NotifyIconVersion4 = 4;

    private readonly IAppLog _log;
    private readonly ConcurrentQueue<(string Title, string Text)> _pending = new();
    private readonly object _gate = new();
    private Thread? _thread;
    private IntPtr _window;
    private IntPtr _icon;
    private bool _iconShown;
    private bool _disposed;
    private WndProc? _proc;

    public TrayNotifier(IAppLog log) => _log = log ?? throw new ArgumentNullException(nameof(log));

    public event EventHandler? Clicked;

    private delegate IntPtr WndProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    public void Show(string title, string text)
    {
        ArgumentNullException.ThrowIfNull(title);
        ArgumentNullException.ThrowIfNull(text);
        try
        {
            lock (_gate)
            {
                if (_disposed)
                {
                    return;
                }

                if (_thread is null)
                {
                    _thread = new Thread(Run) { IsBackground = true, Name = "Notifications" };
                    if (OperatingSystem.IsWindows())
                    {
                        _thread.SetApartmentState(ApartmentState.STA);
                    }

                    _thread.Start();
                }
            }

            // Never waits (this is called on the UI thread): before the window exists, the thread shows what is queued once it is ready
            _pending.Enqueue((title, text));
            var window = Volatile.Read(ref _window);
            if (window != IntPtr.Zero)
            {
                PostMessage(window, ShowMessage, IntPtr.Zero, IntPtr.Zero);
            }
        }
        catch (Exception ex) when (ex is InvalidOperationException or ThreadStateException or OutOfMemoryException or ExternalException or DllNotFoundException or EntryPointNotFoundException)
        {
            _log.Warn($"The Windows notification could not be shown: {ex.Message}");
        }
    }

    public void Dispose()
    {
        lock (_gate)
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
        }

        if (_window != IntPtr.Zero)
        {
            PostMessage(_window, QuitMessage, IntPtr.Zero, IntPtr.Zero);
            _thread?.Join(TimeSpan.FromSeconds(2));
        }
    }

    private void Run()
    {
        try
        {
            _proc = Proc;
            var className = "SeekAndDecodeNotify" + Environment.ProcessId;
            var wc = new WndClassEx
            {
                cbSize = Marshal.SizeOf<WndClassEx>(),
                lpfnWndProc = Marshal.GetFunctionPointerForDelegate(_proc),
                hInstance = GetModuleHandle(null),
                lpszClassName = className,
            };
            if (RegisterClassEx(ref wc) == 0)
            {
                _log.Warn($"Notifications: the window class could not be registered (error {Marshal.GetLastWin32Error()}).");
                return;
            }

            // HWND_MESSAGE (-3): a message-only window, never shown
            var window = CreateWindowEx(0, className, "Seek and Decode notifications", 0, 0, 0, 0, 0, new IntPtr(-3), IntPtr.Zero, wc.hInstance, IntPtr.Zero);
            if (window == IntPtr.Zero)
            {
                _log.Warn($"Notifications: the message window could not be created (error {Marshal.GetLastWin32Error()}).");
                return;
            }

            _icon = LoadAppIcon();
            Volatile.Write(ref _window, window);
            PostMessage(_window, ShowMessage, IntPtr.Zero, IntPtr.Zero);
            while (GetMessage(out var msg, IntPtr.Zero, 0, 0) > 0)
            {
                TranslateMessage(ref msg);
                DispatchMessage(ref msg);
            }
        }
        catch (Exception ex) when (ex is ExternalException or DllNotFoundException or EntryPointNotFoundException or InvalidOperationException or ArgumentException)
        {
            _log.Warn($"Notifications stopped: {ex.Message}");
        }
        finally
        {
            RemoveIcon();
            if (_window != IntPtr.Zero)
            {
                DestroyWindow(_window);
                _window = IntPtr.Zero;
            }
        }
    }

    private IntPtr Proc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam)
    {
        try
        {
            switch (msg)
            {
                case ShowMessage:
                    while (_pending.TryDequeue(out var item))
                    {
                        ShowBalloon(item.Title, item.Text);
                    }

                    return IntPtr.Zero;
                case QuitMessage:
                    RemoveIcon();
                    PostQuitMessage(0);
                    return IntPtr.Zero;
                case CallbackMessage:
                    // Version 4: the event is in the low word of lParam
                    var notification = (int)(lParam.ToInt64() & 0xFFFF);
                    if (notification == NinBalloonUserClick)
                    {
                        RemoveIcon();
                        Clicked?.Invoke(this, EventArgs.Empty);
                    }
                    else if (notification is NinBalloonTimeout or NinBalloonHide)
                    {
                        RemoveIcon();
                    }

                    return IntPtr.Zero;
            }
        }
#pragma warning disable CA1031 // nothing may escape into the Windows message loop
        catch (Exception ex)
#pragma warning restore CA1031
        {
            _log.Warn($"Notifications: {ex.Message}");
        }

        return DefWindowProc(hwnd, msg, wParam, lParam);
    }

    private void ShowBalloon(string title, string text)
    {
        var data = NewData();
        if (!_iconShown)
        {
            data.uFlags = NifMessage | NifIcon | NifTip;
            data.szTip = "Seek and Decode";
            if (!ShellNotifyIcon(NimAdd, ref data))
            {
                _log.Warn("Notifications: the notification area icon could not be added.");
                return;
            }

            data.uTimeoutOrVersion = NotifyIconVersion4;
            ShellNotifyIcon(NimSetVersion, ref data);
            _iconShown = true;
        }

        data = NewData();
        data.uFlags = NifInfo;
        data.szInfoTitle = Cut(title, 63);
        data.szInfo = Cut(text, 255);
        data.dwInfoFlags = NiifInfo;
        if (!ShellNotifyIcon(NimModify, ref data))
        {
            _log.Warn("Notifications: Windows refused the notification.");
        }
    }

    private void RemoveIcon()
    {
        if (!_iconShown)
        {
            return;
        }

        var data = NewData();
        ShellNotifyIcon(NimDelete, ref data);
        _iconShown = false;
    }

    private NotifyIconData NewData() => new()
    {
        cbSize = Marshal.SizeOf<NotifyIconData>(),
        hWnd = _window,
        uID = 1,
        uCallbackMessage = CallbackMessage,
        hIcon = _icon,
        szTip = "",
        szInfo = "",
        szInfoTitle = "",
    };

    private static string Cut(string text, int max) => text.Length <= max ? text : text[..(max - 1)] + "…";

    private static IntPtr LoadAppIcon()
    {
        var path = Environment.ProcessPath;
        if (path is not null && ExtractIconEx(path, 0, out _, out var small, 1) > 0 && small != IntPtr.Zero)
        {
            return small;
        }

        return LoadIcon(IntPtr.Zero, new IntPtr(32512)); // IDI_APPLICATION
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct WndClassEx
    {
        public int cbSize;
        public int style;
        public IntPtr lpfnWndProc;
        public int cbClsExtra;
        public int cbWndExtra;
        public IntPtr hInstance;
        public IntPtr hIcon;
        public IntPtr hCursor;
        public IntPtr hbrBackground;
        public string? lpszMenuName;
        public string lpszClassName;
        public IntPtr hIconSm;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Msg
    {
        public IntPtr hwnd;
        public int message;
        public IntPtr wParam;
        public IntPtr lParam;
        public int time;
        public int ptX;
        public int ptY;
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct NotifyIconData
    {
        public int cbSize;
        public IntPtr hWnd;
        public int uID;
        public int uFlags;
        public int uCallbackMessage;
        public IntPtr hIcon;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 128)]
        public string szTip;
        public int dwState;
        public int dwStateMask;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)]
        public string szInfo;
        public int uTimeoutOrVersion;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 64)]
        public string szInfoTitle;
        public int dwInfoFlags;
        public Guid guidItem;
        public IntPtr hBalloonIcon;
    }

    [DllImport("shell32.dll", EntryPoint = "Shell_NotifyIconW", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool ShellNotifyIcon(int message, ref NotifyIconData data);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int ExtractIconEx(string file, int index, out IntPtr large, out IntPtr small, int icons);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern ushort RegisterClassEx(ref WndClassEx wc);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CreateWindowEx(int exStyle, string className, string windowName, int style, int x, int y, int width, int height,
        IntPtr parent, IntPtr menu, IntPtr instance, IntPtr param);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyWindow(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DefWindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetMessage(out Msg msg, IntPtr hwnd, int min, int max);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool TranslateMessage(ref Msg msg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr DispatchMessage(ref Msg msg);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam);

    [DllImport("user32.dll")]
    private static extern void PostQuitMessage(int exitCode);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr LoadIcon(IntPtr instance, IntPtr name);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr GetModuleHandle(string? name);
}
