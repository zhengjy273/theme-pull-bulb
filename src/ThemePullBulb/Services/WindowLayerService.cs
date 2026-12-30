using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace ThemePullBulb.Services;

public sealed class WindowLayerService
{
    private const int GWL_STYLE = -16;
    private const int GWL_EXSTYLE = -20;

    private const long WS_CAPTION = 0x00C00000L;
    private const long WS_EX_TOOLWINDOW = 0x00000080L;
    private const long WS_EX_APPWINDOW = 0x00040000L;
    private const long WS_EX_NOACTIVATE = 0x08000000L;

    private static readonly IntPtr HWND_TOPMOST = new(-1);
    private static readonly IntPtr HWND_BOTTOM = new(1);

    private const uint SWP_NOSIZE = 0x0001;
    private const uint SWP_NOMOVE = 0x0002;
    private const uint SWP_NOZORDER = 0x0004;
    private const uint SWP_NOACTIVATE = 0x0010;
    private const uint SWP_FRAMECHANGED = 0x0020;
    private const uint SWP_SHOWWINDOW = 0x0040;
    private const uint SWP_HIDEWINDOW = 0x0080;

    private const int WM_SETTINGCHANGE = 0x001A;
    private const int WM_MOUSEACTIVATE = 0x0021;
    private const int WM_WINDOWPOSCHANGING = 0x0046;
    private const int WM_SYSCOMMAND = 0x0112;

    private const int MA_NOACTIVATE = 3;
    private const long SC_MINIMIZE = 0xF020;

    private const uint MONITOR_DEFAULTTONEAREST = 0x00000002;

    private const int QUNS_BUSY = 2;
    private const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    private const int QUNS_PRESENTATION_MODE = 4;

    private const int FullscreenTolerancePx = 2;

    private static readonly HashSet<string> ExcludedShellClasses = new(StringComparer.OrdinalIgnoreCase)
    {
        "Progman",
        "WorkerW",
        "Shell_TrayWnd",
        "Shell_SecondaryTrayWnd",
        "NotifyIconOverflowWindow"
    };

    public void ApplyToolWindowStyle(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        long exStyle = GetWindowLongPtrCompat(hwnd, GWL_EXSTYLE).ToInt64();
        exStyle |= WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE;
        exStyle &= ~WS_EX_APPWINDOW;

        SetWindowLongPtrCompat(hwnd, GWL_EXSTYLE, new IntPtr(exStyle));
        SetWindowPos(
            hwnd,
            IntPtr.Zero,
            0,
            0,
            0,
            0,
            SWP_NOMOVE | SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE | SWP_FRAMECHANGED);
    }

