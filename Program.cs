using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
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
        using var instance = new Mutex(false, @"Local\WindowSFix", out bool first);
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

        using var stream = typeof(Program).Assembly.GetManifestResourceStream("WindowSFix.ico")!;
        using var trayIcon = new Icon(stream, SystemInformation.SmallIconSize);
        using var glyph = trayIcon.ToBitmap();
        using var titleFont = new Font(SystemFonts.MenuFont!, FontStyle.Bold);
        using var menu = CreateTrayMenu(titleFont, glyph);
        using var icon = new NotifyIcon
        {
            Icon = trayIcon,
            Text = $"WindowSFix – {WindowPlacement.MaxWidth} × {WindowPlacement.MaxHeight} px on open",
            ContextMenuStrip = menu,
            Visible = true
        };
        Application.Run();
        return 0;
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
        menu.Items.Add(new ToolStripLabel(
            $"Opening limit: {WindowPlacement.MaxWidth} × {WindowPlacement.MaxHeight} px")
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

    private sealed class State
    {
        public bool FirstDisplay = true;
        public bool Moving;
        public long LimitUntil;
        public long CheckAt;
        public long LastRequest;
        public int Requests;

        public bool Opening => FirstDisplay || LimitUntil != 0;

        public void Minimized()
        {
            // A window started minimized opens on its first restore.
            FirstDisplay = Opening;
            LimitUntil = 0;
            CheckAt = 0;
            Requests = 0;
            Moving = false;
        }
    }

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

        if (kind is EVENT_OBJECT_HIDE or EVENT_OBJECT_DESTROY)
        {
            windows.Remove(hwnd);
            return;
        }

        if (kind is EVENT_OBJECT_CREATE or EVENT_OBJECT_SHOW)
        {
            if (windows.TryGetValue(hwnd, out var tracked))
            {
                if (tracked.FirstDisplay)
                    Check(hwnd, tracked);
                return;
            }
            if (!IsAppWindow(hwnd))
                return;

            // Fit a window before SHOW when possible, without making it visible.
            if (kind == EVENT_OBJECT_CREATE && !IsWindowVisible(hwnd))
            {
                if (!IsIconic(hwnd) && !IsZoomed(hwnd) && !IsCloaked(hwnd))
                    Fit(hwnd, opening: true);
                return;
            }

            var opening = new State();
            windows[hwnd] = opening;
            Check(hwnd, opening);
            return;
        }

        if (!windows.TryGetValue(hwnd, out State? state))
        {
            // Don't scan the desktop on startup. Only handle existing windows
            // after a move or resize, without applying the opening size cap.
            if (kind is not (EVENT_SYSTEM_MOVESIZESTART or EVENT_SYSTEM_MOVESIZEEND) ||
                !IsAppWindow(hwnd))
                return;
            windows[hwnd] = state = new State { FirstDisplay = false };
        }

        switch (kind)
        {
            case EVENT_SYSTEM_MOVESIZESTART:
                state.Moving = true;
                state.CheckAt = 0;
                state.FirstDisplay = false;
                state.LimitUntil = 0;
                break;
            case EVENT_SYSTEM_MOVESIZEEND:
                state.Moving = false;
                state.Requests = 0;
                Check(hwnd, state);
                break;
            case EVENT_SYSTEM_MINIMIZESTART:
                state.Minimized();
                break;
            case EVENT_SYSTEM_MINIMIZEEND:
            case EVENT_OBJECT_UNCLOAKED:
                Check(hwnd, state);
                break;
            case EVENT_OBJECT_LOCATIONCHANGE when !state.Moving:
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

        long now = Environment.TickCount64;
        if (state.FirstDisplay)
        {
            state.LimitUntil = now + OpeningMs;
            state.FirstDisplay = false;
        }

        // Catch late changes during startup, then stop fighting apps that
        // continually reset their own geometry.
        if (now - state.LastRequest > 2000)
            state.Requests = 0;
        if (!state.Opening && state.Requests >= 4)
            return;

        bool requested = Fit(hwnd, state.Opening);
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
        else if (!requested || now >= state.LimitUntil + 400)
            state.LimitUntil = 0;
    }

    public void Dispose()
    {
        timer.Dispose();
        foreach (nint hook in hooks)
            UnhookWinEvent(hook);
        GC.KeepAlive(onEvent);
    }
}
