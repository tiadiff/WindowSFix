using System;
using System.Drawing;
using System.IO;
using WindowSFix;

// Test the same placement policy used by the Win32 event handler, without
// subscribing to real desktop events on a developer machine or in CI.
var primary = new Rectangle(0, 0, 3840, 2560);
var desktop = new Rectangle(0, 0, 3840, 2476);
var left = new Rectangle(-1080, 449, 1080, 1920);
var right = new Rectangle(3840, 449, 1080, 1920);
var above = new Rectangle(-220, -1080, 1920, 1080);
var small = new Rectangle(-900, -640, 900, 640);
int cases = 0;

void Check(string test, Rectangle input, Rectangle expected, Rectangle screen, Rectangle work,
    bool opening = true)
{
    var result = WindowPlacement.Calculate(input, screen, work, opening);
    if (result != expected)
        throw new Exception($"{test}: expected {expected}, got {result}.");
    cases++;
}

Check("Exact limit", new(50, 60, 1080, 1090), new(50, 60, 1080, 1090), primary, desktop);
Check("Width only", new(50, 60, 1081, 600), new(50, 60, 1080, 600), primary, desktop);
Check("Height only", new(50, 60, 600, 1091), new(50, 60, 600, 1090), primary, desktop);
Check("Small dialog", new(90, 80, 320, 210), new(90, 80, 320, 210), primary, desktop);
Check("Left edge", new(-820, 600, 970, 900), new(-970, 600, 970, 900), left, left);
Check("Right edge", new(3470, 760, 900, 920), new(3840, 760, 900, 920), right, right);
Check("Primary side of seam", new(3230, 700, 970, 900), new(2870, 700, 970, 900), primary, desktop);
Check("Missing monitor", new(-2600, 0, 2600, 2100), new(-1080, 449, 1080, 1090), left, left);
Check("Bottom taskbar", new(3020, 2210, 1800, 1200), new(2760, 1386, 1080, 1090), primary, desktop);
Check("Negative Y", new(0, -990, 500, 1400), new(0, -1080, 500, 1080), above, above);
Check("Smaller work area", new(-880, -590, 1750, 1510), new(-860, -640, 860, 640),
    small, new(-860, -640, 860, 640));
Check("Manual resize", new(200, 450, 1660, 1370), new(200, 450, 1660, 1370), primary, desktop, false);
Check("Drag ended", new(3100, 650, 1380, 1200), new(2460, 650, 1380, 1200), primary, desktop, false);
Check("No work area yet", new(120, 70, 1300, 400), new(120, 70, 1300, 400), primary, Rectangle.Empty);
Check("Empty window", new(300, 400, 0, 0), new(300, 400, 0, 0), primary, desktop);

var random = new Random(173);
foreach (var work in new[] { desktop, left, right, above, small })
{
    for (int i = 0; i < 1000; i++)
    {
        var input = new Rectangle(random.Next(-4500, 6000), random.Next(-3000, 3600),
            random.Next(1, 5000), random.Next(1, 3600));
        var result = WindowPlacement.Calculate(input, work, work, true);
        if (!work.Contains(result) || result.Width != Math.Min(input.Width, Math.Min(work.Width, 1080)) ||
            result.Height != Math.Min(input.Height, Math.Min(work.Height, 1090)) ||
            WindowPlacement.Calculate(result, work, work, true) != result)
            throw new Exception($"Invalid fit: {input} on {work} became {result}.");
        cases++;
    }
}
Console.WriteLine($"All {cases} placement cases passed.");

// Print Screen / Win+Shift+S: actual XamlWindow style pair observed on all
// three displays (175%, 100%, 100%). WS_CAPTION alone is not a real frame.
if (!WindowPolicy.IsOverlay(0x14C00000, 0x00200188) ||
    !WindowPolicy.IsOverlay(0x80000000, 0x00000088) ||
    WindowPolicy.IsOverlay(0x14CF0000, 0x00200188) ||
    WindowPolicy.IsOverlay(0x14C00000, 0x00200100))
    throw new Exception("Capture overlay or normal window misclassified.");

