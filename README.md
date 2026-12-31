# WindowSFix

**Reopen windows at the size you left them, on one monitor.** WindowSFix remembers the size you give to each kind of resizable window, including dialogs. It works across mixed-DPI displays without changing Windows scaling. [Project website](https://tiadiff.github.io/WindowSFix/)

**[Download for Windows x64](https://github.com/tiadiff/WindowSFix/releases/latest/download/WindowSFix-win-x64.zip)** · **[Windows ARM64](https://github.com/tiadiff/WindowSFix/releases/latest/download/WindowSFix-win-arm64.zip)** · [Release notes and checksums](https://github.com/tiadiff/WindowSFix/releases/latest)

![Illustration: a window spanning two monitors at 175% and 100% scaling moves entirely onto the first monitor.](docs/assets/window-placement.png)

[![Windows builds and tests](https://github.com/tiadiff/WindowSFix/actions/workflows/ci.yml/badge.svg)](https://github.com/tiadiff/WindowSFix/actions/workflows/ci.yml) [![Latest release](https://img.shields.io/github/v/release/tiadiff/WindowSFix?color=11665b)](https://github.com/tiadiff/WindowSFix/releases/latest)

## Get started

1. Choose **x64** for most Intel and AMD PCs, or **ARM64** for Windows on Arm. Not sure? Check **Settings → System → About → System type**.
2. Extract the ZIP to a folder you want to keep. Run **WindowSFix.exe** as your regular user. The .NET runtime is included and there is no installer. Administrator access is needed only for [administrator apps](#administrator-apps).
3. Resize an app window or maximize it, then close and reopen it. WindowSFix runs in the notification area. Right-click its icon to see the current behavior or choose **Exit WindowSFix**.

<img src="docs/assets/tray-menu.png" width="462" alt="WindowSFix tray menu showing version 1.1.2, size memory, the first-use limit and Exit WindowSFix.">

**Optional startup:** Press **Win + R**, enter `shell:startup` and put a **shortcut** to the executable there. The download does not enable startup automatically. To remove it, exit the app, remove the shortcut if you created one, and delete the extracted folder.

## What changes, and what stays yours

| When | What WindowSFix does |
| --- | --- |
| You start WindowSFix | Leaves windows that fit on one display as they are, and observes them so that a size you choose later can be remembered. A window split between displays moves onto one. |
| An app opens | Chooses the display with the largest overlap **before** resizing, or the nearest display if the saved position is off-screen. |
| A main window opens and no size is saved | At 100% display scale, limits it to **1080 pixels wide and 1090 pixels high**. The limit grows with the scale, for example to 1890 × 1908 at 175%, and with the largest size you chose in the same app. Each axis is capped independently; smaller windows stay small. A window that opens maximized is restored first, unless you maximized a window of that app before. |
| A dialog, fixed-size window or full-screen game opens for the first time | Keeps the size its app chose. Only a resizable dialog that is larger than the display becomes smaller. |
| You resize, maximize or restore any window, including dialogs such as **Save as** | Records its normal outer dimensions and whether it is maximized. Windows you did not change do not affect what is saved. |
| You reopen it | Restores the size you chose for that kind of window, even above the first-use limit, or maximizes it again. A dialog keeps its center. A smaller monitor can limit the restored dimensions. The app still chooses its opening monitor. |
| You move or resize a window | Lets you drag across displays, then fits a straddling window to one display on release. If a smaller display makes a window shrink, it returns to its former size on a display with more room. The opening size cap does not permanently restrict manual resizing. |
| You snap a window to part of the display | Leaves it where Windows placed it and does not save that size. |
| You press **Print Screen** or **Win + Shift + S** | Leaves Windows Snipping Tool and its full-display selection overlays alone. |
| You open **Start**, **Search** or another Windows panel | Leaves it alone, because Windows sizes these panels itself. File Explorer folder windows are handled like any other app window. |
| An earlier version left Start or Search clipped | Repairs them when it starts by restarting only their two Windows processes. If they still do not work after 30 seconds, it asks whether to restart Windows Explorer. Explorer restarts only if you choose **Yes**. |

Sizes are stored **at 100% scale** and adapted to the display, so a window shows the same content on every monitor. Many apps use one window class for everything. WindowSFix tells their windows apart by the size at which the app opens them, and recognizes dialogs by their title. Closing a small prompt therefore does not shrink the main window. If an app restores its own size, WindowSFix leaves it alone. Size memory is not per document. WindowSFix cannot recover sizes from before it started observing a window.

The portable app stores preferences in `WindowSFix.state.json` beside the executable. Keep it in a writable folder; otherwise the history lasts only for the session. To reset the history, exit WindowSFix, remove that preferences file, and restart it.

## Compatibility and privacy

- Windows desktop, tested on Windows 11 x64. The ARM64 build targets Windows on Arm. [Validation details](VALIDATION.md) distinguish physical tests from automated builds.
- Window notifications are asynchronous. A window may appear briefly in its original position. Apps with their own placement rules may resist correction. WindowSFix does not keep forcing a size indefinitely.
- The local history contains a hash of the process name and window class (for dialogs, also of the title), the size at which the app opens each kind of window, the size you chose and a maximized flag. Names and titles are not stored as text. No paths or screen contents are saved. The app does not record keystrokes or send telemetry.

### Administrator apps

Windows does not let a regular program move the windows of apps that run as administrator. To include them, run WindowSFix as administrator too. To start it that way when you sign in, create a task in **Task Scheduler** that runs `WindowSFix.exe` at log on with **Run with highest privileges**, and use it instead of the startup shortcut.

Keep the program in a folder that only administrators can change, such as a subfolder of `C:\Program Files`. Otherwise another program could replace it and gain the same rights.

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
