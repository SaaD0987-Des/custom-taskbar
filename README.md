# Custom Taskbar

A native Windows taskbar replacement with a liquid-glass design. It hides the
Windows taskbar and puts a floating glass bar in its place — your real pinned
and running apps, Start and Search, clock, tray status, and a glass
right-click menu, in one of two shapes and five background styles.

Built with C# and WPF on .NET 8. No WebView2, no Electron, no web view of any
kind — the bar is drawn natively.

**Design:** [Custom Taskbar — Atlas Win 11 on Figma](https://www.figma.com/design/vfYdgyZXSOcFFtxTMwierS)

## Features

- **Two shapes, switchable live**
  - *Floating full width* (default) — one glass bar spanning the screen width,
    floating above the bottom edge.
  - *Centered pill* — three floating pieces: weather on the left, your apps
    in a centered pill, clock and tray status on the right.
- **Five backgrounds**
  - *Liquid Glass* (default) — dark smoked glass with a beveled, light-catching rim.
  - *Frosted Glass* — bright frosted glass with strong backdrop blur.
  - *Solid Black* — near-opaque black, no transparency.
  - *Midnight* — deep navy gradient with a blue glow rim.
  - *Aurora Glass* — clear frosted glass that takes its color from your wallpaper.
- **Glass right-click menu** — shape and background sub-menus (with a check on
  the current choice), Widgets, Taskbar settings, Task Manager, an auto-hide
  toggle, and Close taskbar.
- **Real pinned and running apps** — on first run your existing Windows pinned
  apps are carried over. Running apps merge into their pinned slot; unpinned
  running apps appear after them. Click to launch or focus, right-click a tile
  to pin/unpin or close the window.
- **Real system status** — clock, battery, volume, and Wi-Fi state from
  Windows itself. If a value can't be read, that segment is hidden rather
  than faked. Start, Search, quick settings, and the calendar open the real
  Windows panels.
- **Settings window** — shape, background, position, size, spacing, corner
  radius, opacity and blur, auto-hide, animations, multi-monitor mode,
  weather (opt-in, real Open-Meteo data for your city), pinned-app manager,
  start-with-Windows, and updates. Changes apply live and are saved
  automatically.
- **Auto-hide** — the bar slides away and returns when you move the pointer
  to the screen edge.
- **Multi-monitor** — show the bar on the primary monitor only, or on every
  monitor.
- **GitHub updates** — the app checks this repository's GitHub Releases for a
  newer version from Settings and can download the new installer for you.

## Requirements

- Windows 10 or Windows 11, 64-bit (x64).
- **No .NET runtime and no WebView2 needed.** The download is a self-contained
  single-file build, so everything it needs is inside the exe. The tradeoff
  is a larger download than a framework-dependent build would be — that's the
  price of installing with zero prerequisites.
- No administrator rights: the installer is per-user.

## Install

1. Go to the [Releases page](https://github.com/SaaD0987-Des/custom-taskbar/releases)
   and download `CustomTaskbar-Setup-<version>.exe` from the latest release.
2. Run the installer. You can optionally add a desktop shortcut and start the
   app with Windows; both are off unless you tick them.
3. Launch Custom Taskbar from the Start Menu (or tick "Launch now" at the end
   of setup).

> **SmartScreen note:** the installer is not code-signed, so Windows
> SmartScreen may show "Windows protected your PC" the first time you run it.
> That is expected for an unsigned app. If you downloaded it from this
> repository's Releases page, choose **More info → Run anyway**. If you got
> the file from anywhere else, don't run it.

## Usage

- **Right-click the bar** (on empty glass) for the menu: change shape or
  background, open Widgets or Taskbar settings, open Task Manager, toggle
  auto-hide, or close the taskbar.
- **Settings:** right-click → *Taskbar settings*. Everything applies live.
- **Pin / unpin:** right-click an app tile to pin or unpin it, or manage pins
  in Settings. Pins survive restarts.
- **Restore the Windows taskbar:** right-click → *Close taskbar*. The Windows
  taskbar comes back immediately. If the app ever isn't running but the
  Windows taskbar is still hidden, run this from a terminal:

  ```bat
  "%LOCALAPPDATA%\Programs\CustomTaskbar\CustomTaskbar.exe" --restore-taskbar
  ```

  (Adjust the path if you installed somewhere else.) Uninstalling also
  restores the Windows taskbar automatically before removing the app.

## Settings location

Settings, logs, and app data live in:

```
%APPDATA%\CustomTaskbar
```

- `settings.json` — all preferences, including your pinned apps.
- `logs\app.log` — diagnostic log.

Deleting `settings.json` resets the app to defaults (your Windows pinned
apps are re-imported on the next launch).

## Updates

Custom Taskbar checks
`https://api.github.com/repos/SaaD0987-Des/custom-taskbar/releases/latest`
when you ask it to from Settings. If a newer release exists, it shows the
version and release notes and can download the new installer; you run the
installer to upgrade. Nothing is downloaded or installed silently.

## Build from source

You need the [.NET 8 SDK](https://dotnet.microsoft.com/download/dotnet/8.0)
on Windows.

```bat
dotnet publish src\CustomTaskbar\CustomTaskbar.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o publish
```

That produces `publish\CustomTaskbar.exe` — a single self-contained file you
can run directly.

To also build the installer, install [Inno Setup 6](https://jrsoftware.org/isinfo.php)
and compile the script (the version define must match the `<Version>` in the
csproj, which is the single version source):

```bat
"C:\Program Files (x86)\Inno Setup 6\ISCC.exe" /DAppVersion=0.1.0 installer\CustomTaskbar.iss
```

The installer is written to `dist\CustomTaskbar-Setup-0.1.0.exe`.

Releases are built by GitHub Actions (`.github/workflows/build.yml`): pushing
a `v*` tag, or running the workflow manually with **publish** ticked, builds
the installer and publishes it as a GitHub Release.

## Screenshots

No screenshots yet — this is a first release. The design frames the app is
built from are in the
[Figma file](https://www.figma.com/design/vfYdgyZXSOcFFtxTMwierS): floating
full-width bar, centered-pill three-piece layout, Settings shape panel, the
five background types, and the right-click menu. Real screenshots will replace
this section once the first build has been run and captured.

## License

Proprietary — all rights reserved. See [LICENSE](LICENSE).
