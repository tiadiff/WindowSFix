using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowSFix;

internal static class Win32
{
    internal static bool IsAppWindow(nint hwnd)
    {
        if (GetAncestor(hwnd, GA_ROOT) != hwnd || hwnd == GetShellWindow())
            return false;

        uint style = GetWindowLongW(hwnd, GWL_STYLE);
        if ((style & WS_CHILD) != 0)
            return false;

        // Exclude menus, notifications and system surfaces, but keep dialogs
        // and regular borderless application windows.
        uint extra = GetWindowLongW(hwnd, GWL_EXSTYLE);
        if (WindowPolicy.IsOverlay(style, extra))
            return false;
        bool framed = (style & (WS_CAPTION | WS_THICKFRAME | WS_SYSMENU)) != 0;
        if (!framed && (extra & WS_EX_APPWINDOW) == 0 &&
            ((extra & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) != 0 || !IsWindowVisible(hwnd)))
            return false;

        var name = new StringBuilder(256);
        if (GetClassNameW(hwnd, name, name.Capacity) == 0)
            return false;
        if (name.ToString() is "Progman" or "WorkerW" or "Shell_TrayWnd" or
            "Shell_SecondaryTrayWnd" or "#32768" or "#32769" or "tooltips_class32" or
            "SysShadow" or "ComboLBox" or "IME" or "MSCTFIME UI" or "MultitaskingViewFrame")
            return false;

        if (GetWindowThreadProcessId(hwnd, out int pid) == 0 || pid <= 0)
            return false;
        try
        {
            using var owner = Process.GetProcessById(pid);
            return !WindowPolicy.IsCaptureHost(owner.ProcessName);
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // The window may have closed or belong to a protected process.
            return false;
        }
    }

    internal static bool IsCloaked(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out uint flags, sizeof(uint)) == 0 && flags != 0;

    // PerMonitorV2 keeps outer window bounds in physical pixels. Do not
    // convert them using the primary monitor's DPI.
    internal static bool Fit(nint hwnd, bool opening)
    {
        // A delayed retry must not resize a repurposed window or a recycled HWND.
        if (!IsAppWindow(hwnd))
            return false;
        if (IsZoomed(hwnd))
            return opening && ShowWindowAsync(hwnd, SW_SHOWNOACTIVATE);

        if (!GetWindowRect(hwnd, out Rect source))
            return false;
        Rectangle window = source.ToRectangle();
        if (window.Width <= 0 || window.Height <= 0)
            return false;

        // Use the largest overlap BEFORE resizing. Fall back to the nearest
        // monitor if a saved location no longer intersects the desktop.
        nint monitor = MonitorFromRect(ref source, MONITOR_DEFAULTTONEAREST);
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (monitor == 0 || !GetMonitorInfoW(monitor, ref info))
            return false;
        Rectangle target = WindowPlacement.Calculate(window, info.Bounds.ToRectangle(),
            info.Work.ToRectangle(), opening);
        if (window == target)
            return false;

        const uint flags = SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER |
                           SWP_ASYNCWINDOWPOS | SWP_NOSENDCHANGING;
        return SetWindowPos(hwnd, 0, target.X, target.Y, target.Width, target.Height, flags);
    }

    internal const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_DESTROY = 0x8001,
        EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003,
        EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_UNCLOAKED = 0x8018,
        EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B,
        EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    internal const int OBJID_WINDOW = 0, CHILDID_SELF = 0;
    internal const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20, SW_SHOWNOACTIVATE = 4;
    private const uint GA_ROOT = 2, DWMWA_CLOAKED = 14, MONITOR_DEFAULTTONEAREST = 2;
    private const uint WS_CHILD = 0x40000000, WS_CAPTION = 0x00C00000,
        WS_THICKFRAME = 0x00040000, WS_SYSMENU = 0x00080000,
        WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x00040000;
    private const uint SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010,
        SWP_NOOWNERZORDER = 0x0200, SWP_NOSENDCHANGING = 0x0400, SWP_ASYNCWINDOWPOS = 0x4000;

    [StructLayout(LayoutKind.Sequential)]
    private struct Rect
    {
        public int Left, Top, Right, Bottom;
        public readonly Rectangle ToRectangle() => Rectangle.FromLTRB(Left, Top, Right, Bottom);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MonitorInfo
    {
        public int Size;
        public Rect Bounds, Work;
        public uint Flags;
    }

    internal delegate void WinEventProc(nint hook, uint kind, nint hwnd, int obj, int child,
        uint thread, uint eventTime);

    [DllImport("user32.dll", SetLastError = true)]
    internal static extern nint SetWinEventHook(uint first, uint last, nint module,
        WinEventProc callback, uint processId, uint threadId, uint flags);

    [DllImport("user32.dll")]
    internal static extern bool UnhookWinEvent(nint hook);

    [DllImport("user32.dll")]
    internal static extern bool IsWindowVisible(nint hwnd);

    [DllImport("user32.dll")]
    internal static extern bool IsIconic(nint hwnd);

    [DllImport("user32.dll")]
    internal static extern bool IsZoomed(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int processId);

    [DllImport("user32.dll")]
    private static extern uint GetWindowLongW(nint hwnd, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder name, int count);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out uint value, int size);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromRect(ref Rect rect, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(nint hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y,
        int width, int height, uint flags);
}
