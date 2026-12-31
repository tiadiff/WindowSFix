using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;
using static WindowSFix.Win32;

namespace WindowSFix;

internal static class Program
{
    [STAThread]
    private static int Main()
    {
        using var instance = OpenInstanceMutex(out bool first);
        if (!first)
            return 0;

        ApplicationConfiguration.Initialize();
        if (Application.HighDpiMode != HighDpiMode.PerMonitorV2)
        {
            MessageBox.Show("Per-monitor DPI awareness is required to measure physical pixels.", "WindowSFix");
            return 1;
        }

        using var watcher = new WindowWatcher();
        try
        {
            watcher.Start();
        }
        catch (Win32Exception error)
        {
            MessageBox.Show($"Cannot subscribe to window events: {error.Message}", "WindowSFix");
            return 1;
        }

        AllowTaskbarCreated();
        using var repair = new PanelRepair();
        using var stream = typeof(Program).Assembly.GetManifestResourceStream("WindowSFix.ico")!;
        using var trayIcon = new Icon(stream, SystemInformation.SmallIconSize);
        using var glyph = trayIcon.ToBitmap();
        using var titleFont = new Font(SystemFonts.MenuFont!, FontStyle.Bold);
        using var menu = CreateTrayMenu(titleFont, glyph);
        using var icon = new NotifyIcon
        {
            Icon = trayIcon,
            Text = "WindowSFix – Remember window sizes",
            ContextMenuStrip = menu,
            Visible = true
        };
        Application.Run();
        return 0;
    }

    private static Mutex? OpenInstanceMutex(out bool first)
    {
        try
        {
            return new Mutex(false, @"Local\WindowSFix", out first);
        }
        catch (UnauthorizedAccessException)
        {
            // The running instance was started as administrator.
            first = false;
            return null;
        }
    }

    internal static ContextMenuStrip CreateTrayMenu(Font titleFont, Image glyph)
    {
        var menu = new ContextMenuStrip();
        menu.Items.Add(new ToolStripLabel($"WindowSFix   v{Application.ProductVersion}", glyph)
        {
            Font = titleFont,
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(0, 4, 0, 2)
        });
        menu.Items.Add(new ToolStripLabel("Remember last window size")
        {
            TextAlign = ContentAlignment.MiddleLeft
        });
        menu.Items.Add(new ToolStripLabel(
            $"First use: up to {WindowPlacement.MaxWidth} × {WindowPlacement.MaxHeight} at 100% scale")
        {
            TextAlign = ContentAlignment.MiddleLeft,
            Padding = new Padding(0, 0, 0, 4)
        });
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit WindowSFix", null, (_, _) => Application.ExitThread());
        return menu;
    }
}

internal sealed class WindowWatcher : IDisposable
{
    // Give apps time to restore saved geometry or react to a DPI change after SHOW.
    // The opening cap must not become a permanent size restriction.
    private const int OpeningMs = 1800;

    private sealed class State(WindowIdentity identity, bool opening)
    {
        public readonly string? Key = identity.Key;
        public readonly bool Dialog = identity.Dialog;

        // The size the app chose. Empty if the window predates WindowSFix.
        public SavedWindow Opened;

        // The size to restore for a known kind of window, or the limit for an
        // unknown one. Both stay null if only the app may decide the size.
        public SavedWindow? Saved, Limit;

        // The state when opening ended, to recognize what the user changed.
        public SavedWindow? Initial;
        public SavedWindow? LastVisible, DragStart;
        public bool Resized, Hidden, KeepSize;

        // The size and the display when nothing was left to correct, and the size
        // to return to after a smaller display made the window shrink.
        public SavedWindow? Stable, Wanted, Restore;
        public nint Display;

        public bool FirstDisplay = opening;
        public bool Settled;
        public bool Moving;
        public long LimitUntil;
        public long CheckAt;
        public long LastRequest;
        public int Requests;

        public bool Opening => FirstDisplay || LimitUntil != 0;