    public void ApplyLayerMode(System.Windows.Window window, bool alwaysOnTop)
    {
        ArgumentNullException.ThrowIfNull(window);

        var hwnd = new WindowInteropHelper(window).Handle;
        if (alwaysOnTop)
        {
            window.Topmost = true;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(
                    hwnd,
                    HWND_TOPMOST,
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }
        else
        {
            window.Topmost = false;
            if (hwnd != IntPtr.Zero)
            {
                SetWindowPos(
                    hwnd,
                    HWND_BOTTOM,
                    0,
                    0,
                    0,
                    0,
                    SWP_NOMOVE | SWP_NOSIZE | SWP_NOACTIVATE);
            }
        }
    }

    public IntPtr HandleWindowMessage(
        IntPtr hwnd,
        int msg,
        IntPtr wParam,
        IntPtr lParam,
        bool alwaysOnTop,
        Action? onImmersiveColorSetChanged,
        ref bool handled)
    {
        switch (msg)
        {
            case WM_SETTINGCHANGE:
            {
                if (lParam != IntPtr.Zero)
                {
                    string? settingName = Marshal.PtrToStringUni(lParam);
                    if (string.Equals(settingName, "ImmersiveColorSet", StringComparison.OrdinalIgnoreCase))
                    {
                        onImmersiveColorSetChanged?.Invoke();
                    }
                }

                return IntPtr.Zero;
            }

            case WM_MOUSEACTIVATE:
            {
                handled = true;
                return new IntPtr(MA_NOACTIVATE);
            }

            case WM_WINDOWPOSCHANGING when !alwaysOnTop && lParam != IntPtr.Zero:
            {
                var pos = Marshal.PtrToStructure<WINDOWPOS>(lParam);

                // Do not interfere with intentional hide/close transitions.
                if ((pos.flags & SWP_HIDEWINDOW) == 0)
                {
                    if ((pos.flags & SWP_SHOWWINDOW) != 0)
                    {
                        pos.hwndInsertAfter = HWND_BOTTOM;
                        pos.flags &= ~SWP_NOZORDER;
                        Marshal.StructureToPtr(pos, lParam, false);
                    }
                    else if ((pos.flags & SWP_NOZORDER) == 0 && pos.hwndInsertAfter != HWND_BOTTOM)
                    {
                        pos.hwndInsertAfter = HWND_BOTTOM;
                        Marshal.StructureToPtr(pos, lParam, false);
                    }
                }

                return IntPtr.Zero;
            }

            case WM_SYSCOMMAND when !alwaysOnTop:
            {
                if ((wParam.ToInt64() & 0xFFF0) == SC_MINIMIZE)
                {
                    handled = true;
                    return IntPtr.Zero;
                }

                return IntPtr.Zero;
            }

            default:
                return IntPtr.Zero;
        }
    }

    public bool IsFullscreenCoveringWindowMonitor(IntPtr selfHwnd)
    {
        if (selfHwnd == IntPtr.Zero)
        {
            return false;
        }

        IntPtr selfMonitor = MonitorFromWindow(selfHwnd, MONITOR_DEFAULTTONEAREST);
        if (selfMonitor == IntPtr.Zero)
        {
            return false;
        }

        var selfMonitorInfo = new MONITORINFO { cbSize = Marshal.SizeOf<MONITORINFO>() };
        if (!GetMonitorInfoW(selfMonitor, ref selfMonitorInfo))
        {
            return false;
        }

        IntPtr fg = GetForegroundWindow();
        if (fg == IntPtr.Zero || fg == selfHwnd)
        {
            return false;
        }

        GetWindowThreadProcessId(fg, out uint fgProcessId);
        if (fgProcessId == (uint)Environment.ProcessId)
        {
            return false;
        }

        if (!IsWindowVisible(fg) || IsIconic(fg))
        {
            return false;
        }

        string className = GetWindowClassName(fg);
        if (string.IsNullOrEmpty(className) || ExcludedShellClasses.Contains(className))
        {
            return false;
        }

        IntPtr fgMonitor = MonitorFromWindow(fg, MONITOR_DEFAULTTONEAREST);
        bool hasRect = GetWindowRect(fg, out RECT fgRect);
        bool coversSelfMonitor = hasRect && RectCoversMonitor(fgRect, selfMonitorInfo.rcMonitor);

        // Never suppress the widget when a fullscreen app is on a different monitor.
        if (fgMonitor != selfMonitor && !coversSelfMonitor)
        {
            return false;
        }

        int notificationState = -1;
        bool hasNotificationState = SHQueryUserNotificationState(out notificationState) == 0;
        if (hasNotificationState &&
            fgMonitor == selfMonitor &&
            (notificationState == QUNS_RUNNING_D3D_FULL_SCREEN || notificationState == QUNS_PRESENTATION_MODE))
        {
            return true;
        }

        if (!coversSelfMonitor)
        {
            return false;
        }

        // If the monitor has a visible taskbar (rcWork != rcMonitor), covering rcMonitor means
        // the foreground window covers the taskbar as well -> genuine fullscreen.
        if (!RectsEqual(selfMonitorInfo.rcMonitor, selfMonitorInfo.rcWork))
        {
            return true;
        }

        // Auto-hide taskbar edge case: distinguish fullscreen from a normal captioned maximized window.
        long style = GetWindowLongPtrCompat(fg, GWL_STYLE).ToInt64();
        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;
        if (!hasCaption)
        {
            return true;
        }

        return hasNotificationState && notificationState >= QUNS_BUSY;
    }

    public static bool TryGetCursorPhysicalPosition(out System.Drawing.Point point)
    {
        if (GetCursorPos(out POINT raw))
        {
            point = new System.Drawing.Point(raw.X, raw.Y);
            return true;
        }

        point = default;
        return false;
    }

    private static bool RectCoversMonitor(RECT windowRect, RECT monitorRect)
    {
        return windowRect.Left <= monitorRect.Left + FullscreenTolerancePx &&
               windowRect.Top <= monitorRect.Top + FullscreenTolerancePx &&
               windowRect.Right >= monitorRect.Right - FullscreenTolerancePx &&
               windowRect.Bottom >= monitorRect.Bottom - FullscreenTolerancePx;
    }

    private static bool RectsEqual(RECT a, RECT b)
    {
        return a.Left == b.Left && a.Top == b.Top && a.Right == b.Right && a.Bottom == b.Bottom;
    }

    private static string GetWindowClassName(IntPtr hwnd)
    {
        var buffer = new char[256];
        int length = GetClassNameW(hwnd, buffer, buffer.Length);
        return length > 0 ? new string(buffer, 0, length) : string.Empty;
    }

    private static IntPtr GetWindowLongPtrCompat(IntPtr hwnd, int index)
    {
        return IntPtr.Size == 8
            ? GetWindowLongPtr64(hwnd, index)
            : new IntPtr(GetWindowLong32(hwnd, index));
    }

    private static IntPtr SetWindowLongPtrCompat(IntPtr hwnd, int index, IntPtr newLong)
    {
        return IntPtr.Size == 8
            ? SetWindowLongPtr64(hwnd, index, newLong)
            : new IntPtr(SetWindowLong32(hwnd, index, newLong.ToInt32()));
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WINDOWPOS
    {
        public IntPtr hwnd;
        public IntPtr hwndInsertAfter;
        public int x;
        public int y;
        public int cx;
        public int cy;
        public uint flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct RECT
    {
        public int Left;
        public int Top;
        public int Right;
        public int Bottom;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct POINT
    {
        public int X;
        public int Y;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MONITORINFO
    {
        public int cbSize;
        public RECT rcMonitor;
        public RECT rcWork;
        public uint dwFlags;
    }

    [DllImport("user32.dll", EntryPoint = "GetWindowLongW", SetLastError = true)]
    private static extern int GetWindowLong32(IntPtr hwnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr GetWindowLongPtr64(IntPtr hwnd, int nIndex);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongW", SetLastError = true)]
    private static extern int SetWindowLong32(IntPtr hwnd, int nIndex, int dwNewLong);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW", SetLastError = true)]
    private static extern IntPtr SetWindowLongPtr64(IntPtr hwnd, int nIndex, IntPtr dwNewLong);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetWindowPos(
        IntPtr hwnd,
        IntPtr hwndInsertAfter,
        int x,
        int y,
        int cx,
        int cy,
        uint uFlags);

    [DllImport("user32.dll")]
    private static extern IntPtr GetForegroundWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint lpdwProcessId);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsWindowVisible(IntPtr hwnd);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool IsIconic(IntPtr hwnd);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern int GetClassNameW(IntPtr hwnd, [Out] char[] lpClassName, int nMaxCount);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetWindowRect(IntPtr hwnd, out RECT lpRect);

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);
}
