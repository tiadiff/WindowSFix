# WindowSFix

**Stop apps opening across two monitors.** WindowSFix is a Windows tray utility for mixed-DPI setups, such as a high-resolution laptop at 175% next to a portrait display at 100%. It fits new windows to one screen without changing your display settings. [Project website](https://tiadiff.github.io/WindowSFix/)

**[Download for Windows x64](https://github.com/tiadiff/WindowSFix/releases/latest/download/WindowSFix-win-x64.zip)** · **[Windows ARM64](https://github.com/tiadiff/WindowSFix/releases/latest/download/WindowSFix-win-arm64.zip)** · [Release notes and checksums](https://github.com/tiadiff/WindowSFix/releases/latest)

![Illustration: a window spanning two monitors at 175% and 100% scaling moves entirely onto the first monitor.](docs/assets/window-placement.png)

[![Windows builds and tests](https://github.com/tiadiff/WindowSFix/actions/workflows/ci.yml/badge.svg)](https://github.com/tiadiff/WindowSFix/actions/workflows/ci.yml) [![Latest release](https://img.shields.io/github/v/release/tiadiff/WindowSFix?color=11665b)](https://github.com/tiadiff/WindowSFix/releases/latest)

## Get started

1. Choose **x64** for most Intel and AMD PCs, or **ARM64** for Windows on Arm. Not sure? Check **Settings → System → About → System type**.
2. Extract the ZIP to a folder you want to keep. Run **WindowSFix.exe** as your regular user. The .NET runtime is included. No installer or administrator access is needed.
3. Open an app. WindowSFix works from the notification area, not a main window. Right-click its icon to see the opening limit or choose **Exit WindowSFix**.

<img src="docs/assets/tray-menu.png" width="353" alt="WindowSFix tray menu showing version 1.0.0, the 1080 by 1090 pixel opening limit and Exit WindowSFix.">

**Optional startup:** Press **Win + R**, enter `shell:startup` and put a **shortcut** to the executable there. The download does not enable startup automatically. To remove it, exit the app, remove the shortcut if you created one, and delete the extracted folder.

## What changes, and what stays yours

| When | What WindowSFix does |
| --- | --- |
| You start WindowSFix | Leaves your existing desktop layout alone. Only one instance runs per session. |
| An app opens | Chooses the display with the largest overlap **before** resizing, or the nearest display if the saved position is off-screen. |
| The window is too big | Limits its **outer** bounds to **1080 pixels wide and 1090 pixels high**. Each axis is capped independently. Smaller windows stay small. The available work area can reduce the limit further. |
| An app starts maximized | Restores it to a normal window before fitting it. You can maximize it again after startup. |
| You move or resize a window | Lets you drag across displays, then fits a straddling window to one display on release. The opening size cap does not permanently restrict manual resizing. |
| You press **Print Screen** or **Win + Shift + S** | Leaves Windows Snipping Tool and its full-display selection overlays alone. |

The limit is fixed and measured in **physical pixels**, not scaled desktop units. This is a placement tool, not a change to Windows scaling or a fix for rendering bugs inside an app.

## Compatibility and privacy

- Windows desktop, tested on Windows 11 x64. The ARM64 build targets Windows on Arm. [Validation details](VALIDATION.md) distinguish physical tests from automated builds.
- Window notifications are asynchronous. A window may appear briefly in its original position. Apps with their own placement rules, elevated windows and protected system surfaces may resist correction. WindowSFix does not keep forcing a size indefinitely.
- The app listens for window events and reads geometry, styles, class and owner process names. It does not capture screen pixels, record keystrokes, save window titles or send telemetry.

### Verify a download

Release executables have a timestamped **self-signed** Authenticode signature under `tiadiff`. This is not a publicly trusted publisher certificate. Windows may display an unknown publisher or trust warning. You do not need to install a certificate or change Windows security settings.

Compare the ZIP's SHA-256 with the matching line in [SHA256SUMS.txt](https://github.com/tiadiff/WindowSFix/releases/latest/download/SHA256SUMS.txt). For example, in PowerShell from the download folder:

```powershell
Get-FileHash .\WindowSFix-win-x64.zip -Algorithm SHA256
```

If the hash differs, do not run the file. If you prefer, review the source and build it locally.

## Build and test

Use the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) on Windows. No third-party NuGet libraries are needed.

```powershell
dotnet run --project tests/PlacementTests.csproj -c Release
dotnet publish WindowSFix.csproj -c Release -r win-x64 --self-contained true -o artifacts
```

Use `win-arm64` instead for Arm. Local builds are unsigned. The placement and overlay tests do not move real windows. For the event-driven behavior and mixed-DPI test procedure, see [Validation](VALIDATION.md).

Found a layout that behaves differently? [Report a window placement issue](https://github.com/tiadiff/WindowSFix/issues/new?template=window-placement.yml) with your display arrangement, scaling and the affected app. A simple diagram is enough; please keep personal information out of screenshots.

Created by [tiadiff](https://github.com/tiadiff) · Copyright © 2026 tiadiff. The bundled .NET runtime has separate license and third-party notices in each download.
