using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using static WindowSFix.Win32;

namespace WindowSFix;

// Brings back Start and Search if an earlier version clipped them. Restarting
// their hosts is normally enough. Explorer restarts only if the user agrees.
internal sealed class PanelRepair : IDisposable
{
    // Windows normally starts both hosts again within a few seconds.
    private const int CheckMs = 5000, MaxChecks = 6;
    private const int WS_EX_TOPMOST = 0x8;

    private readonly System.Windows.Forms.Timer timer = new() { Interval = CheckMs };
    private int checks;

    public PanelRepair()
    {
        timer.Tick += Check;
        if (RestartClippedHosts())
            timer.Start();
    }

    private void Check(object? sender, EventArgs args)
    {
        bool repaired = PanelsWork();
        if (!repaired && ++checks < MaxChecks)
            return;

        timer.Stop();
        if (!repaired)
            AskToRestartExplorer();
    }

    private static bool RestartClippedHosts()
    {
        bool found = false;
        foreach (var (owner, clipped) in FindCoreWindows())
        {
            if (!clipped)
                continue;
            try
            {
                using var host = Process.GetProcessById(owner);
                if (!WindowPolicy.CanRestartPanel(host.ProcessName))
                    continue;
                found = true;
                host.Kill();
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // The host may have exited already, or access may be denied.
            }
        }
        return found;
    }

    // Start must be back, and neither panel may still be clipped.
    private static bool PanelsWork()
    {
        bool startIsBack = false;
        foreach (var (owner, clipped) in FindCoreWindows())
        {
            try
            {
                using var host = Process.GetProcessById(owner);
                if (!WindowPolicy.CanRestartPanel(host.ProcessName))
                    continue;
                if (clipped)
                    return false;
                startIsBack |= host.ProcessName.Equals("StartMenuExperienceHost", StringComparison.OrdinalIgnoreCase);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException)
            {
                // The host exited after its window was found.
            }
        }
        return startIsBack;
    }

    private static void AskToRestartExplorer()
    {
        // Use another thread so window handling continues until the answer.
        var question = new Thread(() =>
        {
            // Windows ignores Form.TopMost from a background process. A hidden
            // owner created as topmost keeps the question above other windows.
            var owner = new NativeWindow();
            owner.CreateHandle(new CreateParams { ExStyle = WS_EX_TOPMOST });
            var answer = MessageBox.Show(owner,
                "Start or Search is still not displayed correctly.\n\n" +
                "Restart Windows Explorer now? The taskbar will disappear for a few seconds " +
                "and open folder windows will close.",
                "WindowSFix", MessageBoxButtons.YesNo, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            owner.DestroyHandle();
            if (answer == DialogResult.Yes)
                RestartExplorer();
        })
        {
            IsBackground = true
        };
        question.SetApartmentState(ApartmentState.STA);
        question.Start();
    }

    private static void RestartExplorer()
    {
        int pid = ExplorerProcessId();
        if (pid != 0)
        {
            try
            {
                using var shell = Process.GetProcessById(pid);
                shell.Kill();
                shell.WaitForExit(5000);
            }
            catch (Exception error) when (error is ArgumentException or InvalidOperationException or Win32Exception)
            {
                // Explorer may have exited already.
            }
        }

        // Windows usually starts the shell again by itself.
        for (int i = 0; i < 20 && ExplorerProcessId() == 0; i++)
            Thread.Sleep(500);
        if (ExplorerProcessId() == 0)
        {
            string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
            using var started = Process.Start(Path.Combine(windows, "explorer.exe"));
        }
    }

    public void Dispose() => timer.Dispose();
}