foreach (var host in new[] { "SnippingTool", "SNIPPINGTOOL", "ScreenClippingHost", "ScreenSketch", "ScreenSnipping", "SnipAndSketch" })
{
    if (!WindowPolicy.IsCaptureHost(host))
        throw new Exception($"Capture host not excluded: {host}.");
}
if (WindowPolicy.IsCaptureHost("SnippingToolbox") || WindowPolicy.IsCaptureHost("notepad"))
    throw new Exception("Do not exclude normal applications by partial name.");
Console.WriteLine("All 12 capture policy cases passed.");

// Windows 11 26H2: Start fills the work area and Search opened at 1502 × 1558.
// Both were shrunk to the first-use limit, which moved or hid their content.
const string core = WindowPolicy.CoreWindowClass;
const uint panelStyle = 0x94000000, appStyle = 0x14CF0000;
string windowsFolder = Environment.GetFolderPath(Environment.SpecialFolder.Windows);
string panelImage = Path.Combine(windowsFolder, "SystemApps", "NewPanel_cw5n1h2txyewy", "NewPanelHost.exe");
string lookalikeImage = Path.Combine(windowsFolder, "SystemAppsTools", "Editor.exe");
foreach (var (process, image, windowClass, style) in new (string, string?, string, uint)[]
{
    ("StartMenuExperienceHost", null, core, panelStyle),
    ("SearchHost", null, core, panelStyle),
    ("NewPanelHost", panelImage, "XamlWindow", panelStyle),
    ("NewPanelHost", panelImage.ToUpperInvariant(), "XamlWindow", appStyle),
    ("SHELLHOST", null, "ControlCenterWindow", panelStyle),
    ("explorer", null, "XamlExplorerHostIslandWindow", panelStyle),
    ("explorer", null, "ApplicationFrameWindow", 0x940B0000)
})
{
    if (!WindowPolicy.IsShellSurface(process, image, windowClass, style))
        throw new Exception($"Shell surface not excluded: {process}, {windowClass}.");
}
if (WindowPolicy.IsShellSurface("explorer", null, "CabinetWClass", appStyle) ||
    WindowPolicy.IsShellSurface("ApplicationFrameHost", null, "ApplicationFrameWindow", appStyle) ||
    WindowPolicy.IsShellSurface("Editor", lookalikeImage, "AppWindow", panelStyle) ||
    WindowPolicy.IsShellSurface("ShellHostTool", null, "AppWindow", panelStyle))
    throw new Exception("File Explorer and ordinary applications must stay managed.");

var start = new Rectangle(0, 0, 3840, 2476);
var clipped = WindowPlacement.Calculate(start, primary, desktop, true);
if (!WindowPlacement.IsFirstUseLimit(clipped, desktop) ||
    !WindowPlacement.IsFirstUseLimit(new(0, 0, 1080, 1032), new(0, 0, 1920, 1032)) ||
    WindowPlacement.IsFirstUseLimit(start, desktop) ||
    WindowPlacement.IsFirstUseLimit(new(0, 918, 1502, 1558), desktop) ||
    WindowPlacement.IsFirstUseLimit(new(0, 0, 1024, 720), new(0, 0, 1024, 720)))
    throw new Exception("A clipped Start or Search window must be told apart from an intact one.");

if (!WindowPolicy.CanRestartPanel("StartMenuExperienceHost") || !WindowPolicy.CanRestartPanel("searchhost") ||
    WindowPolicy.CanRestartPanel("TextInputHost") || WindowPolicy.CanRestartPanel("explorer"))
    throw new Exception("Only the Start and Search hosts may be restarted.");
Console.WriteLine("All 20 shell panel cases passed.");

// A window left between two displays before WindowSFix started, and the place
// it moves to. Windows on one display, or only partly off-screen, stay put.
Rectangle[] displays = [primary, left, right];
var split = new Rectangle(-200, 1212, 336, 455);
if (!WindowPlacement.SpansDisplays(split, displays) ||
    !WindowPlacement.SpansDisplays(new(3700, 600, 900, 700), displays) ||
    WindowPlacement.SpansDisplays(WindowPlacement.Calculate(split, left, left, false), displays) ||
    WindowPlacement.SpansDisplays(new(-670, 1212, 336, 455), displays) ||
    WindowPlacement.SpansDisplays(new(-5, 600, 900, 700), displays) ||
    WindowPlacement.SpansDisplays(new(3000, 2300, 700, 600), displays))
    throw new Exception("Only a window split between displays may move when WindowSFix starts.");
