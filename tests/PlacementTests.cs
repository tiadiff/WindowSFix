using System;
using System.Drawing;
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
