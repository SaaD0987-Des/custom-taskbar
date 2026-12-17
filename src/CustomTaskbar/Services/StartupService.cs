using System;
using System.IO;
using System.Reflection;
using Microsoft.Win32;

namespace CustomTaskbar
{
    /// <summary>
    /// "Start with Windows" via HKCU\Software\Microsoft\Windows\
    /// CurrentVersion\Run, value "CustomTaskbar" = quoted exe path.
    /// Per-user only; no admin rights needed.
    /// </summary>
    public static class StartupService
    {
        private const string RunKeyPath =
            @"Software\Microsoft\Windows\CurrentVersion\Run";
        private const string ValueName = "CustomTaskbar";

        public static bool IsEnabled()
        {
            try
            {
                using (var key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    var value = key.GetValue(ValueName) as string;
                    return !string.IsNullOrWhiteSpace(value);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("StartupService.IsEnabled failed", ex);
                return false;
            }
        }

        public static void SetEnabled(bool enabled)
        {
            try
            {
                using (var key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return;
                    if (enabled)
                        key.SetValue(ValueName, "\"" + ExecutablePath() + "\"",
                            RegistryValueKind.String);
                    else
                        key.DeleteValue(ValueName, false);
                }
                Logger.Info("StartupService: start with Windows = " + enabled);
            }
            catch (Exception ex)
            {
                Logger.Error("StartupService.SetEnabled failed", ex);
            }
        }

        private static string ExecutablePath()
        {
            try
            {
                var path = Environment.ProcessPath;
                if (!string.IsNullOrEmpty(path)) return path;
            }
            catch { /* fall through */ }
            // Single-file safe: Assembly.Location is empty when embedded.
            return Path.Combine(AppContext.BaseDirectory, "CustomTaskbar.exe");
        }
    }
}