Console.WriteLine("All 6 split window cases passed.");

var large = new SavedWindow(1840, 1320, false);
var compact = new SavedWindow(670, 540, false);
var zoomed = new SavedWindow(1520, 1300, true);

void CheckRestore(Rectangle input, Rectangle expected, Rectangle monitor, Rectangle area, SavedWindow saved)
{
    var actual = WindowPlacement.Calculate(input, monitor, area, true, saved);
    if (actual != expected || !area.Contains(actual))
        throw new Exception($"Cannot restore {saved}: expected {expected}, got {actual}.");
}

CheckRestore(new(230, 500, 830, 620), new(230, 500, 1840, 1320), primary, desktop, large);
CheckRestore(new(450, 510, 2400, 1550), new(450, 510, 670, 540), primary, desktop, compact);
CheckRestore(new(3500, 1900, 730, 520), new(2000, 1156, 1840, 1320), primary, desktop, large);
CheckRestore(new(-815, 825, 750, 960), new(-1080, 825, 1080, 1320), left, left, large);
CheckRestore(new(4020, 1590, 920, 900), new(3840, 1069, 1080, 1300), right, right, zoomed);
CheckRestore(new(100, 100, 1760, 1640), new(100, 100, 1080, 1090), primary, desktop, new(0, 800, false));
var manual = new Rectangle(350, 210, 2050, 1420);
if (WindowPlacement.Calculate(manual, primary, desktop, false, compact) != manual)
    throw new Exception("A saved size must not override a later manual resize.");

if (!WindowPolicy.CanRemember(0x14CF0000, 0x100, false, "AppWindow") ||
    WindowPolicy.CanRemember(0x14CF0000, 0x100, true, "ChildDialog") ||
    WindowPolicy.CanRemember(0x14CF0000, 0x100, false, "#32770") ||
    WindowPolicy.CanRemember(0x14CF0000, 0x08000000, false, "NoActivate") ||
    WindowPolicy.CanRemember(0x14CF0000, 0x80, false, "Palette") ||
    WindowPolicy.CanRemember(0x14C00000, 0, false, "FixedSize"))
    throw new Exception("Dialogs and fixed-size or tool windows must not share a main-window preference.");

string key = WindowHistory.Key("Example", "WindowsForms10.Window.8.app.0.1234_r1_ad1");
string nextSession = WindowHistory.Key("EXAMPLE", "WindowsForms10.Window.8.app.0.abcd_r8_ad1");
if (key != nextSession || key == WindowHistory.Key("Other", "WindowsForms10.Window.8.app.0.abcd") ||
    key == WindowHistory.Key("Example", "OtherClass") ||
    WindowHistory.Key("WpfApp", "HwndWrapper[app;;123]") != WindowHistory.Key("WpfApp", "HwndWrapper[app;;abc]"))
    throw new Exception("Window identity must be stable across sessions and specific to each application.");

string path = Path.Combine(AppContext.BaseDirectory, $"test-history-{Guid.NewGuid():N}.json");
try
{
    var history = new WindowHistory(path);
    if (history.Find(key) != null)
        throw new Exception("A first launch must not have a remembered size.");
    history.Remember(key, large);
    history.Remember(key, new SavedWindow(0, 0, false));
    if (new WindowHistory(path).Find(nextSession) != large)
        throw new Exception("A saved size was lost or overwritten by an invalid size.");
    string other = WindowHistory.Key("Example", "AnotherWindow");
    history.Remember(other, compact);
    history.Remember(key, zoomed);
    var reloaded = new WindowHistory(path);
    if (reloaded.Find(key) != zoomed || reloaded.Find(other) != compact ||
        File.ReadAllText(path).Contains("Example") || File.Exists(path + ".tmp"))
        throw new Exception("Saved records did not survive relaunch or included application names.");
    File.WriteAllText(path, "{truncated");
    var recovered = new WindowHistory(path);
    if (recovered.Find(key) != null)
        throw new Exception("Invalid history must be ignored.");
    recovered.Remember(key, large);
    if (new WindowHistory(path).Find(key) != large)
        throw new Exception("Could not write valid preferences after an interrupted file.");
}
finally
{
    File.Delete(path);
    File.Delete(path + ".tmp");
}
Console.WriteLine("Size restoration, application identity, persistence and recovery checks passed.");
