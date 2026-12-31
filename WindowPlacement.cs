using System;
using System.Drawing;

namespace WindowSFix;

internal static class WindowPlacement
{
    public const int MaxWidth = 1080;
    public const int MaxHeight = 1090;

    // All rectangles use the same physical desktop coordinates, including
    // negative origins for displays to the left of or above the primary one.
    public static Rectangle Calculate(Rectangle window, Rectangle monitor, Rectangle work,
        bool opening, SavedWindow? saved = null)
    {
        if (window.Width <= 0 || window.Height <= 0 || work.Width <= 0 || work.Height <= 0)
            return window;
        if (!opening && monitor.Contains(window))
            return window;

        int width = window.Width;
        int height = window.Height;
        if (opening)
        {
            // The fixed cap is a first-use fallback, not a ceiling on the
            // size a user chose before closing this type of application window.
            if (saved is { } previous && previous.IsValid())
            {
                width = previous.Width;
                height = previous.Height;
            }
            else
            {
                width = Math.Min(width, MaxWidth);
                height = Math.Min(height, MaxHeight);
            }
        }

        width = Math.Min(width, work.Width);
        height = Math.Min(height, work.Height);
        int x = Math.Clamp(window.Left, work.Left, work.Right - width);
        int y = Math.Clamp(window.Top, work.Top, work.Bottom - height);
        return new Rectangle(x, y, width, height);
    }
}