        public void Minimized()
        {
            // A window started minimized opens on its first restore.
            bool reopens = Opening && !Settled;
            EndOpening();
            FirstDisplay = reopens;
            CheckAt = 0;
            Moving = false;
        }

        public void EndOpening()
        {
            FirstDisplay = false;
            LimitUntil = 0;
            Requests = 0;
            Initial ??= LastVisible;
        }

        public void Observe(nint hwnd)
        {
            if (Key == null || ReadSize(hwnd) is not { } current)
                return;

            // A caption double-click/maximize button does not necessarily emit
            // MOVESIZESTART. Do not undo it after the initial size has settled.
            if (Settled && Opening && LastVisible is { } previous &&
                previous.Maximized != current.Maximized)
                EndOpening();
            LastVisible = current;
        }

        // An app can keep a hidden window and show it again for something else.
        public bool IsReused(SavedWindow? shown) =>
            Hidden && shown is { } now && LastVisible is { } last && !now.SameSize(last);

        public void EndDrag(nint hwnd)
        {
            Observe(hwnd);
            // On the way to another display, Windows or the app can change the size.
            // Snapping a window does so too. Neither is a size the user chose.
            bool moved = Display != 0 && Display != DisplayOf(hwnd);
            if (!moved && !IsSnapped(hwnd) &&
                DragStart is { } before && LastVisible is { } after && !before.SameSize(after))
            {
                Resized = true;
                KeepSize = false;
                Wanted = null;
            }
            DragStart = null;
        }
    }

    private readonly WindowHistory history =
        new(Path.Combine(AppContext.BaseDirectory, "WindowSFix.state.json"), PrimaryScale());
    private readonly Dictionary<nint, State> windows = new();
    private readonly List<nint> hooks = new();
    private readonly WinEventProc onEvent;
    private readonly System.Windows.Forms.Timer timer = new() { Interval = 35 };

    public WindowWatcher()
    {
        onEvent = HandleEvent;
        timer.Tick += CheckPending;
    }

    public void Start()
    {
        Subscribe(EVENT_OBJECT_CREATE, EVENT_OBJECT_HIDE);
        Subscribe(EVENT_OBJECT_LOCATIONCHANGE, EVENT_OBJECT_LOCATIONCHANGE);
        Subscribe(EVENT_OBJECT_UNCLOAKED, EVENT_OBJECT_UNCLOAKED);
        Subscribe(EVENT_SYSTEM_MINIMIZESTART, EVENT_SYSTEM_MINIMIZEEND);
        Subscribe(EVENT_SYSTEM_MOVESIZESTART, EVENT_SYSTEM_MOVESIZEEND);
        Subscribe(EVENT_SYSTEM_CAPTURESTART, EVENT_SYSTEM_CAPTUREEND);

        // Observe already open windows so that resizing one is also remembered.
        // Leave them alone unless they are split between displays, for example
        // because an app started earlier at sign-in.
        Rectangle[] displays = Screen.AllScreens.Select(screen => screen.Bounds).ToArray();
        EnumWindows((hwnd, _) =>
        {
            if (IsWindowVisible(hwnd) && !IsCloaked(hwnd) &&
                IsAppWindow(hwnd, out WindowIdentity identity))
            {
                var existing = new State(identity, opening: false);
                existing.Observe(hwnd);
                existing.Initial = existing.LastVisible;
                existing.Stable = existing.LastVisible;
                existing.Display = DisplayOf(hwnd);
                windows.TryAdd(hwnd, existing);
                if (WindowPlacement.SpansDisplays(VisibleFrame(hwnd), displays))
                    Check(hwnd, existing);
            }
            return true;
        }, 0);
    }

    private void Subscribe(uint first, uint last)
    {
        nint hook = SetWinEventHook(first, last, 0, onEvent, 0, 0,
            WINEVENT_OUTOFCONTEXT | WINEVENT_SKIPOWNPROCESS);
        if (hook == 0)
            throw new Win32Exception(Marshal.GetLastWin32Error());
        hooks.Add(hook);
    }

