using System;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace CustomTaskbar
{
    /// <summary>
    /// Screen-capture backdrop blur for the glass backgrounds: captures
    /// the screen area behind the bar and blurs it with a heavy
    /// downscale (plus a mild saturation/lift matching the design),
    /// because layered WPF windows cannot use DWM blur directly.
    /// Callers capture while their window is hidden or not yet shown so
    /// the bar never photographs itself.
    /// Pattern adapted from ~/workspace/dock-app-src/BackdropBlur.cs.
    /// </summary>
    public static class BackdropService
    {
        /// <summary>
        /// Captures dipRect (in DIP screen coordinates) at dpiScale and
        /// returns a blurred, frozen ImageSource, or null on failure.
        /// </summary>
        public static ImageSource CaptureBlur(Rect dipRect, double dpiScale,
            int downFactor = 7)
        {
            try
            {
                if (dpiScale <= 0) dpiScale = 1.0;
                if (downFactor < 1) downFactor = 1;
                int px = (int)Math.Round(dipRect.Width * dpiScale);
                int py = (int)Math.Round(dipRect.Height * dpiScale);
                int sx = (int)Math.Round(dipRect.X * dpiScale);
                int sy = (int)Math.Round(dipRect.Y * dpiScale);
                if (px < 8 || py < 8) return null;
                int smallW = Math.Max(2, px / downFactor);
                int smallH = Math.Max(2, py / downFactor);

                using (var full = new Bitmap(px, py,
                           System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(full))
                {
                    g.CopyFromScreen(sx, sy, 0, 0, new System.Drawing.Size(px, py));
                    using (var small = new Bitmap(smallW, smallH,
                               System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                    using (var gs = Graphics.FromImage(small))
                    {
                        gs.InterpolationMode = InterpolationMode.HighQualityBilinear;
                        gs.PixelOffsetMode = PixelOffsetMode.HighQuality;
                        // The design's glass saturates and lifts the
                        // backdrop slightly; a milder version of both.
                        float sat = 1.35f;
                        var cm = new System.Drawing.Imaging.ColorMatrix(new[]
                        {
                            new[] { 0.213f + 0.787f * sat, 0.715f - 0.715f * sat, 0.072f - 0.072f * sat, 0f, 0f },
                            new[] { 0.213f - 0.213f * sat, 0.715f + 0.285f * sat, 0.072f - 0.072f * sat, 0f, 0f },
                            new[] { 0.213f - 0.213f * sat, 0.715f - 0.715f * sat, 0.072f + 0.928f * sat, 0f, 0f },
                            new[] { 0f, 0f, 0f, 1f, 0f },
                            new[] { 0.02f, 0.02f, 0.02f, 0f, 1f }
                        });
                        using (var attrs = new System.Drawing.Imaging.ImageAttributes())
                        {
                            attrs.SetColorMatrix(cm);
                            gs.DrawImage(full, new Rectangle(0, 0, smallW, smallH),
                                0, 0, px, py, GraphicsUnit.Pixel, attrs);
                        }
                        // Second, deeper downscale pass for a smoother blur.
                        int tw = Math.Max(2, smallW / 2);
                        int th = Math.Max(2, smallH / 2);
                        using (var tiny = new Bitmap(tw, th,
                                   System.Drawing.Imaging.PixelFormat.Format32bppArgb))
                        using (var gt = Graphics.FromImage(tiny))
                        {
                            gt.InterpolationMode = InterpolationMode.HighQualityBilinear;
                            gt.DrawImage(small, 0, 0, tw, th);
                            gs.DrawImage(tiny, 0, 0, smallW, smallH);
                        }
                        var h = small.GetHbitmap();
                        try
                        {
                            var src = Imaging.CreateBitmapSourceFromHBitmap(
                                h, IntPtr.Zero, Int32Rect.Empty,
                                BitmapSizeOptions.FromEmptyOptions());
                            src.Freeze();
                            return src;
                        }
                        finally { NativeMethods.DeleteObject(h); }
                    }
                }
            }
            catch (Exception ex)
            {
                Logger.Error("BackdropService.CaptureBlur failed", ex);
                return null;
            }
        }
    }
}
