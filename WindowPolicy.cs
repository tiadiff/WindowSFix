using System;
using System.IO;

namespace WindowSFix;

internal static class WindowPolicy
{
    internal const string CoreWindowClass = "Windows.UI.Core.CoreWindow";

    private const uint WS_THICKFRAME = 0x00040000, WS_SYSMENU = 0x00080000;
    private const uint WS_CAPTION = 0x00C00000;
    private const uint WS_EX_TOPMOST = 0x00000008, WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_NOACTIVATE = 0x08000000;

    private static readonly string SystemApps = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.Windows), "SystemApps") + Path.DirectorySeparatorChar;

    // Every window the user can resize has a size preference, dialogs included.
    internal static bool CanRemember(uint style, uint extendedStyle) =>
        (style & WS_THICKFRAME) != 0 && (extendedStyle & WS_EX_NOACTIVATE) == 0;

    // A file picker, palette or options window is sized by its app for its
    // content. It has no first-use limit and must not affect the main window.
    internal static bool IsDialog(uint extendedStyle, bool owned, string windowClass) =>
        owned || (extendedStyle & WS_EX_TOOLWINDOW) != 0 || windowClass == "#32770";

    // Exclude these hosts even during CREATE, before their final window styles
    // are known. Screen selection surfaces must match the actual display.
    internal static bool IsCaptureHost(string processName) =>
        processName.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("ScreenClippingHost", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("ScreenSketch", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("ScreenSnipping", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("SnipAndSketch", StringComparison.OrdinalIgnoreCase);

    // Start, Search and similar panels draw inside a window that Windows sizes
    // itself, often as large as the display. Capping it hides their content.
    // Packaged apps stay managed: their visible frame has a different class.
    internal static bool IsShellSurface(string processName, string? imagePath, string windowClass, uint style) =>
        windowClass == CoreWindowClass ||
        // Windows installs its panel hosts here, so new ones are covered too.
        (imagePath != null && imagePath.StartsWith(SystemApps, StringComparison.OrdinalIgnoreCase)) ||
        processName.Equals("ShellHost", StringComparison.OrdinalIgnoreCase) ||
        // Explorer also owns the task switcher and taskbar flyouts. Unlike
        // those, its folder windows and dialogs have a caption.
        (processName.Equals("explorer", StringComparison.OrdinalIgnoreCase) &&
            (style & WS_CAPTION) != WS_CAPTION);

    // Windows starts these two hosts again by itself, with intact windows.
    internal static bool CanRestartPanel(string processName) =>
        processName.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("SearchHost", StringComparison.OrdinalIgnoreCase);

    // On Windows 11 a screen clip can have WS_CAPTION despite being an overlay.
    // Test capabilities, not the title, UI language, display size or XAML class.
    internal static bool IsOverlay(uint style, uint extendedStyle)
    {
        const uint topmostTool = WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
        return (extendedStyle & topmostTool) == topmostTool &&
            (style & (WS_THICKFRAME | WS_SYSMENU)) == 0;
    }
}
