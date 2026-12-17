using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Effects;

namespace CustomTaskbar
{
    /// <summary>
    /// Locked Figma design values for the five glass backgrounds, the
    /// right-click menu glass, and shared text/brush helpers. Code-only WPF.
    /// </summary>
    public static class GlassTheme
    {
        // Transparent headroom above (bottom bar) / below (top bar) the glass
        // so the drop shadow is not clipped by the window edge.
        public const double BarHeadroom = 16;

        public static readonly FontFamily Font =
            new FontFamily("Segoe UI Variable Text, Segoe UI");

        public static readonly Brush TextPrimary = Frozen(Color.FromRgb(255, 255, 255));
        public static readonly Brush TextSecondary = Frozen(Color.FromArgb(179, 255, 255, 255)); // white 70%
        public static readonly Brush TextMuted = Frozen(Color.FromArgb(140, 255, 255, 255));     // white 55%
        public static readonly Brush SoftRed = Frozen(Color.FromRgb(255, 138, 138));
        public static readonly Brush Accent = Frozen(Color.FromRgb(76, 194, 255));

        /// <summary>Resolved visual recipe for one background kind.</summary>
        public sealed class GlassStyle
        {
            public Brush Fill;          // gradient over the backdrop blur
            public Brush Rim;           // border brush (gradient rim)
            public double RimThickness;
            public int BlurDownFactor;  // 0 = no backdrop capture (SolidBlack / blur off)
            public bool Specular;       // bright top sheen overlay
            public bool Shadow;
        }

        public static GlassStyle GetStyle(Settings settings)
        {
            var kind = settings != null ? settings.Background : BackgroundKind.LiquidGlass;
            double opacity = settings != null ? Clamp(settings.BackgroundOpacity, 0.3, 1.0) : 1.0;
            double blur = settings != null ? Clamp(settings.BlurStrength, 0.0, 2.0) : 1.0;
            return GetStyle(kind, opacity, blur);
        }

        public static GlassStyle GetStyle(BackgroundKind kind, double opacity, double blurStrength)
        {
            var s = new GlassStyle { Shadow = true, Specular = true, RimThickness = 1 };
            switch (kind)
            {
                case BackgroundKind.FrostedGlass:
                    // White 36% -> 26%, blur 40.
                    s.Fill = Vertical(
                        A(0.36, 255, 255, 255, opacity),
                        A(0.26, 255, 255, 255, opacity));
                    s.Rim = Vertical(
                        A(0.65, 255, 255, 255, 1),
                        A(0.25, 255, 255, 255, 1));
                    s.BlurDownFactor = DownFactor(10, blurStrength);
                    break;

                case BackgroundKind.SolidBlack:
                    // #0A0A0A at 96%, no blur.
                    s.Fill = Frozen(A(0.96, 10, 10, 10, opacity));
                    s.Rim = Frozen(A(0.14, 255, 255, 255, 1));
                    s.BlurDownFactor = 0;
                    s.Specular = false;
                    break;

                case BackgroundKind.Midnight:
                    // Navy gradient, blue glow rim, blur 20.
                    s.Fill = Vertical(
                        A(0.72, 11, 27, 58, opacity),
                        A(0.80, 6, 13, 36, opacity));
                    s.Rim = Vertical(
                        A(0.85, 110, 160, 255, 1),
                        A(0.30, 60, 100, 220, 1));
                    s.RimThickness = 1.2;
                    s.BlurDownFactor = DownFactor(6, blurStrength);
                    break;

                case BackgroundKind.AuroraGlass:
                    // Clear frosted white 17% -> 6%, blur 16, pale-cyan hairline.
                    s.Fill = Vertical(
                        A(0.17, 255, 255, 255, opacity),
                        A(0.06, 255, 255, 255, opacity));
                    s.Rim = Frozen(A(0.45, 190, 240, 255, 1));
                    s.BlurDownFactor = DownFactor(5, blurStrength);
                    break;

                default: // LiquidGlass — dark smoked, the default.
                    // Fill #111111 40% -> #080808 46% -> #030303 48%.
                    s.Fill = Vertical3(
                        A(0.40, 17, 17, 17, opacity),
                        A(0.46, 8, 8, 8, opacity),
                        A(0.48, 3, 3, 3, opacity));
                    // 1.5px gradient rim: white 88% top -> 16% -> black 30% bottom.
                    s.Rim = Vertical3(
                        A(0.88, 255, 255, 255, 1),
                        A(0.16, 255, 255, 255, 1),
                        A(0.30, 0, 0, 0, 1));
                    s.RimThickness = 1.5;
                    s.BlurDownFactor = DownFactor(7, blurStrength);
                    break;
            }
            return s;
        }

