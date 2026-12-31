# How WindowSFix is tested

## Automated checks

Run `dotnet run --project tests/PlacementTests.csproj -c Release` with the .NET 10 SDK. The tests reuse the production geometry and overlay policies. They need neither a desktop session nor a global event hook.

- 15 explicit geometry cases cover each axis at the limit and one pixel above, portrait monitors, negative coordinates, a smaller work area, a taskbar, an off-screen location, invalid sizes and manual resizing.
- 5,000 deterministic inputs across five display layouts check containment, the independent width and height caps and stability after a second fit.
- 12 capture-policy checks cover the Windows 11 clip overlay styles, capture host names, case differences and ordinary windows that should not match.
- 20 shell-panel checks cover Start, Search and other Windows panels, File Explorer and ordinary windows that must stay managed, and telling a clipped panel from an intact one.
- 6 split-window checks cover which windows may move when WindowSFix starts.
- Size-memory checks cover larger and smaller saved windows, fitting a saved size on a different monitor, stable application identity, dialog exclusions, file reload and recovery from a truncated preferences file.

The [Windows workflow](https://github.com/tiadiff/WindowSFix/actions/workflows/ci.yml) runs these checks and builds the standalone x64 and ARM64 packages. It does not sign releases or automate a user's desktop.

## Size memory in 1.1.0

On Windows 11 x64, a resizable test window was first capped at 1080 × 1090, manually resized to 1840 × 1320, closed and reopened. It retained the larger dimensions both in the same session and after restarting the watcher and the test process. A smaller 905 × 740 window was also restored.

Eight consecutive maximized reopens were checked against the DWM visible frame and monitor work area, not just the maximized flag. Further checks covered Restore Down, closing while minimized, closing a window that predated the watcher, two windows of the same type, hide/show, the portrait displays, and clamping to a narrower display. These checks used isolated preferences, not a user's application data.

## Windows panels, split windows and administrator apps in 1.1.0

These checks ran on Windows 11 26H2 x64 with the three displays listed below.

- **Start and Search:** an earlier build shrank Start from 3840 × 2476 to 1080 × 1090 as soon as it opened, and Search from 1502 × 1558. With the corrected build both kept their size, including after an Explorer restart.
- **Repair:** starting the corrected build with both panels clipped restored them in about 4 seconds without restarting Explorer.
- **Question before an Explorer restart:** in a simulated failure, the question appeared after about 30 seconds, above other windows. New windows were still capped while it was open. Explorer kept running until **Yes** was chosen and was left alone after **No**. After **Yes**, the taskbar, tray icon, Start and Search returned.
- **Split windows:** a window already split between two displays moved onto one when WindowSFix started. A window with only its invisible border past the display edge and a 1600 × 1400 window did not move.
- **Administrator apps:** running as administrator, WindowSFix moved the split window of an elevated app, both at startup and while running.

These checks cover one PC, not every Windows panel. Windows 10 and ARM64 were not tested.

## Initial placement validation for 1.0.0

The signed x64 package was exercised with real Win32 test windows on a Windows 11 system. These were controlled test windows, not 65 different applications.

| Display | Physical bounds (left, top; width × height) | Scale |
| --- | --- | --- |
| Left portrait | −1080, 449; 1080 × 1920 | 100% |
| Primary | 0, 0; 3840 × 2560 | 175% |
| Right portrait | 3840, 449; 1080 × 1920 | 100% |

All **65** test windows fit the opening limit and one display after settling. Checks used both the outer window rectangle and the visible DWM frame. Cases included both seams, exact ties, a missing display, a maximized start, minimize/restore, delayed resizing, DPI transitions, dialogs and borderless windows. A later resize above the opening cap was also checked. This does not establish a guarantee before first paint or for every third-party application.

### Print Screen regression

Windows Snipping Tool creates selection surfaces that intentionally cover entire displays. On the test system they used the `XamlWindow` class and included a caption style, even though they were overlays. Treating them as regular windows could shrink the selected desktop image. WindowSFix checks both host identity and tool-window styles before making a placement request, including on delayed retries.

The native selection UI was launched with and without WindowSFix. All **28** samples with the corrected watcher active retained the three original display rectangles through the startup interval. The selection was cancelled without taking a screenshot. This checks the overlay geometry, not the physical key binding or the pixels of a completed capture.

### Repeat on your setup

1. Start with two displays at different scaling factors. Note each monitor's position and work area.
2. Open a resizable app with no saved size near the seam. Check that it fits one work area without exceeding 1080 × 1090 physical pixels.
3. Resize manually above the first-use cap, close, and reopen. Check that the larger size returns. Repeat while maximized, then restore down to check the normal size. Drag partway across the seam and release; the window should now be on one display.
4. Press **Print Screen** (if mapped to Snipping Tool) or **Win + Shift + S**. Check that every monitor is covered at its own scale. Press **Esc** to cancel, or select a small non-sensitive region to verify the resulting capture yourself.
5. Open **Start** and **Search**. Check that both open next to the taskbar at their usual size.
6. Exit WindowSFix from the tray and repeat the affected step for comparison.

Physical multi-monitor testing of the ARM64 build has not been performed.
