using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CustomTaskbar
{
    /// <summary>
    /// App icons at high resolution. Primary path is the shell image
    /// factory (IShellItemImageFactory), which returns the large icon
    /// Windows itself shows in Explorer/taskbar and resolves .lnk targets;
    /// fallback is Icon.ExtractAssociatedIcon. Results (including failures)
    /// are cached per path+size and frozen for cross-thread use.
    /// Pattern adapted from ~/workspace/dock-app-src/IconHelper.cs.
    /// </summary>
    public static class IconService
    {
        private static readonly Dictionary<string, ImageSource> Cache =
            new Dictionary<string, ImageSource>(StringComparer.OrdinalIgnoreCase);
        private static readonly object Gate = new object();

        /// <summary>Returns the icon for an exe/lnk/file path, or null.</summary>
        public static ImageSource GetIcon(string path, int size = 64)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                if (size < 16) size = 16;
                if (size > 256) size = 256;
                var key = path.Trim().Trim('"') + "|" + size;
                lock (Gate)
                {
                    ImageSource cached;
                    if (Cache.TryGetValue(key, out cached)) return cached;
                }

                ImageSource result = FromShellImageFactory(path, size)
                    ?? FromExtractAssociatedIcon(path);

                lock (Gate) { Cache[key] = result; }
                return result;
            }
            catch (Exception ex)
            {
                Logger.Error("IconService.GetIcon failed for " + path, ex);
                return null;
            }
        }

        private static ImageSource FromShellImageFactory(string path, int size)
        {
            IntPtr hbm = IntPtr.Zero;
            IShellItemImageFactory factory = null;
            try
            {
                var iid = new Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b");
                int hr = SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out factory);
                if (hr != 0 || factory == null) return null;
                // SIIGBF_ICONONLY (0x4): icon, never a file thumbnail.
                factory.GetImage(new SIZE(size, size), 0x4, out hbm);
                if (hbm == IntPtr.Zero) return null;
                var bs = Imaging.CreateBitmapSourceFromHBitmap(
                    hbm, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                bs.Freeze();
                return bs;
            }
            catch
            {
                return null;
            }
            finally
            {
                if (hbm != IntPtr.Zero) NativeMethods.DeleteObject(hbm);
                if (factory != null && Marshal.IsComObject(factory))
                    Marshal.ReleaseComObject(factory);
            }
        }

        private static ImageSource FromExtractAssociatedIcon(string path)
        {
            try
            {
                if (!File.Exists(path)) return null;
                using (var icon = Icon.ExtractAssociatedIcon(path))
                {
                    if (icon == null) return null;
                    var bs = Imaging.CreateBitmapSourceFromHIcon(
                        icon.Handle, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
                    bs.Freeze();
                    return bs;
                }
            }
            catch
            {
                return null;
            }
        }

        [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellItemImageFactory
        {
            [PreserveSig]
            int GetImage(SIZE size, int flags, out IntPtr phbm);
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct SIZE
        {
            public int cx;
            public int cy;
            public SIZE(int x, int y) { cx = x; cy = y; }
        }

        [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
        private static extern int SHCreateItemFromParsingName(
            [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
            IntPtr pbc,
            ref Guid riid,
            [MarshalAs(UnmanagedType.Interface)] out IShellItemImageFactory ppv);
    }
}
