using System;
using System.Drawing;

namespace WindowSFix;

internal static class WindowPlacement
{
    public const int MaxWidth = 1080;
    public const int MaxHeight = 1090;

    // All rectangles use the same physical desktop coordinates, including
    // negative origins for displays to the left of or above the primary one.
    public static Rectangle Calculate(Rectangle window, Rectangle monitor, Rectangle work, bool opening)
    {
        if (window.Width <= 0 || window.Height <= 0 || work.Width <= 0 || work.Height <= 0)
            return window;
        if (!opening && monitor.Contains(window))
            return window;

        int width = Math.Min(window.Width, work.Width);
        int height = Math.Min(window.Height, work.Height);
        if (opening)
        {
            width = Math.Min(width, MaxWidth);
            height = Math.Min(height, MaxHeight);
        }

        int x = Math.Clamp(window.Left, work.Left, work.Right - width);
        int y = Math.Clamp(window.Top, work.Top, work.Bottom - height);
        return new Rectangle(x, y, width, height);
    }
}
