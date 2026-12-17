using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;

namespace CustomTaskbar
{
    /// <summary>
    /// Reserves screen edge space for our bar through the AppBar API
    /// (SHAppBarMessage ABM_NEW / ABM_QUERYPOS / ABM_SETPOS / ABM_REMOVE)
    /// so maximized windows stop above the bar, and hides/restores the
    /// real Windows taskbar windows (Shell_TrayWnd plus any
    /// Shell_SecondaryTrayWnd on other monitors). All operations are
    /// idempotent and never throw: worst case the bar floats without a
    /// reservation and the failure is logged.
    /// </summary>
    public static class AppBarService
    {
        private static readonly HashSet<IntPtr> Registered = new HashSet<IntPtr>();
        private static readonly object Gate = new object();

        /// <summary>
        /// Registers (or repositions) hwnd as an appbar on the given edge
        /// of the monitor it currently sits on, reserving heightPx pixels.
        /// Safe to call again after a move/resize/settings change.
        /// </summary>
        public static void Register(IntPtr hwnd, BarPosition pos, int heightPx)
        {
            try
            {
                if (hwnd == IntPtr.Zero || heightPx <= 0) return;

                var monitor = GetMonitorRect(hwnd);
                var data = new NativeMethods.APPBARDATA
                {
                    cbSize = Marshal.SizeOf(typeof(NativeMethods.APPBARDATA)),
                    hWnd = hwnd,
                    uCallbackMessage = 0,
                    uEdge = pos == BarPosition.Top
                        ? NativeMethods.ABE_TOP
                        : NativeMethods.ABE_BOTTOM,
                    rc = EdgeRect(monitor, pos, heightPx),
                    lParam = IntPtr.Zero
                };

                lock (Gate)
                {
                    if (!Registered.Contains(hwnd))
                    {
                        NativeMethods.SHAppBarMessage(NativeMethods.ABM_NEW, ref data);
                        Registered.Add(hwnd);
                    }
                }

                // Let Windows adjust for other appbars, then claim the space.
                NativeMethods.SHAppBarMessage(NativeMethods.ABM_QUERYPOS, ref data);
                data.rc = EdgeRect(monitor, pos, heightPx);
                NativeMethods.SHAppBarMessage(NativeMethods.ABM_SETPOS, ref data);
            }
            catch (Exception ex)
            {
                Logger.Error("AppBarService.Register failed", ex);
            }
        }

        public static void Unregister(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                lock (Gate)
                {
                    if (!Registered.Remove(hwnd)) return;
                }
                var data = new NativeMethods.APPBARDATA
                {
                    cbSize = Marshal.SizeOf(typeof(NativeMethods.APPBARDATA)),
                    hWnd = hwnd
                };
                NativeMethods.SHAppBarMessage(NativeMethods.ABM_REMOVE, ref data);
            }
            catch (Exception ex)
            {
                Logger.Error("AppBarService.Unregister failed", ex);
            }
        }

        public static void HideWindowsTaskbar()
        {
            try
            {
                foreach (var tray in FindTrayWindows())
                    NativeMethods.ShowWindow(tray, NativeMethods.SW_HIDE);
            }
            catch (Exception ex)
            {
                Logger.Error("AppBarService.HideWindowsTaskbar failed", ex);
            }
        }

        public static void RestoreWindowsTaskbar()
        {
            try
            {
                foreach (var tray in FindTrayWindows())
                    NativeMethods.ShowWindow(tray, NativeMethods.SW_SHOW);

                // If none of our bars still hold an appbar reservation,
                // reset the work area so maximized windows use the full
                // screen again even if Explorer does not recompute it
                // after the tray reappears. While our bar is registered
                // we must NOT reset, or windows would slide under it.
                bool anyRegistered;
                lock (Gate) { anyRegistered = Registered.Count > 0; }
                if (!anyRegistered)
                {
                    NativeMethods.SystemParametersInfo(
                        NativeMethods.SPI_SETWORKAREA, 0, IntPtr.Zero,
                        NativeMethods.SPIF_SENDCHANGE);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("AppBarService.RestoreWindowsTaskbar failed", ex);
            }
        }

        private static List<IntPtr> FindTrayWindows()
        {
            var trays = new List<IntPtr>();
            var primary = NativeMethods.FindWindow("Shell_TrayWnd", null);
            if (primary != IntPtr.Zero) trays.Add(primary);

            var secondary = IntPtr.Zero;
            while (true)
            {
                secondary = NativeMethods.FindWindowEx(IntPtr.Zero, secondary,
                    "Shell_SecondaryTrayWnd", null);
                if (secondary == IntPtr.Zero) break;
                trays.Add(secondary);
            }
            return trays;
        }

        private static NativeMethods.RECT GetMonitorRect(IntPtr hwnd)
        {
            try
            {
                var monitor = NativeMethods.MonitorFromWindow(
                    hwnd, NativeMethods.MONITOR_DEFAULTTONEAREST);
                if (monitor != IntPtr.Zero)
                {
                    var info = new NativeMethods.MONITORINFO
                    {
                        cbSize = Marshal.SizeOf(typeof(NativeMethods.MONITORINFO))
                    };
                    if (NativeMethods.GetMonitorInfo(monitor, ref info))
                        return info.rcMonitor;
                }
            }
            catch (Exception ex)
            {
                Logger.Error("AppBarService.GetMonitorRect failed", ex);
            }
            // Fallback: primary screen bounds in physical pixels.
            var bounds = System.Windows.Forms.Screen.PrimaryScreen.Bounds;
            return new NativeMethods.RECT
            {
                Left = bounds.Left,
                Top = bounds.Top,
                Right = bounds.Right,
                Bottom = bounds.Bottom
            };
        }

        private static NativeMethods.RECT EdgeRect(
            NativeMethods.RECT monitor, BarPosition pos, int heightPx)
        {
            if (pos == BarPosition.Top)
            {
                return new NativeMethods.RECT
                {
                    Left = monitor.Left,
                    Top = monitor.Top,
                    Right = monitor.Right,
                    Bottom = monitor.Top + heightPx
                };
            }
            return new NativeMethods.RECT
            {
                Left = monitor.Left,
                Top = monitor.Bottom - heightPx,
                Right = monitor.Right,
                Bottom = monitor.Bottom
            };
        }
    }
}
