using System;
using System.Collections.Generic;
using System.Threading;
using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CustomTaskbar
{
    /// <summary>
    /// Entry point. Single instance, seeds pinned apps from the real
    /// Windows taskbar on first run, creates bar(s) per monitor setting,
    /// rebuilds on display change, and always restores the Windows
    /// taskbar on exit / crash.
    /// </summary>
    public static class Program
    {
        private static Mutex _mutex;
        private static Settings _settings;
        private static SettingsStore _store;
        private static readonly List<TaskbarWindow> _bars = new List<TaskbarWindow>();
        private static SettingsWindow _settingsWindow;
        private static DispatcherTimer _displayTimer;
        private static bool _exiting;

        [STAThread]
        public static void Main(string[] args)
        {
            try { Logger.Init(); } catch { }

            // Recovery switch: put the Windows taskbar back and exit.
            if (args != null)
            {
                foreach (var arg in args)
                {
                    if (string.Equals(arg, "--restore-taskbar", StringComparison.OrdinalIgnoreCase))
                    {
                        try { AppBarService.RestoreWindowsTaskbar(); }
                        catch (Exception ex) { Logger.Error("Restore taskbar failed", ex); }
                        return;
                    }
                }
            }

            bool createdNew;
            _mutex = new Mutex(true, "CustomTaskbar.SingleInstance", out createdNew);
            if (!createdNew)
            {
                Logger.Info("Another instance is already running; exiting.");
                return;
            }

            AppDomain.CurrentDomain.UnhandledException += (s, e) =>
            {
                Logger.Error("Unhandled exception", e.ExceptionObject as Exception);
                RestoreWindowsTaskbarSafe();
            };

            try
            {
                _store = new SettingsStore();
                _settings = _store.Load() ?? new Settings();
                _settings.Normalize();

                // First run: seed pinned apps from the real Windows taskbar.
                if (_settings.PinnedApps == null)
                {
                    try
                    {
                        _settings.PinnedApps =
                            AppDiscovery.ReadWindowsPinned() ?? new List<PinnedApp>();
                    }
                    catch (Exception ex)
                    {
                        Logger.Error("Reading Windows pinned apps failed", ex);
                        _settings.PinnedApps = new List<PinnedApp>();
                    }
                    try { _store.Save(_settings); }
                    catch (Exception ex) { Logger.Error("Saving seeded settings failed", ex); }
                }

                // Keep the HKCU Run entry in sync with the saved setting.
                try { StartupService.SetEnabled(_settings.StartWithWindows); }
                catch (Exception ex) { Logger.Error("Startup sync failed", ex); }

                var app = new Application { ShutdownMode = ShutdownMode.OnExplicitShutdown };
                app.DispatcherUnhandledException += (s, e) =>
                {
                    Logger.Error("Dispatcher unhandled exception", e.Exception);
                    e.Handled = true;
                    ExitApp();
                };

                BuildBars();

                _displayTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(600) };
                _displayTimer.Tick += (s, e) =>
                {
                    _displayTimer.Stop();
                    if (!_exiting) BuildBars();
                };
                SystemEvents.DisplaySettingsChanged += OnDisplaySettingsChanged;

                Logger.Info("Custom Taskbar started, version " + Versioning.CurrentVersion);
                app.Run();
            }
            catch (Exception ex)
            {
                Logger.Error("Fatal startup error", ex);
                RestoreWindowsTaskbarSafe();
            }
            finally
            {
                try { SystemEvents.DisplaySettingsChanged -= OnDisplaySettingsChanged; } catch { }
                RestoreWindowsTaskbarSafe();
                try { if (_mutex != null) _mutex.ReleaseMutex(); } catch { }
                try { if (_mutex != null) _mutex.Dispose(); } catch { }
            }
        }

        private static void OnDisplaySettingsChanged(object sender, EventArgs e)
        {
            try
            {
                // Debounce: Windows fires this several times per change.
                var dispatcher = Application.Current != null
                    ? Application.Current.Dispatcher
                    : null;
                if (dispatcher == null) return;
                dispatcher.BeginInvoke(new Action(() =>
                {
                    if (_displayTimer == null) return;
                    _displayTimer.Stop();
                    _displayTimer.Start();
                }));
            }
            catch (Exception ex) { Logger.Error("Display change handling failed", ex); }
        }

        private static void BuildBars()
        {
            try
            {
                foreach (var bar in _bars)
                {
                    try { bar.ShutdownBar(); } catch { }
                }
                _bars.Clear();

                var screens = new List<System.Windows.Forms.Screen>();
                if (_settings.MultiMonitor == MultiMonitorMode.AllMonitors)
                    screens.AddRange(System.Windows.Forms.Screen.AllScreens);
                else
                    screens.Add(System.Windows.Forms.Screen.PrimaryScreen);

                foreach (var screen in screens)
                {
                    var bar = new TaskbarWindow(_settings, _store, screen, screen.Primary);
                    bar.SettingsRequested += (s, e) => OpenSettings();
                    bar.CloseRequested += (s, e) => ExitApp();
                    bar.SettingsChangedExternally += (s, e) =>
                    {
                        // Sync the other bars with a menu change.
                        foreach (var other in _bars)
                        {
                            if (!ReferenceEquals(other, s))
                                other.ApplySettings(_settings);
                        }
                    };
                    _bars.Add(bar);
                    bar.Show();
                }
                Logger.Info("Bars created: " + _bars.Count);
            }
            catch (Exception ex)
            {
                Logger.Error("BuildBars failed", ex);
                RestoreWindowsTaskbarSafe();
            }
        }

        private static void OpenSettings()
        {
            try
            {
                if (_settingsWindow != null)
                {
                    if (_settingsWindow.WindowState == WindowState.Minimized)
                        _settingsWindow.WindowState = WindowState.Normal;
                    _settingsWindow.Activate();
                    return;
                }
                int barCountBefore = ExpectedBarCount();
                _settingsWindow = new SettingsWindow(_settings, _store, changed =>
                {
                    if (ExpectedBarCount() != _bars.Count ||
                        ExpectedBarCount() != barCountBefore)
                    {
                        barCountBefore = ExpectedBarCount();
                        BuildBars();
                    }
                    else
                    {
                        foreach (var bar in _bars) bar.ApplySettings(_settings);
                    }
                });
                _settingsWindow.Closed += (s, e) => _settingsWindow = null;
                _settingsWindow.Show();
                _settingsWindow.Activate();
            }
            catch (Exception ex) { Logger.Error("OpenSettings failed", ex); }
        }

        private static int ExpectedBarCount()
        {
            try
            {
                return _settings.MultiMonitor == MultiMonitorMode.AllMonitors
                    ? System.Windows.Forms.Screen.AllScreens.Length
                    : 1;
            }
            catch { return 1; }
        }

        private static void ExitApp()
        {
            if (_exiting) return;
            _exiting = true;
            try
            {
                GlassContextMenu.CloseCurrent();
                WidgetsPanel.Close();
                foreach (var bar in _bars)
                {
                    try { bar.ShutdownBar(); } catch { }
                }
                _bars.Clear();
                if (_settingsWindow != null)
                {
                    try { _settingsWindow.Close(); } catch { }
                    _settingsWindow = null;
                }
            }
            catch (Exception ex) { Logger.Error("Exit cleanup failed", ex); }
            finally
            {
                RestoreWindowsTaskbarSafe();
                try
                {
                    if (Application.Current != null) Application.Current.Shutdown();
                }
                catch { }
            }
        }

        private static void RestoreWindowsTaskbarSafe()
        {
            try { AppBarService.RestoreWindowsTaskbar(); }
            catch (Exception ex) { Logger.Error("RestoreWindowsTaskbar failed", ex); }
        }
    }
}
