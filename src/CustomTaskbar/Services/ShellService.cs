using System;
using System.Diagnostics;
using System.Threading;

namespace CustomTaskbar
{
    /// <summary>
    /// Opens the real Windows panels with the same key chords a user would
    /// press: Win (Start), Win+S (Search), Win+A (Quick Settings),
    /// Win+N (Notifications/calendar). Task Manager is launched directly.
    /// These work even while the Windows taskbar window is hidden, because
    /// Explorer still owns the shell hotkeys.
    /// </summary>
    public static class ShellService
    {
        private const byte VkS = 0x53;
        private const byte VkA = 0x41;
        private const byte VkN = 0x4E;

        public static void OpenStart()
        {
            SendWinChord(0);
        }

        public static void OpenSearch()
        {
            SendWinChord(VkS);
        }

        public static void OpenQuickSettings()
        {
            SendWinChord(VkA);
        }

        public static void OpenCalendar()
        {
            SendWinChord(VkN);
        }

        public static void OpenTaskManager()
        {
            try
            {
                Process.Start(new ProcessStartInfo
                {
                    FileName = "taskmgr.exe",
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Logger.Error("ShellService.OpenTaskManager failed", ex);
            }
        }

        private static void SendWinChord(byte key)
        {
            try
            {
                NativeMethods.keybd_event(NativeMethods.VK_LWIN, 0, 0, IntPtr.Zero);
                Thread.Sleep(30);
                if (key != 0)
                {
                    NativeMethods.keybd_event(key, 0, 0, IntPtr.Zero);
                    Thread.Sleep(30);
                    NativeMethods.keybd_event(key, 0,
                        NativeMethods.KEYEVENTF_KEYUP, IntPtr.Zero);
                    Thread.Sleep(30);
                }
                NativeMethods.keybd_event(NativeMethods.VK_LWIN, 0,
                    NativeMethods.KEYEVENTF_KEYUP, IntPtr.Zero);
            }
            catch (Exception ex)
            {
                Logger.Error("ShellService key chord failed", ex);
                // Make sure the Win key is never left stuck down.
                try
                {
                    NativeMethods.keybd_event(NativeMethods.VK_LWIN, 0,
                        NativeMethods.KEYEVENTF_KEYUP, IntPtr.Zero);
                }
                catch { /* nothing more we can do */ }
            }
        }
    }
}
