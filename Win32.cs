using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Diagnostics;
using System.Drawing;
using System.Runtime.InteropServices;
using System.Text;

namespace WindowSFix;

// The key is null if the user cannot resize the window.
internal readonly record struct WindowIdentity(string? Key, bool Dialog);

// A size that a display cannot hold and what is left of it, at 100% scale.
internal readonly record struct ShrunkWindow(SavedWindow Wanted, SavedWindow Actual);

internal static class Win32
{
    internal static bool IsAppWindow(nint hwnd, out WindowIdentity identity, bool identify = true)
    {
        identity = default;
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
        string windowClass = name.ToString();
        if (windowClass is "Progman" or "WorkerW" or "Shell_TrayWnd" or
            "Shell_SecondaryTrayWnd" or "#32768" or "#32769" or "tooltips_class32" or
            "SysShadow" or "ComboLBox" or "IME" or "MSCTFIME UI" or "MultitaskingViewFrame")
            return false;

        if (GetWindowThreadProcessId(hwnd, out int pid) == 0 || pid <= 0)
            return false;
        try
        {
            using var owner = Process.GetProcessById(pid);
            string processName = owner.ProcessName;
            if (WindowPolicy.IsCaptureHost(processName) ||
                WindowPolicy.IsShellSurface(processName, ImagePath(pid), windowClass, style))
                return false;
            if (identify)
            {
                bool dialog = WindowPolicy.IsDialog(extra, GetWindow(hwnd, GW_OWNER) != 0, windowClass);
                string? key = WindowPolicy.CanRemember(style, extra)
                    ? WindowHistory.Key(processName, windowClass, dialog ? Title(hwnd) : null)
                    : null;
                identity = new WindowIdentity(key, dialog);
            }
            return true;
        }
        catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
        {
            // The window may have closed or belong to a protected process.
            return false;
        }
    }

    internal static nint RootWindow(nint hwnd) => GetAncestor(hwnd, GA_ROOT);

    internal static nint DisplayOf(nint hwnd) =>
        GetWindowRect(hwnd, out Rect bounds) ? MonitorFromRect(ref bounds, MONITOR_DEFAULTTONEAREST) : 0;

    internal static bool IsSnapped(nint hwnd)
    {
        try
        {
            return IsWindowArranged(hwnd);
        }
        catch (EntryPointNotFoundException)
        {
            // Available since Windows 10 version 1903.
            return false;
        }
    }

    private static string Title(nint hwnd)
    {
        var title = new StringBuilder(256);
        GetWindowTextW(hwnd, title, title.Capacity);
        return title.ToString();
    }

    internal static bool IsCloaked(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_CLOAKED, out uint flags, sizeof(uint)) == 0 && flags != 0;

    // Returns pixels at 100% scale, to compare and store sizes across displays.
    internal static SavedWindow? ReadSize(nint hwnd)
    {
        if (!IsWindowVisible(hwnd) || IsIconic(hwnd) || IsCloaked(hwnd) ||
            !GetWindowRect(hwnd, out Rect normal))
            return null;

        double scale = DisplayScale(MonitorFromRect(ref normal, MONITOR_DEFAULTTONEAREST));
        bool maximized = IsZoomed(hwnd);
        if (maximized)
        {
            var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
            if (!GetWindowPlacement(hwnd, ref placement))
                return null;
            normal = placement.Normal;
        }

        var size = new SavedWindow(normal.Right - normal.Left, normal.Bottom - normal.Top, maximized)
            .Scaled(1 / scale);
        return size.IsValid() ? size : null;
    }

    private static double DisplayScale(nint monitor) =>
        GetDpiForMonitor(monitor, MDT_EFFECTIVE_DPI, out uint dpi, out _) == 0 && dpi != 0 ? dpi / 96.0 : 1;

    // The primary display always contains the origin.
    internal static double PrimaryScale()
    {
        var origin = new Rect { Right = 1, Bottom = 1 };
        return DisplayScale(MonitorFromRect(ref origin, MONITOR_DEFAULTTONEAREST));
    }

