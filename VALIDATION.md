# How WindowSFix is tested

## Automated checks

Run `dotnet run --project tests/PlacementTests.csproj -c Release` with the .NET 10 SDK. The tests reuse the production geometry and overlay policies. They need neither a desktop session nor a global event hook.

- 15 explicit geometry cases cover each axis at the limit and one pixel above, portrait monitors, negative coordinates, a smaller work area, a taskbar, an off-screen location, invalid sizes and manual resizing.
- 5,000 deterministic inputs across five display layouts check containment, the independent width and height caps and stability after a second fit.
- 12 capture-policy checks cover the Windows 11 clip overlay styles, capture host names, case differences and ordinary windows that should not match.

The [Windows workflow](https://github.com/tiadiff/WindowSFix/actions/workflows/ci.yml) runs these checks and builds the standalone x64 and ARM64 packages. It does not sign releases or automate a user's desktop.

## Interactive validation for 1.0.0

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
2. Open a resizable app near the seam. After startup, check that it fits one work area without exceeding 1080 × 1090 physical pixels. Move it to the opposite side and repeat.
3. Resize manually within the larger monitor. Confirm you can exceed the opening cap. Drag partway across the seam and release; the window should now be on one display.
4. Press **Print Screen** (if mapped to Snipping Tool) or **Win + Shift + S**. Check that every monitor is covered at its own scale. Press **Esc** to cancel, or select a small non-sensitive region to verify the resulting capture yourself.
5. Exit WindowSFix from the tray and repeat the affected step for comparison.

Physical multi-monitor testing of the ARM64 build has not been performed.
