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
    private const int MDT_EFFECTIVE_DPI = 0;

    internal const int QUNS_NOT_PRESENT = 1;
    internal const int QUNS_BUSY = 2;
    internal const int QUNS_RUNNING_D3D_FULL_SCREEN = 3;
    internal const int QUNS_PRESENTATION_MODE = 4;
    internal const int QUNS_ACCEPTS_NOTIFICATIONS = 5;
    internal const int QUNS_QUIET_TIME = 6;
    internal const int QUNS_APP = 7;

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
        bool isSameMonitor = fgMonitor == selfMonitor;
        bool hasVisibleTaskbar = !RectsEqual(selfMonitorInfo.rcMonitor, selfMonitorInfo.rcWork);
        long style = GetWindowLongPtrCompat(fg, GWL_STYLE).ToInt64();
        bool hasCaption = (style & WS_CAPTION) == WS_CAPTION;

        int notificationState = -1;
        bool hasNotificationState = SHQueryUserNotificationState(out notificationState) == 0;

        return EvaluateFullscreenState(
            coversSelfMonitor,
            isSameMonitor,
            hasVisibleTaskbar,
            hasCaption,
            hasNotificationState,
            notificationState);
    }

    public static bool EvaluateFullscreenState(
        bool coversSelfMonitor,
        bool isSameMonitor,
        bool hasVisibleTaskbar,
        bool hasCaption,
        bool hasNotificationState,
        int notificationState)
    {
        // Never suppress the widget when a fullscreen app is on a different monitor.
        if (!isSameMonitor && !coversSelfMonitor)
        {
            return false;
        }

        bool isExplicitFullscreenOrPresentation =
            hasNotificationState &&
            notificationState is QUNS_RUNNING_D3D_FULL_SCREEN or QUNS_PRESENTATION_MODE;

        if (isExplicitFullscreenOrPresentation && isSameMonitor)
        {
            return true;
        }

        if (!coversSelfMonitor)
        {
            return false;
        }

        // If the monitor has a visible taskbar (rcWork != rcMonitor), covering rcMonitor means
        // the foreground window covers the taskbar as well -> genuine fullscreen.
        if (hasVisibleTaskbar)
        {
            return true;
        }

        // Auto-hide taskbar edge case: borderless windows covering rcMonitor are fullscreen;
        // normal desktop windows with WS_CAPTION only suppress when explicitly in D3D fullscreen
        // or presentation mode (never for QUNS_ACCEPTS_NOTIFICATIONS / QUIET_TIME / APP).
        if (!hasCaption)
        {
            return true;
        }

        return isExplicitFullscreenOrPresentation;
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

    public static bool TryGetWindowPhysicalRect(IntPtr hwnd, out System.Drawing.Rectangle rect)
    {
        if (hwnd != IntPtr.Zero && GetWindowRect(hwnd, out RECT raw))
        {
            rect = System.Drawing.Rectangle.FromLTRB(raw.Left, raw.Top, raw.Right, raw.Bottom);
            return true;
        }

        rect = default;
        return false;
    }

    public static void SetWindowPhysicalTopLeft(IntPtr hwnd, int x, int y)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(
            hwnd,
            IntPtr.Zero,
            x,
            y,
            0,
            0,
            SWP_NOSIZE | SWP_NOZORDER | SWP_NOACTIVATE);
    }

    public static void SetWindowPhysicalBounds(IntPtr hwnd, int x, int y, int width, int height)
    {
        if (hwnd == IntPtr.Zero)
        {
            return;
        }

        SetWindowPos(
            hwnd,
            IntPtr.Zero,
            x,
            y,
            Math.Max(1, width),
            Math.Max(1, height),
            SWP_NOZORDER | SWP_NOACTIVATE);
    }

    public static double GetDpiScaleForWindow(IntPtr hwnd)
    {
        if (hwnd == IntPtr.Zero)
        {
            return 1.0;
        }

        IntPtr monitor = MonitorFromWindow(hwnd, MONITOR_DEFAULTTONEAREST);
        return GetDpiScaleForMonitor(monitor);
    }

    public static double GetDpiScaleForPoint(int physicalX, int physicalY)
    {
        IntPtr monitor = MonitorFromPoint(new POINT { X = physicalX, Y = physicalY }, MONITOR_DEFAULTTONEAREST);
        return GetDpiScaleForMonitor(monitor);
    }

    public static double GetDpiScaleForScreen(System.Windows.Forms.Screen screen)
    {
        ArgumentNullException.ThrowIfNull(screen);
        int centerX = screen.Bounds.Left + screen.Bounds.Width / 2;
        int centerY = screen.Bounds.Top + screen.Bounds.Height / 2;
        return GetDpiScaleForPoint(centerX, centerY);
    }

    public static double GetDpiScaleForMonitor(IntPtr hMonitor)
    {
        if (hMonitor == IntPtr.Zero)
        {
            return 1.0;
        }

        try
        {
            int hr = GetDpiForMonitor(hMonitor, MDT_EFFECTIVE_DPI, out uint dpiX, out _);
            if (hr == 0 && dpiX >= 48 && dpiX <= 960)
            {
                return dpiX / 96.0;
            }
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException)
        {
            // Fall back to 96 DPI (1.0x) on older Windows builds lacking shcore.dll.
        }

        return 1.0;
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

    [DllImport("user32.dll")]
    private static extern IntPtr MonitorFromPoint(POINT pt, uint dwFlags);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMonitorInfoW(IntPtr hMonitor, ref MONITORINFO lpmi);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType, out uint dpiX, out uint dpiY);

    [DllImport("shell32.dll")]
    private static extern int SHQueryUserNotificationState(out int pquns);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out POINT lpPoint);
}