    // PerMonitorV2 keeps outer window bounds in physical pixels. The saved size and
    // the limit are at 100% scale and follow the display where the window opens.
    internal static bool Fit(nint hwnd, bool opening, SavedWindow? saved, SavedWindow? limit,
        bool keepSize, bool centered, out ShrunkWindow? shrunk)
    {
        shrunk = null;
        // A delayed retry must not resize a repurposed window or a recycled HWND.
        if (!IsAppWindow(hwnd, out _, identify: false) || IsIconic(hwnd))
            return false;
        bool maximize = opening && saved is { Maximized: true };
        if (IsZoomed(hwnd))
        {
            if (maximize)
                return UpdateNormalSizeWhileMaximized(hwnd, saved!.Value);
            bool restore = opening && (saved != null || limit is { Maximized: false });
            return restore && IsWindowVisible(hwnd) && ShowWindowAsync(hwnd, SW_SHOWNOACTIVATE);
        }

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
        Rectangle bounds = info.Bounds.ToRectangle();
        Rectangle work = info.Work.ToRectangle();
        double scale = DisplayScale(monitor);
        var current = new SavedWindow(window.Width, window.Height, false).Scaled(1 / scale);
        SavedWindow wanted = WindowPlacement.Wanted(current, saved, limit);
        // Do not correct a difference that comes only from rounding.
        if (saved is { } known && known.SameSize(current))
            saved = limit = null;
        // Cutting a window that the user cannot resize would hide content for good.
        bool resizable = !keepSize && (GetWindowLongW(hwnd, GWL_STYLE) & WS_THICKFRAME) != 0;
        Rectangle target = WindowPlacement.Calculate(window, bounds, work, opening,
            saved?.Scaled(scale), limit?.Scaled(scale), resizable, centered);
        var actual = new SavedWindow(target.Width, target.Height, wanted.Maximized).Scaled(1 / scale);
        if (resizable && !actual.SameSize(wanted))
            shrunk = new ShrunkWindow(wanted, actual);
        // Applying the normal size and SW_SHOWMAXIMIZED in one asynchronous
        // request can leave a zoomed frame at normal dimensions. First confirm
        // the resize on a later event, then ask Windows to maximize it.
        if (window == target)
            return maximize && IsWindowVisible(hwnd) && ShowWindowAsync(hwnd, SW_SHOWMAXIMIZED);

        // Let the app see the request, so its own minimum size still applies.
        uint flags = SWP_NOACTIVATE | SWP_NOZORDER | SWP_NOOWNERZORDER | SWP_ASYNCWINDOWPOS;
        if (window.Size == target.Size)
            flags |= SWP_NOSIZE;
        return SetWindowPos(hwnd, 0, target.X, target.Y, target.Width, target.Height, flags);
    }

    private static bool UpdateNormalSizeWhileMaximized(nint hwnd, SavedWindow saved)
    {
        var placement = new Placement { Length = Marshal.SizeOf<Placement>() };
        if (!GetWindowPlacement(hwnd, ref placement) || placement.ShowCommand != SW_SHOWMAXIMIZED ||
            !IsWindowVisible(hwnd) || !GetWindowRect(hwnd, out var source))
            return false;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        nint handle = MonitorFromRect(ref source, MONITOR_DEFAULTTONEAREST);
        if (handle == 0 || !GetMonitorInfoW(handle, ref info))
            return false;

        // WINDOWPLACEMENT uses workspace coordinates for ordinary app windows.
        // Keep the normal size as well, so Restore Down also works correctly.
        Rectangle monitor = info.Bounds.ToRectangle();
        var workspace = new Rectangle(monitor.Location, info.Work.ToRectangle().Size);
        Rectangle normal = placement.Normal.ToRectangle();
        double scale = DisplayScale(handle);
        Rectangle target = WindowPlacement.Calculate(normal, monitor, workspace, true, saved.Scaled(scale));
        if (target == normal ||
            saved.SameSize(new SavedWindow(normal.Width, normal.Height, true).Scaled(1 / scale)))
            return false;

        placement.Normal = new Rect
        {
            Left = target.Left, Top = target.Top, Right = target.Right, Bottom = target.Bottom
        };
        placement.ShowCommand = SW_SHOWMAXIMIZED;
        placement.Flags = WPF_ASYNCWINDOWPLACEMENT;
        return SetWindowPlacement(hwnd, ref placement);
    }