        /// <summary>Right-click menu glass: white 13% -> 7%, blur 28, white/cyan rim.</summary>
        public static GlassStyle GetMenuStyle(Settings settings)
        {
            double blur = settings != null ? Clamp(settings.BlurStrength, 0.0, 2.0) : 1.0;
            // Keep the menu readable over bright wallpaper: dark smoked base
            // under the design's white tint.
            return new GlassStyle
            {
                Fill = Vertical3(
                    A(0.13, 255, 255, 255, 1),
                    A(0.07, 255, 255, 255, 1),
                    A(0.07, 255, 255, 255, 1)),
                Rim = Vertical(
                    A(0.55, 255, 255, 255, 1),
                    A(0.28, 170, 230, 255, 1)),
                RimThickness = 1,
                BlurDownFactor = DownFactor(8, blur),
                Specular = true,
                Shadow = true
            };
        }

        /// <summary>
        /// Builds a glass Border: [backdrop blur image] + fill gradient +
        /// specular sheen + content, wrapped in the gradient rim.
        /// backdropBrush may be null (no blur / capture failed); the fill
        /// alone still reads as smoked glass.
        /// </summary>
        public static Border CreateGlassBorder(GlassStyle style, double radius,
            UIElement content, Brush backdropBrush, bool darkBase = false)
        {
            var grid = new Grid();
            var corner = new CornerRadius(radius);

            if (darkBase)
            {
                // Readability base under very clear tints (menu / widgets).
                grid.Children.Add(new Border
                {
                    CornerRadius = corner,
                    Background = Frozen(Color.FromArgb(150, 18, 20, 26))
                });
            }
            if (backdropBrush != null)
            {
                grid.Children.Add(new Border
                {
                    CornerRadius = corner,
                    Background = backdropBrush
                });
            }
            grid.Children.Add(new Border
            {
                CornerRadius = corner,
                Background = style.Fill
            });
            if (style.Specular)
            {
                grid.Children.Add(new Border
                {
                    CornerRadius = corner,
                    Background = SpecularBrush(),
                    IsHitTestVisible = false
                });
            }
            if (content != null) grid.Children.Add(content);

            var outer = new Border
            {
                CornerRadius = corner,
                BorderBrush = style.Rim,
                BorderThickness = new Thickness(style.RimThickness),
                Background = Brushes.Transparent,
                Child = grid
            };
            if (style.Shadow)
            {
                outer.Effect = new DropShadowEffect
                {
                    Color = Colors.Black,
                    Opacity = 0.45,
                    BlurRadius = 24,
                    ShadowDepth = 4,
                    Direction = 270
                };
            }
            return outer;
        }

        /// <summary>
        /// ImageBrush for one glass piece of a larger window, aligned so the
        /// captured backdrop lines up with the real screen behind the piece.
        /// pieceRect and windowSize are in window DIP coordinates.
        /// </summary>
        public static Brush BackdropBrushFor(ImageSource backdrop, Rect pieceRect, Size windowSize)
        {
            if (backdrop == null) return null;
            var brush = new ImageBrush(backdrop)
            {
                Stretch = Stretch.Fill,
                TileMode = TileMode.None,
                ViewportUnits = BrushMappingMode.Absolute,
                Viewport = new Rect(-pieceRect.X, -pieceRect.Y, windowSize.Width, windowSize.Height)
            };
            return brush;
        }

        public static Brush BackdropBrushFull(ImageSource backdrop)
        {
            if (backdrop == null) return null;
            return new ImageBrush(backdrop) { Stretch = Stretch.Fill };
        }

