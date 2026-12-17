using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Text;

namespace CustomTaskbar
{
    /// <summary>
    /// Real running apps from EnumWindows, using the same visibility rules
    /// the Windows taskbar roughly applies: visible top-level windows that
    /// are not tool windows (unless they force WS_EX_APPWINDOW), not owned
    /// (unless APPWINDOW), not DWM-cloaked (hidden UWP/virtual-desktop
    /// windows), with a title, excluding our own process, the Windows
    /// taskbars and the desktop (Progman/WorkerW). Windows are grouped by
    /// executable path; IsActive marks the group holding the foreground
    /// window.
    /// </summary>
    public static class RunningAppsService
    {
        private static readonly Dictionary<string, string> NameCache =
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static readonly object NameGate = new object();

        public static List<RunningAppInfo> GetRunningApps()
        {
            var byKey = new Dictionary<string, RunningAppInfo>(StringComparer.OrdinalIgnoreCase);
            var order = new List<RunningAppInfo>();
            try
            {
                int ownPid = Process.GetCurrentProcess().Id;
                IntPtr foreground = NativeMethods.GetForegroundWindow();
                IntPtr foregroundRoot = foreground != IntPtr.Zero
                    ? NativeMethods.GetAncestor(foreground, NativeMethods.GA_ROOTOWNER)
                    : IntPtr.Zero;
                var exeByPid = new Dictionary<uint, string>();

                NativeMethods.EnumWindows((hwnd, lParam) =>
                {
                    try
                    {
                        CollectWindow(hwnd, ownPid, foreground, foregroundRoot,
                            exeByPid, byKey, order);
                    }
                    catch { /* one bad window must not stop enumeration */ }
                    return true;
                }, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                Logger.Error("RunningAppsService.GetRunningApps failed", ex);
            }
            return order;
        }

        private static void CollectWindow(IntPtr hwnd, int ownPid,
            IntPtr foreground, IntPtr foregroundRoot,
            Dictionary<uint, string> exeByPid,
            Dictionary<string, RunningAppInfo> byKey,
            List<RunningAppInfo> order)
        {
            if (!NativeMethods.IsWindowVisible(hwnd)) return;

            long exStyle = NativeMethods.GetWindowLongPtrSafe(hwnd, NativeMethods.GWL_EXSTYLE);
            bool isAppWindow = (exStyle & NativeMethods.WS_EX_APPWINDOW) != 0;
            if ((exStyle & NativeMethods.WS_EX_TOOLWINDOW) != 0 && !isAppWindow) return;
            if ((exStyle & NativeMethods.WS_EX_NOACTIVATE) != 0 && !isAppWindow) return;
            if (!isAppWindow && NativeMethods.GetWindow(hwnd, NativeMethods.GW_OWNER) != IntPtr.Zero)
                return;

            // DWM-cloaked windows are not really on screen (suspended UWP
            // apps, windows on other virtual desktops).
            int cloaked;
            if (NativeMethods.DwmGetWindowAttribute(hwnd, NativeMethods.DWMWA_CLOAKED,
                    out cloaked, sizeof(int)) == 0 && cloaked != 0)
                return;

            var className = GetClassName(hwnd);
            if (className == "Shell_TrayWnd" || className == "Shell_SecondaryTrayWnd"
                || className == "Progman" || className == "WorkerW")
                return;

            if (NativeMethods.GetWindowTextLength(hwnd) == 0) return;

            uint pid;
            NativeMethods.GetWindowThreadProcessId(hwnd, out pid);
            if (pid == 0 || pid == (uint)ownPid) return;

            string exePath;
            if (!exeByPid.TryGetValue(pid, out exePath))
            {
                exePath = GetExePath(pid);
                exeByPid[pid] = exePath;
            }
            if (string.IsNullOrEmpty(exePath)) return;

            var key = AppMerge.NormalizeKey(exePath);
            RunningAppInfo info;
            if (!byKey.TryGetValue(key, out info))
            {
                info = new RunningAppInfo
                {
                    ExePath = exePath,
                    Name = FriendlyProcessName(exePath)
                };
                byKey[key] = info;
                order.Add(info);
            }
            long handle = hwnd.ToInt64();
            if (!info.WindowHandles.Contains(handle)) info.WindowHandles.Add(handle);
            if (hwnd == foreground || hwnd == foregroundRoot) info.IsActive = true;
        }

        private static string GetClassName(IntPtr hwnd)
        {
            var sb = new StringBuilder(256);
            return NativeMethods.GetClassName(hwnd, sb, sb.Capacity) > 0
                ? sb.ToString() : "";
        }

        private static string GetExePath(uint pid)
        {
            IntPtr process = IntPtr.Zero;
            try
            {
                process = NativeMethods.OpenProcess(
                    NativeMethods.PROCESS_QUERY_LIMITED_INFORMATION, false, pid);
                if (process == IntPtr.Zero) return null;
                var sb = new StringBuilder(1024);
                uint size = (uint)sb.Capacity;
                if (!NativeMethods.QueryFullProcessImageName(process, 0, sb, ref size))
                    return null;
                return sb.ToString();
            }
            catch
            {
                return null;
            }
            finally
            {
                if (process != IntPtr.Zero) NativeMethods.CloseHandle(process);
            }
        }

        private static string FriendlyProcessName(string exePath)
        {
            lock (NameGate)
            {
                string cached;
                if (NameCache.TryGetValue(exePath, out cached)) return cached;
            }
            string name = null;
            try
            {
                var info = FileVersionInfo.GetVersionInfo(exePath);
                name = !string.IsNullOrWhiteSpace(info.FileDescription)
                    ? info.FileDescription.Trim()
                    : (!string.IsNullOrWhiteSpace(info.ProductName)
                        ? info.ProductName.Trim() : null);
            }
            catch { /* fall through to file name */ }
            if (string.IsNullOrWhiteSpace(name)) name = AppMerge.FriendlyName(exePath);
            lock (NameGate) { NameCache[exePath] = name; }
            return name;
        }

        /// <summary>
        /// Taskbar click behavior: if the window is already foreground,
        /// minimize it; otherwise restore (if minimized) and bring it to
        /// the front.
        /// </summary>
        public static void FocusOrMinimize(long hwndValue)
        {
            try
            {
                var hwnd = new IntPtr(hwndValue);
                if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return;

                IntPtr foreground = NativeMethods.GetForegroundWindow();
                IntPtr foregroundRoot = foreground != IntPtr.Zero
                    ? NativeMethods.GetAncestor(foreground, NativeMethods.GA_ROOTOWNER)
                    : IntPtr.Zero;

                if ((foreground == hwnd || foregroundRoot == hwnd)
                    && !NativeMethods.IsIconic(hwnd))
                {
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_MINIMIZE);
                    return;
                }

                if (NativeMethods.IsIconic(hwnd))
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_RESTORE);
                else
                    NativeMethods.ShowWindow(hwnd, NativeMethods.SW_SHOW);

                if (!NativeMethods.SetForegroundWindow(hwnd))
                {
                    // Windows blocks foreground changes from background
                    // processes; a synthetic Alt tap is the standard,
                    // harmless way to satisfy its foreground rules.
                    NativeMethods.keybd_event(NativeMethods.VK_MENU, 0, 0, IntPtr.Zero);
                    NativeMethods.keybd_event(NativeMethods.VK_MENU, 0,
                        NativeMethods.KEYEVENTF_KEYUP, IntPtr.Zero);
                    NativeMethods.BringWindowToTop(hwnd);
                    NativeMethods.SetForegroundWindow(hwnd);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("RunningAppsService.FocusOrMinimize failed", ex);
            }
        }

        public static void CloseWindow(long hwndValue)
        {
            try
            {
                var hwnd = new IntPtr(hwndValue);
                if (hwnd == IntPtr.Zero || !NativeMethods.IsWindow(hwnd)) return;
                NativeMethods.PostMessage(hwnd, NativeMethods.WM_CLOSE,
                    IntPtr.Zero, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                Logger.Error("RunningAppsService.CloseWindow failed", ex);
            }
        }

        public static bool Launch(PinnedApp pin)
        {
            if (pin == null) return false;
            return LaunchPath(pin.Path, pin.Arguments, pin.WorkingDirectory);
        }

        public static bool LaunchPath(string path, string args = null)
        {
            return LaunchPath(path, args, null);
        }

        private static bool LaunchPath(string path, string args, string workingDirectory)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return false;
                var psi = new ProcessStartInfo
                {
                    FileName = path.Trim().Trim('"'),
                    Arguments = args ?? "",
                    UseShellExecute = true
                };
                if (!string.IsNullOrWhiteSpace(workingDirectory)
                    && Directory.Exists(workingDirectory))
                    psi.WorkingDirectory = workingDirectory;
                Process.Start(psi);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("RunningAppsService.Launch failed for " + path, ex);
                return false;
            }
        }
    }
}
