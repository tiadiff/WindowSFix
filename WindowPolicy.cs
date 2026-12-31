using System;

namespace WindowSFix;

internal static class WindowPolicy
{
    private const uint WS_THICKFRAME = 0x00040000, WS_SYSMENU = 0x00080000;
    private const uint WS_EX_TOPMOST = 0x00000008, WS_EX_TOOLWINDOW = 0x00000080;
    private const uint WS_EX_NOACTIVATE = 0x08000000;

    // Only ordinary, resizable top-level windows own a size preference.
    // A file picker, splash or palette must not overwrite the main window.
    internal static bool CanRemember(uint style, uint extendedStyle, bool owned, string windowClass) =>
        !owned && (style & WS_THICKFRAME) != 0 &&
        (extendedStyle & (WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE)) == 0 &&
        windowClass != "#32770";

    // Exclude these hosts even during CREATE, before their final window styles
    // are known. Screen selection surfaces must match the actual display.
    internal static bool IsCaptureHost(string processName) =>
        processName.Equals("SnippingTool", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("ScreenClippingHost", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("ScreenSketch", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("ScreenSnipping", StringComparison.OrdinalIgnoreCase) ||
        processName.Equals("SnipAndSketch", StringComparison.OrdinalIgnoreCase);

    // On Windows 11 a screen clip can have WS_CAPTION despite being an overlay.
    // Test capabilities, not the title, UI language, display size or XAML class.
    internal static bool IsOverlay(uint style, uint extendedStyle)
    {
        const uint topmostTool = WS_EX_TOPMOST | WS_EX_TOOLWINDOW;
        return (extendedStyle & topmostTool) == topmostTool &&
            (style & (WS_THICKFRAME | WS_SYSMENU)) == 0;
    }
}
