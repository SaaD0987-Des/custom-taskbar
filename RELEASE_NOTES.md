# Custom Taskbar v0.1.0

First release. This is the first public build of Custom Taskbar — a native
C# / WPF (.NET 8) Windows taskbar replacement with a liquid-glass design.
No WebView2, no Electron, and no .NET runtime to install: the download is a
self-contained single-file build.

## What's in this build

- Two shapes, switchable live from the right-click menu or Settings:
  floating full width (default) and centered pill (weather left, apps
  centered, clock/tray right).
- Five backgrounds: Liquid Glass (default), Frosted Glass, Solid Black,
  Midnight, and Aurora Glass.
- Glass right-click menu with shape/background sub-menus, Widgets, Taskbar
  settings, Task Manager, auto-hide toggle, and Close taskbar.
- Your real Windows pinned apps are imported on first run; running apps
  merge into their pinned slot. Right-click a tile to pin/unpin or close.
- Real clock, battery, volume, and Wi-Fi status; Start, Search, quick
  settings, and calendar open the real Windows panels.
- Settings window with live apply: size, spacing, radius, opacity, blur,
  position, multi-monitor mode, optional weather (Open-Meteo), pinned-app
  manager, start-with-Windows, and update checks against GitHub Releases.
- Auto-hide and multi-monitor support.
- Per-user installer — no administrator rights needed. Uninstalling restores
  the Windows taskbar automatically.

## Install

Download **CustomTaskbar-Setup-0.1.0.exe** below and run it.

The installer is not code-signed, so Windows SmartScreen may warn on first
run ("Windows protected your PC"). If you downloaded it from this release,
choose **More info → Run anyway**.

## Restore the Windows taskbar

Right-click the bar → **Close taskbar**. If needed, you can also run:

```bat
"%LOCALAPPDATA%\Programs\CustomTaskbar\CustomTaskbar.exe" --restore-taskbar
```

## Known limitations

- This is a first build (0.1.0): expect rough edges, and please report
  anything that breaks. Settings and logs are in `%APPDATA%\CustomTaskbar`
  (`settings.json`, `logs\app.log`) if you need them for a bug report.
- Windows 10/11 x64 only.
