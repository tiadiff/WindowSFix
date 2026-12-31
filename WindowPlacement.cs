using System;
using System.Drawing;
using System.Linq;

namespace WindowSFix;

internal static class WindowPlacement
{
    // The first-use limit at 100% scale. It grows with the scale of the display.
    public const int MaxWidth = 1080;
    public const int MaxHeight = 1090;

    // All rectangles use the same physical desktop coordinates, including
    // negative origins for displays to the left of or above the primary one.
    // The saved size and the limit must already match the scale of the display.
    public static Rectangle Calculate(Rectangle window, Rectangle monitor, Rectangle work,
        bool opening, SavedWindow? saved = null, SavedWindow? limit = null, bool resizable = true,
        bool centered = false)
    {
        if (window.Width <= 0 || window.Height <= 0 || work.Width <= 0 || work.Height <= 0)
            return window;
        if (!opening && monitor.Contains(window))
            return window;
        // A full-screen game or player covers the whole display on purpose.
        if (!resizable && window.Contains(monitor))
            return window;

        int width = window.Width;
        int height = window.Height;
        if (resizable)
        {
            // The limit is a first-use fallback, not a ceiling on the size a
            // user chose for this kind of window.
            if (opening && saved is { } previous && previous.IsValid())
            {
                width = previous.Width;
                height = previous.Height;
            }
            else if (opening && limit is { } most)
            {
                width = Math.Min(width, most.Width);
                height = Math.Min(height, most.Height);
            }
            width = Math.Min(width, work.Width);
            height = Math.Min(height, work.Height);
        }

        // Apps usually center a dialog, so grow or shrink it around its center.
        int left = centered ? window.Left + (window.Width - width) / 2 : window.Left;
        int top = centered ? window.Top + (window.Height - height) / 2 : window.Top;
        int x = Math.Clamp(left, work.Left, Math.Max(work.Left, work.Right - width));
        int y = Math.Clamp(top, work.Top, Math.Max(work.Top, work.Bottom - height));
        return new Rectangle(x, y, width, height);
    }

    // The exact size the limit left behind up to version 1.1.0, which ignored the
    // scale. False if the work area is so small that an intact window matches it.
    public static bool IsFirstUseLimit(Rectangle window, Rectangle work) =>
        window.Size != work.Size &&
        window.Width == Math.Min(MaxWidth, work.Width) &&
        window.Height == Math.Min(MaxHeight, work.Height);

    // The size a window should have before the display restricts it, at 100% scale.
    public static SavedWindow Wanted(SavedWindow current, SavedWindow? saved, SavedWindow? limit) =>
        saved ?? (limit is { } most
            ? current with
            {
                Width = Math.Min(current.Width, most.Width),
                Height = Math.Min(current.Height, most.Height)
            }
            : current);

    // Ignore a few shared pixels, which rounding at mixed scales can cause.
    public static bool SpansDisplays(Rectangle frame, Rectangle[] displays)
    {
        frame.Inflate(-8, -8);
        return displays.Count(display => display.IntersectsWith(frame)) > 1;
    }
}
