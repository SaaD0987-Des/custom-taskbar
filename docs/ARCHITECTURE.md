# Custom Taskbar — architecture & module contracts

Native C# WPF (.NET 8, `net8.0-windows10.0.19041.0`), code-only UI (no XAML),
**no WebView2 / Tauri / Electron**. Namespace `CustomTaskbar` everywhere.
Design source: Figma "Custom Taskbar — Atlas Win 11"
(https://www.figma.com/design/vfYdgyZXSOcFFtxTMwierS). Do not redesign.

## Locked design values
- Bar height 64 DIP, float margin 12, icon tile 44×44, gap 8, padding 12.
- Low-round corners: bar/pills radius 12, tiles radius 10. Never capsule.
- Shapes: `FloatingFullWidth` (default) and `CenteredPill` (three pieces:
  weather left, centered app pill, clock/tray right). Live switch, persisted.
- Backgrounds: LiquidGlass (default, dark smoked: fill #111111 40% →
  #080808 46% → #030303 48%, 1.5px gradient rim white 88% top → 16% →
  black 30% bottom, backdrop blur, top specular), FrostedGlass (white
  36%→26%, blur 40), SolidBlack (#0A0A0A 96%), Midnight (navy gradient,
  blue glow rim, blur 20), AuroraGlass (clear frosted white 17%→6%,
  blur 16, hairline pale-cyan stroke).
- Right-click menu: 260 wide, radius 15, white tint 13%→7%, blur 28,
  1px white/cyan rim, rows 34, thin white outline icons (draw simple
  vector glyphs), hover inset white 20% radius 9, hairline dividers.
  Items: Shape ›, Background ›, divider, Widgets…, Taskbar settings,
  Task Manager, divider, Auto-hide toggle, Close taskbar (soft red).
  Sub-menu flies right, aligned to parent row, same glass, check = current.

## Already written (do not rewrite)
- `src/CustomTaskbar/CustomTaskbar.csproj` (version 0.1.0 single source)
- `Models/Settings.cs` — enums, `PinnedApp`, `Settings`, `SettingsJson`
- `Models/AppEntry.cs` — `RunningAppInfo`, `AppEntry`
- `Services/AppMerge.cs`, `Services/Versioning.cs` — pure logic

## Services contract (Services/*.cs, one class per file)
- `Logger` static: `Init()`, `Info(string)`, `Error(string, Exception = null)`.
  Writes `%APPDATA%\CustomTaskbar\logs\app.log`, never throws.
- `SettingsStore`: ctor `SettingsStore(string path = null)` (default
  `%APPDATA%\CustomTaskbar\settings.json`), `Settings Load()`,
  `void Save(Settings)` atomic (tmp + replace), corrupt → defaults.
- `IconService` static: `System.Windows.Media.ImageSource GetIcon(string path, int size = 64)`
  cached, high-res shell image factory with ExtractAssociatedIcon fallback, null on failure.
- `AppDiscovery` static: `List<PinnedApp> ReadWindowsPinned()` from
  `%APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar`
  resolving .lnk via COM (WScript.Shell or IShellLink); `PinnedApp FromFile(string path)`.
- `RunningAppsService` static: `List<RunningAppInfo> GetRunningApps()`
  (EnumWindows, visible, non-tool, non-owned, not cloaked, has title or is
  a real app window, exclude own process + Shell_TrayWnd/desktop),
  `void FocusOrMinimize(long hwnd)`, `void CloseWindow(long hwnd)`,
  `bool Launch(PinnedApp pin)`, `bool LaunchPath(string path, string args = null)`.
- `SystemStatusService` static: `int? BatteryPercent()`, `bool IsCharging()`,
  `int? VolumePercent()`, `bool IsMuted()`, `bool? WifiConnected()`.
  Real values or null; never fake.
- `WeatherService` static: `Task<WeatherInfo> FetchAsync(double lat, double lon)`
  Open-Meteo no-key; `WeatherInfo { double TempC; int Code; string Description; }`; null on failure.
- `UpdateService`: `Task<UpdateCheckResult> CheckAsync()` against
  `https://api.github.com/repos/SaaD0987-Des/custom-taskbar/releases/latest`;
  `UpdateCheckResult { bool Success; bool UpdateAvailable; string LatestVersion;
  string ReleaseNotes; string DownloadUrl; string AssetName; string Error; }`
  (404 → Success with Error "No releases published yet." and no update);
  `Task<string> DownloadAsync(string url, IProgress<double> progress, CancellationToken ct)`
  to temp file, returns path.
- `StartupService` static: `bool IsEnabled()`, `void SetEnabled(bool)` HKCU Run key.
- `ShellService` static: `OpenStart()`, `OpenSearch()`, `OpenQuickSettings()`,
  `OpenCalendar()`, `OpenTaskManager()` — real Windows panels (keybd_event
  Win / Win+S / Win+A / Win+N, taskmgr.exe).
- `AppBarService` static: `void Register(IntPtr hwnd, BarPosition pos, int heightPx)`,
  `void Unregister(IntPtr hwnd)`, `void HideWindowsTaskbar()`,
  `void RestoreWindowsTaskbar()` (Shell_TrayWnd + secondary trays, also
  restores work area). Idempotent, never throws.
- `BackdropService` static: `ImageSource CaptureBlur(Rect dipRect, double dpiScale, int downFactor = 7)`
  screen-capture blur (adapt pattern from ~/workspace/dock-app-src/BackdropBlur.cs).
- `NativeMethods` static: shared P/Invoke structs/constants as needed.

## Views contract (Views/*.cs + Theme/GlassTheme.cs + Program.cs)
- `GlassTheme` static: brushes/borders per `BackgroundKind` honoring
  `Settings.BackgroundOpacity`/`BlurStrength`; helper to build a glass
  `Border` (fill gradient + rim + specular overlay) for bar/pill/menu.
- `TaskbarWindow : Window`: ctor `(Settings settings, SettingsStore store,
  System.Windows.Forms.Screen screen, bool isPrimary)`;
  events `SettingsRequested`, `CloseRequested`, `SettingsChangedExternally`
  (raised after menu changes so Program can sync other bars);
  `void ApplySettings(Settings)`, `void RefreshApps()`, `void ShutdownBar()`.
  Owns: layout both shapes, Start/Search, app tiles (click launch/focus,
  right-click pin/unpin/close), tray icons, clock, weather segment,
  auto-hide, right-click menu, poll timer for running apps/status.
- `GlassContextMenu`: static `Show(Window owner, Point screenPointDip,
  Settings settings, MenuCallbacks cb)`; `MenuCallbacks` with
  `Action<TaskbarShape> OnShape`, `Action<BackgroundKind> OnBackground`,
  `Action OnWidgets`, `Action OnSettings`, `Action OnTaskManager`,
  `Action<bool> OnAutoHide`, `Action OnClose`. Sub-menus for Shape/Background.
- `SettingsWindow : Window`: ctor `(Settings settings, SettingsStore store,
  Action<Settings> onChanged)`; all settings live-apply + save; Update
  section using `UpdateService`; pinned apps manager with file picker.
- `WidgetsPanel`: static `Show(Window owner, Settings settings)` — real
  clock/calendar/battery/weather widgets in glass panel above bar.
- `Program`: `[STAThread] Main(string[] args)`; `--restore-taskbar` →
  restore + exit; single-instance mutex; seed pinned apps on first run;
  create bar(s) per monitor setting; display-change rebuild; on exit
  restore Windows taskbar. `Application` with ShutdownMode explicit.

## Rules
- No fake data, no placeholder buttons. Null status = hide that segment.
- Every public entry point wrapped so a failure logs instead of crashing.
- Compile target: `dotnet build -c Release -p:EnableWindowsTargeting=true`
  on Linux must succeed (no running WPF here).