    internal static int ExplorerProcessId()
    {
        nint taskbar = FindWindowExW(0, 0, "Shell_TrayWnd", null);
        return taskbar != 0 && GetWindowThreadProcessId(taskbar, out int pid) != 0 ? pid : 0;
    }

    // EnumWindows does not report Start and Search, so walk the top-level list.
    // Collect first: ending a host would invalidate the handle to continue from.
    internal static List<(int Owner, bool Clipped)> FindCoreWindows()
    {
        var found = new List<(int, bool)>();
        nint hwnd = 0;
        while ((hwnd = FindWindowExW(0, hwnd, WindowPolicy.CoreWindowClass, null)) != 0)
        {
            if (!GetWindowRect(hwnd, out Rect bounds) ||
                GetWindowThreadProcessId(hwnd, out int pid) == 0 || pid <= 0)
                continue;
            nint monitor = MonitorFromRect(ref bounds, MONITOR_DEFAULTTONEAREST);
            var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
            bool clipped = monitor != 0 && GetMonitorInfoW(monitor, ref info) &&
                WindowPlacement.IsFirstUseLimit(bounds.ToRectangle(), info.Work.ToRectangle());
            found.Add((pid, clipped));
        }
        return found;
    }

    // The outer rectangle includes invisible resize borders, which can reach a
    // neighboring display when the visible window does not.
    internal static Rectangle VisibleFrame(nint hwnd) =>
        DwmGetWindowAttribute(hwnd, DWMWA_EXTENDED_FRAME_BOUNDS, out Rect frame, Marshal.SizeOf<Rect>()) == 0 ||
        GetWindowRect(hwnd, out frame)
            ? frame.ToRectangle()
            : Rectangle.Empty;

    // Explorer has no administrator rights. When WindowSFix does, Windows drops
    // the message that tells the tray icon to return after an Explorer restart.
    internal static void AllowTaskbarCreated() =>
        ChangeWindowMessageFilter(RegisterWindowMessageW("TaskbarCreated"), MSGFLT_ADD);