    private void HandleEvent(nint hook, uint kind, nint hwnd, int obj, int child,
        uint thread, uint eventTime)
    {
        if (hwnd == 0 || obj != OBJID_WINDOW || child != CHILDID_SELF)
            return;

        if (kind is EVENT_SYSTEM_CAPTURESTART or EVENT_SYSTEM_CAPTUREEND)
        {
            // Some apps draw their own frame and resize it while they capture the
            // mouse, without MOVESIZE events. The capture can be in a child window.
            nint root = RootWindow(hwnd);
            if (!windows.TryGetValue(root, out var captured) || captured.Moving)
                return;
            if (kind == EVENT_SYSTEM_CAPTURESTART)
            {
                captured.DragStart = captured.LastVisible;
                return;
            }
            captured.EndDrag(root);
            if (captured.Resized)
                Schedule(captured, Environment.TickCount64 + 150);
            return;
        }

        if (kind is EVENT_OBJECT_HIDE or EVENT_OBJECT_DESTROY)
        {
            // WinEvents arrive asynchronously. The handle can already be invalid
            // on DESTROY, so use the last observed non-minimized size.
            if (!windows.TryGetValue(hwnd, out var closed))
                return;
            Remember(closed);
            closed.Hidden = true;
            if (kind == EVENT_OBJECT_DESTROY)
                windows.Remove(hwnd);
            return;
        }

        if (kind is EVENT_OBJECT_CREATE or EVENT_OBJECT_SHOW)
        {
            // Never touch a hidden window. Its app may still be preparing it, and
            // the size at which it appears identifies the kind of window.
            if (!IsWindowVisible(hwnd) || !IsAppWindow(hwnd, out WindowIdentity identity))
                return;
            if (!windows.TryGetValue(hwnd, out var shown) || shown.Key != identity.Key ||
                shown.IsReused(ReadSize(hwnd)))
                windows[hwnd] = shown = new State(identity, opening: true);
            shown.Hidden = false;
            Check(hwnd, shown);
            return;
        }

        if (!windows.TryGetValue(hwnd, out State? state))
        {
            // Also handle a previously untracked window dragged into view.
            if (kind is not (EVENT_SYSTEM_MOVESIZESTART or EVENT_SYSTEM_MOVESIZEEND) ||
                !IsAppWindow(hwnd, out WindowIdentity identity))
                return;
            windows[hwnd] = state = new State(identity, opening: false);
            state.Observe(hwnd);
        }

        switch (kind)
        {
            case EVENT_SYSTEM_MOVESIZESTART:
                state.Moving = true;
                state.CheckAt = 0;
                state.EndOpening();
                state.DragStart = state.LastVisible;
                break;
            case EVENT_SYSTEM_MOVESIZEEND:
                state.Moving = false;
                state.EndOpening();
                state.EndDrag(hwnd);
                Check(hwnd, state);
                break;
            case EVENT_SYSTEM_MINIMIZESTART:
                state.Minimized();
                break;
            case EVENT_SYSTEM_MINIMIZEEND:
            case EVENT_OBJECT_UNCLOAKED:
                Check(hwnd, state);
                break;
            case EVENT_OBJECT_LOCATIONCHANGE:
                state.Observe(hwnd);
                if (state.Moving)
                    break;
                long now = Environment.TickCount64;
                if (state.Opening)
                    Schedule(state, Math.Max(now + 35, state.LastRequest + 80));
                else
                    Schedule(state, now + 150, debounce: true);
                break;
        }
    }

    private void Schedule(State state, long due, bool debounce = false)
    {
        if (debounce || state.CheckAt == 0 || due < state.CheckAt)
            state.CheckAt = due;
        timer.Start();
    }

    private void CheckPending(object? sender, EventArgs args)
    {
        long now = Environment.TickCount64;
        foreach (var (hwnd, state) in windows.ToArray())
        {
            if (state.CheckAt != 0 && state.CheckAt <= now)
                Check(hwnd, state);
        }
        if (!windows.Values.Any(state => state.CheckAt != 0))
            timer.Stop();
    }