        /// <summary>Mini preview fill for the Settings background cards.</summary>
        public static Brush PreviewBrush(BackgroundKind kind)
        {
            switch (kind)
            {
                case BackgroundKind.FrostedGlass:
                    return Vertical(Color.FromArgb(235, 225, 232, 240), Color.FromArgb(235, 190, 200, 215));
                case BackgroundKind.SolidBlack:
                    return Frozen(Color.FromRgb(10, 10, 10));
                case BackgroundKind.Midnight:
                    return Vertical(Color.FromRgb(16, 36, 78), Color.FromRgb(6, 13, 36));
                case BackgroundKind.AuroraGlass:
                    return Vertical(Color.FromArgb(255, 120, 200, 190), Color.FromArgb(255, 90, 130, 220));
                default:
                    return Vertical(Color.FromRgb(45, 45, 48), Color.FromRgb(12, 12, 14));
            }
        }

        /// <summary>Color dot shown next to each background in the menu.</summary>
        public static Color DotColor(BackgroundKind kind)
        {
            switch (kind)
            {
                case BackgroundKind.FrostedGlass: return Color.FromRgb(235, 240, 245);
                case BackgroundKind.SolidBlack: return Color.FromRgb(20, 20, 20);
                case BackgroundKind.Midnight: return Color.FromRgb(35, 70, 160);
                case BackgroundKind.AuroraGlass: return Color.FromRgb(140, 230, 220);
                default: return Color.FromRgb(70, 70, 75);
            }
        }

        public static string DisplayName(BackgroundKind kind)
        {
            switch (kind)
            {
                case BackgroundKind.FrostedGlass: return "Frosted Glass";
                case BackgroundKind.SolidBlack: return "Solid Black";
                case BackgroundKind.Midnight: return "Midnight";
                case BackgroundKind.AuroraGlass: return "Aurora Glass";
                default: return "Liquid Glass";
            }
        }

        public static string DisplayName(TaskbarShape shape)
        {
            return shape == TaskbarShape.CenteredPill ? "Centered Pill" : "Floating Full Width";
        }

        public static TextBlock Text(string text, double size, Brush brush, bool semibold = false)
        {
            return new TextBlock
            {
                Text = text ?? "",
                FontFamily = Font,
                FontSize = size,
                Foreground = brush ?? TextPrimary,
                FontWeight = semibold ? FontWeights.SemiBold : FontWeights.Normal,
                TextTrimming = TextTrimming.CharacterEllipsis
            };
        }

        // ---- helpers -----------------------------------------------------

        private static int DownFactor(int designFactor, double blurStrength)
        {
            if (blurStrength <= 0.01) return 0;
            int f = (int)Math.Round(designFactor * blurStrength);
            return f < 2 ? 2 : (f > 16 ? 16 : f);
        }

        private static Color A(double alpha01, byte r, byte g, byte b, double opacityMultiplier)
        {
            double a = Clamp(alpha01 * opacityMultiplier, 0, 1);
            return Color.FromArgb((byte)Math.Round(a * 255), r, g, b);
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return lo;
            return v < lo ? lo : (v > hi ? hi : v);
        }

        public static Brush Frozen(Color color)
        {
            var b = new SolidColorBrush(color);
            b.Freeze();
            return b;
        }

        public static Brush Vertical(Color top, Color bottom)
        {
            var b = new LinearGradientBrush(top, bottom, new Point(0, 0), new Point(0, 1));
            b.Freeze();
            return b;
        }

        private static Brush Vertical3(Color top, Color mid, Color bottom)
        {
            var b = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            b.GradientStops.Add(new GradientStop(top, 0));
            b.GradientStops.Add(new GradientStop(mid, 0.5));
            b.GradientStops.Add(new GradientStop(bottom, 1));
            b.Freeze();
            return b;
        }

        private static Brush SpecularBrush()
        {
            var b = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1)
            };
            b.GradientStops.Add(new GradientStop(Color.FromArgb(36, 255, 255, 255), 0));
            b.GradientStops.Add(new GradientStop(Color.FromArgb(0, 255, 255, 255), 0.38));
            b.Freeze();
            return b;
        }
    }
}