    // Unlike Process.MainModule, this also works for protected processes.
    private static string? ImagePath(int pid)
    {
        nint process = OpenProcess(PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
        if (process == 0)
            return null;
        try
        {
            var path = new StringBuilder(1024);
            int length = path.Capacity;
            return QueryFullProcessImageNameW(process, 0, path, ref length) ? path.ToString() : null;
        }
        finally
        {
            CloseHandle(process);
        }
    }

    internal const uint EVENT_OBJECT_CREATE = 0x8000, EVENT_OBJECT_DESTROY = 0x8001,
        EVENT_OBJECT_SHOW = 0x8002, EVENT_OBJECT_HIDE = 0x8003,
        EVENT_OBJECT_LOCATIONCHANGE = 0x800B, EVENT_OBJECT_UNCLOAKED = 0x8018,
        EVENT_SYSTEM_MOVESIZESTART = 0x000A, EVENT_SYSTEM_MOVESIZEEND = 0x000B,
        EVENT_SYSTEM_CAPTURESTART = 0x0008, EVENT_SYSTEM_CAPTUREEND = 0x0009,
        EVENT_SYSTEM_MINIMIZESTART = 0x0016, EVENT_SYSTEM_MINIMIZEEND = 0x0017;
    internal const int OBJID_WINDOW = 0, CHILDID_SELF = 0;
    internal const uint WINEVENT_OUTOFCONTEXT = 0, WINEVENT_SKIPOWNPROCESS = 2;
    private const int GWL_STYLE = -16, GWL_EXSTYLE = -20, SW_SHOWNOACTIVATE = 4;
    private const int SW_SHOWMAXIMIZED = 3;
    private const uint GW_OWNER = 4, WPF_ASYNCWINDOWPLACEMENT = 4;
    private const uint GA_ROOT = 2, DWMWA_CLOAKED = 14, MONITOR_DEFAULTTONEAREST = 2;
    private const uint DWMWA_EXTENDED_FRAME_BOUNDS = 9, MSGFLT_ADD = 1;
    private const uint PROCESS_QUERY_LIMITED_INFORMATION = 0x1000;
    private const int MDT_EFFECTIVE_DPI = 0;
    private const uint WS_CHILD = 0x40000000, WS_CAPTION = 0x00C00000,
        WS_THICKFRAME = 0x00040000, WS_SYSMENU = 0x00080000,
        WS_EX_TOOLWINDOW = 0x80, WS_EX_NOACTIVATE = 0x08000000, WS_EX_APPWINDOW = 0x00040000;
    private const uint SWP_NOSIZE = 0x0001, SWP_NOZORDER = 0x0004, SWP_NOACTIVATE = 0x0010,
        SWP_NOOWNERZORDER = 0x0200, SWP_ASYNCWINDOWPOS = 0x4000;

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

    [StructLayout(LayoutKind.Sequential)]
    private struct Placement
    {
        public int Length;
        public uint Flags, ShowCommand;
        public int MinX, MinY, MaxX, MaxY;
        public Rect Normal;
    }

    internal delegate bool EnumWindowProc(nint hwnd, nint parameter);

    [DllImport("user32.dll")]
    internal static extern bool EnumWindows(EnumWindowProc callback, nint parameter);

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
    private static extern bool IsWindowArranged(nint hwnd);

    [DllImport("user32.dll")]
    private static extern nint GetAncestor(nint hwnd, uint flags);

    [DllImport("user32.dll")]
    private static extern nint GetWindow(nint hwnd, uint relation);

    [DllImport("user32.dll")]
    private static extern nint GetShellWindow();

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(nint hwnd, out int processId);

    [DllImport("user32.dll")]
    private static extern uint GetWindowLongW(nint hwnd, int index);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetClassNameW(nint hwnd, StringBuilder name, int count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int GetWindowTextW(nint hwnd, StringBuilder title, int count);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern nint FindWindowExW(nint parent, nint after, string? windowClass, string? title);

    [DllImport("user32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll")]
    private static extern bool ChangeWindowMessageFilter(uint message, uint action);

    [DllImport("kernel32.dll")]
    private static extern nint OpenProcess(uint access, bool inherit, int processId);

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern bool QueryFullProcessImageNameW(nint process, uint flags, StringBuilder path, ref int length);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(nint handle);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out uint value, int size);

    [DllImport("dwmapi.dll")]
    private static extern int DwmGetWindowAttribute(nint hwnd, uint attribute, out Rect value, int size);

    [DllImport("user32.dll")]
    private static extern bool GetWindowRect(nint hwnd, out Rect rect);

    [DllImport("user32.dll")]
    private static extern bool GetWindowPlacement(nint hwnd, ref Placement placement);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPlacement(nint hwnd, ref Placement placement);

    [DllImport("user32.dll")]
    private static extern nint MonitorFromRect(ref Rect rect, uint flags);

    [DllImport("user32.dll")]
    private static extern bool GetMonitorInfoW(nint monitor, ref MonitorInfo info);

    [DllImport("shcore.dll")]
    private static extern int GetDpiForMonitor(nint monitor, int type, out uint dpiX, out uint dpiY);

    [DllImport("user32.dll")]
    private static extern bool ShowWindowAsync(nint hwnd, int command);

    [DllImport("user32.dll")]
    private static extern bool SetWindowPos(nint hwnd, nint after, int x, int y,
        int width, int height, uint flags);
}