    private void Check(nint hwnd, State state)
    {
        state.CheckAt = 0;
        if (IsIconic(hwnd))
        {
            state.Minimized();
            return;
        }
        if (state.Moving || !IsWindowVisible(hwnd) || IsCloaked(hwnd))
            return;

        state.Observe(hwnd);
        long now = Environment.TickCount64;
        if (state.FirstDisplay)
        {
            state.LimitUntil = now + OpeningMs;
            state.FirstDisplay = false;
            if (state.Key is { } key && state.LastVisible is { } opened)
            {
                state.Opened = opened;
                state.Saved = history.Find(key, opened, state.Dialog);
                state.Limit = state.Dialog ? null : history.Limit(key);
            }
        }

        // Windows places a snapped window itself, with its borders off-screen.
        if (IsSnapped(hwnd))
        {
            state.Settled = true;
            state.EndOpening();
            return;
        }

        // Catch late changes during startup, then stop fighting apps that
        // continually reset their own geometry.
        if (now - state.LastRequest > 2000)
            state.Requests = 0;
        if (state.Requests >= 4)
        {
            if (!state.Opening)
            {
                state.Restore = null;
                return;
            }
            // The app insists on its size, for example a minimum. Accept it and
            // only keep the window on one display.
            state.KeepSize = true;
        }

        // On another display a window keeps the size it had, as far as it fits.
        nint display = DisplayOf(hwnd);
        bool sameDisplay = state.Display == 0 || state.Display == display;
        if (!sameDisplay && !state.Resized)
        {
            state.Wanted ??= state.Stable;
            state.Restore = state.Wanted;
        }
        state.Display = display;
        bool returning = !state.Opening && state.Restore != null && !IsZoomed(hwnd);
        SavedWindow? size = state.Opening ? state.Saved : returning ? state.Restore : null;

        bool requested = Fit(hwnd, state.Opening || returning, size, state.Opening ? state.Limit : null,
            state.KeepSize, state.Dialog, out ShrunkWindow? shrunk);
        if (shrunk is { } fitted)
        {
            state.Wanted = fitted.Wanted;
            // An app that saves its own size will open at the smaller one.
            if (state.Key is { } shrunkKey)
                history.Remember(shrunkKey, fitted.Actual, fitted.Wanted);
        }
        if (!requested)
        {
            // Back at its former size, or changed by its app in the meantime.
            bool changed = sameDisplay && state.Stable is { } stable &&
                state.LastVisible is { } visible && !visible.SameSize(stable);
            if (shrunk == null && (returning || changed))
                state.Wanted = null;
            state.Restore = null;
            state.Stable = state.LastVisible;
        }
        state.Settled = !requested;
        if (requested)
        {
            state.LastRequest = now;
            state.Requests++;
            Schedule(state, now + 80);
        }
        else
        {
            state.Requests = 0;
        }

        if (now < state.LimitUntil)
        {
            Schedule(state, Math.Min(state.LimitUntil, now + 250));
        }
        else if (state.LimitUntil != 0 && (!requested || now >= state.LimitUntil + 400))
            state.EndOpening();

        if (!requested && !state.Opening)
            Remember(state);
    }

    // Keep only what the user chose. A window closed as its app opened it, or
    // resized by its app, says nothing about the size the user wants.
    private void Remember(State state)
    {
        if (state.Key is not { } key || state.LastVisible is not { } last)
            return;
        bool toggled = state.Initial is { } initial && initial.Maximized != last.Maximized;
        if (!state.Resized && !toggled)
            return;
        // Maximized on a smaller display: keep the size from before it shrank.
        if (state.Wanted is { } wanted)
            last = wanted with { Maximized = last.Maximized };

        history.Remember(key, state.Opened, last);
        state.Resized = false;
        state.Initial = last;
    }

    public void Dispose()
    {
        timer.Dispose();
        foreach (nint hook in hooks)
            UnhookWinEvent(hook);
        history.Flush();
        GC.KeepAlive(onEvent);
    }
}
