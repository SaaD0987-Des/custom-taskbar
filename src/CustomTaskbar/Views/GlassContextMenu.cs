using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;

namespace CustomTaskbar
{
    /// <summary>Callbacks the bar wires into the right-click menu.</summary>
    public sealed class MenuCallbacks
    {
        public Action<TaskbarShape> OnShape;
        public Action<BackgroundKind> OnBackground;
        public Action OnWidgets;
        public Action OnSettings;
        public Action OnTaskManager;
        public Action<bool> OnAutoHide;
        public Action OnClose;
    }

    /// <summary>
    /// The locked-design right-click menu: 260 wide, radius 15, transparent
    /// glass over a real backdrop-blur capture, 34px rows with thin vector
    /// outline icons, hover inset white 20% radius 9, hairline dividers,
    /// Shape/Background sub-menus flying right with checkmarks.
    /// </summary>
    public static class GlassContextMenu
    {
        private const double MenuWidth = 260;
        private const double SubWidth = 232;
        private const double RowHeight = 34;
        private const double DividerHeight = 9;
        private const double Pad = 6;

        private static MenuHost _current;

        internal static bool IsOpen => _current != null;

        public static void Show(Window owner, Point screenPointDip, Settings settings, MenuCallbacks cb)
        {
            try
            {
                CloseCurrent();
                if (settings == null || cb == null) return;
                _current = new MenuHost(owner, screenPointDip, settings, cb);
                _current.Open();
            }
            catch (Exception ex) { Logger.Error("GlassContextMenu.Show failed", ex); }
        }

        public static void CloseCurrent()
        {
            try { if (_current != null) _current.CloseAll(); } catch { }
            _current = null;
        }

        // =================================================================
        private sealed class MenuHost
        {
            private readonly Window _owner;
            private readonly Settings _settings;
            private readonly MenuCallbacks _cb;
            private Window _catcher;
            private Window _menu;
            private Window _sub;
            private bool _closed;

            public MenuHost(Window owner, Point point, Settings settings, MenuCallbacks cb)
            {
                _owner = owner;
                _settings = settings;
                _cb = cb;
                Build(point);
            }

            private double MenuHeight => Pad * 2 + RowHeight * 7 + DividerHeight * 2;

            private void Build(Point point)
            {
                var panel = new StackPanel { Margin = new Thickness(Pad) };
                panel.Children.Add(ParentRow("Shape", IconShape(), () => OpenSub(true, 0)));
                panel.Children.Add(ParentRow("Background", IconBackground(), () => OpenSub(false, 1)));
                panel.Children.Add(Divider());
                panel.Children.Add(ActionRow("Widgets…", IconWidgets(), () => Fire(_cb.OnWidgets)));
                panel.Children.Add(ActionRow("Taskbar settings", IconGear(), () => Fire(_cb.OnSettings)));
                panel.Children.Add(ActionRow("Task Manager", IconPulse(), () => Fire(_cb.OnTaskManager)));
                panel.Children.Add(Divider());
                panel.Children.Add(AutoHideRow());
                panel.Children.Add(ActionRow("Close taskbar", IconClose(), () => Fire(_cb.OnClose), danger: true));

                // Position: above the bar (below it when the bar is on top).
                double x = point.X;
                double y;
                if (_owner != null && _settings.Position == BarPosition.Bottom)
                    y = _owner.Top + GlassTheme.BarHeadroom - MenuHeight - 8;
                else if (_owner != null)
                    y = _owner.Top + _settings.FloatMargin + _settings.BarHeight + 8;
                else
                    y = point.Y - MenuHeight - 8;

                x = Clamp(x, SystemParameters.VirtualScreenLeft + 8,
                    SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - MenuWidth - 8);
                y = Clamp(y, SystemParameters.VirtualScreenTop + 8,
                    SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - MenuHeight - 8);

                var style = GlassTheme.GetMenuStyle(_settings);
                ImageSource backdrop = Capture(new Rect(x, y, MenuWidth, MenuHeight), style);
                var border = GlassTheme.CreateGlassBorder(style, 15, panel,
                    GlassTheme.BackdropBrushFull(backdrop), darkBase: true);

                _menu = GlassPopup.MakeWindow(MenuWidth, MenuHeight);
                _menu.Left = x;
                _menu.Top = y;
                _menu.Content = border;
                _menu.KeyDown += (s, e) => { if (e.Key == Key.Escape) CloseAll(); };
            }

            public void Open()
            {
                _catcher = GlassPopup.MakeCatcher(CloseAll);
                _catcher.Show();
                _menu.Show();
                _menu.Activate();
            }

            public void CloseAll()
            {
                if (_closed) return;
                _closed = true;
                try { if (_sub != null) _sub.Close(); } catch { }
                try { if (_menu != null) _menu.Close(); } catch { }
                try { if (_catcher != null) _catcher.Close(); } catch { }
                if (ReferenceEquals(_current, this)) _current = null;
            }

            private void Fire(Action action)
            {
                CloseAll();
                try { if (action != null) action(); }
                catch (Exception ex) { Logger.Error("Menu action failed", ex); }
            }

            private ImageSource Capture(Rect rect, GlassTheme.GlassStyle style)
            {
                if (style.BlurDownFactor <= 0) return null;
                try
                {
                    double dpi = _owner != null ? VisualTreeHelper.GetDpi(_owner).DpiScaleX : 1.0;
                    return BackdropService.CaptureBlur(rect, dpi, style.BlurDownFactor);
                }
                catch (Exception ex)
                {
                    Logger.Error("Menu backdrop capture failed", ex);
                    return null;
                }
            }

            // ---- sub-menus ----------------------------------------------

            private void OpenSub(bool isShape, int rowIndex)
            {
                try
                {
                    CloseSub();
                    var panel = new StackPanel { Margin = new Thickness(Pad) };
                    if (isShape)
                    {
                        foreach (TaskbarShape shape in Enum.GetValues(typeof(TaskbarShape)))
                        {
                            var captured = shape;
                            panel.Children.Add(SubRow(GlassTheme.DisplayName(shape),
                                _settings.Shape == shape, null,
                                () => { CloseAll(); Safe(() => _cb.OnShape(captured)); }));
                        }
                    }
                    else
                    {
                        foreach (BackgroundKind kind in Enum.GetValues(typeof(BackgroundKind)))
                        {
                            var captured = kind;
                            panel.Children.Add(SubRow(GlassTheme.DisplayName(kind),
                                _settings.Background == kind, GlassTheme.DotColor(kind),
                                () => { CloseAll(); Safe(() => _cb.OnBackground(captured)); }));
                        }
                    }

                    int count = panel.Children.Count;
                    double subHeight = Pad * 2 + RowHeight * count;
                    double x = _menu.Left + MenuWidth + 6;
                    if (x + SubWidth > SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - 8)
                        x = _menu.Left - SubWidth - 6; // fly left when no room
                    double y = _menu.Top + Pad + rowIndex * RowHeight - Pad;
                    y = Clamp(y, SystemParameters.VirtualScreenTop + 8,
                        SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - subHeight - 8);

                    var style = GlassTheme.GetMenuStyle(_settings);
                    ImageSource backdrop = Capture(new Rect(x, y, SubWidth, subHeight), style);
                    var border = GlassTheme.CreateGlassBorder(style, 15, panel,
                        GlassTheme.BackdropBrushFull(backdrop), darkBase: true);

                    _sub = GlassPopup.MakeWindow(SubWidth, subHeight);
                    _sub.Left = x;
                    _sub.Top = y;
                    _sub.Content = border;
                    _sub.KeyDown += (s, e) => { if (e.Key == Key.Escape) CloseAll(); };
                    _sub.Show();
                }
                catch (Exception ex) { Logger.Error("Sub-menu failed", ex); }
            }

            private void CloseSub()
            {
                try { if (_sub != null) _sub.Close(); } catch { }
                _sub = null;
            }

            private static void Safe(Action a)
            {
                try { if (a != null) a(); }
                catch (Exception ex) { Logger.Error("Menu callback failed", ex); }
            }

            // ---- rows ----------------------------------------------------

            private Border RowShell(UIElement content, Action onClick, Action onHover)
            {
                var inner = new Border
                {
                    CornerRadius = new CornerRadius(9),
                    Background = Brushes.Transparent,
                    Margin = new Thickness(0, 1, 0, 1),
                    Child = content
                };
                var row = new Border
                {
                    Height = RowHeight,
                    Background = Brushes.Transparent, // hit-testable
                    Child = inner,
                    Cursor = Cursors.Hand
                };
                row.MouseEnter += (s, e) =>
                {
                    inner.Background = GlassTheme.Frozen(Color.FromArgb(51, 255, 255, 255)); // white 20%
                    if (onHover != null) onHover();
                };
                row.MouseLeave += (s, e) => inner.Background = Brushes.Transparent;
                if (onClick != null)
                    row.MouseLeftButtonUp += (s, e) => { e.Handled = true; onClick(); };
                return row;
            }

            private Grid RowGrid(UIElement icon, string label, UIElement right, bool danger)
            {
                var grid = new Grid { Margin = new Thickness(10, 0, 10, 0) };
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(28) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                if (icon != null)
                {
                    icon.SetValue(Grid.ColumnProperty, 0);
                    grid.Children.Add(icon);
                }
                var text = GlassTheme.Text(label, 13.5,
                    danger ? GlassTheme.SoftRed : GlassTheme.TextPrimary);
                text.VerticalAlignment = VerticalAlignment.Center;
                text.SetValue(Grid.ColumnProperty, 1);
                grid.Children.Add(text);
                if (right != null)
                {
                    right.SetValue(Grid.ColumnProperty, 2);
                    grid.Children.Add(right);
                }
                return grid;
            }

            private Border ParentRow(string label, UIElement icon, Action openSub)
            {
                var chevron = GlassTheme.Text("›", 16, GlassTheme.TextSecondary);
                chevron.VerticalAlignment = VerticalAlignment.Center;
                return RowShell(RowGrid(icon, label, chevron, false), openSub, openSub);
            }

            private Border ActionRow(string label, UIElement icon, Action onClick, bool danger = false)
            {
                // Hovering a plain row closes any open sub-menu.
                return RowShell(RowGrid(icon, label, null, danger), onClick, CloseSub);
            }

            private Border AutoHideRow()
            {
                var toggle = TogglePill(_settings.AutoHide);
                toggle.VerticalAlignment = VerticalAlignment.Center;
                return RowShell(RowGrid(IconEye(), "Auto-hide", toggle, false),
                    () => { bool next = !_settings.AutoHide; CloseAll(); Safe(() => _cb.OnAutoHide(next)); },
                    CloseSub);
            }

            private Border SubRow(string label, bool isCurrent, Color? dot, Action onClick)
            {
                UIElement left = null;
                if (dot.HasValue)
                {
                    left = new Ellipse
                    {
                        Width = 14,
                        Height = 14,
                        Fill = GlassTheme.Frozen(dot.Value),
                        Stroke = GlassTheme.Frozen(Color.FromArgb(90, 255, 255, 255)),
                        StrokeThickness = 1,
                        VerticalAlignment = VerticalAlignment.Center,
                        HorizontalAlignment = HorizontalAlignment.Left
                    };
                }
                UIElement right = null;
                if (isCurrent)
                {
                    var check = GlassTheme.Text("✓", 14, GlassTheme.TextPrimary, semibold: true);
                    check.VerticalAlignment = VerticalAlignment.Center;
                    right = check;
                }
                return RowShell(RowGrid(left, label, right, false), onClick, null);
            }

            private static Border Divider()
            {
                return new Border
                {
                    Height = DividerHeight,
                    Child = new Border
                    {
                        Height = 1,
                        Margin = new Thickness(10, 4, 10, 4),
                        Background = GlassTheme.Frozen(Color.FromArgb(38, 255, 255, 255))
                    }
                };
            }

            internal static Border TogglePill(bool on)
            {
                var track = new Border
                {
                    Width = 36,
                    Height = 20,
                    CornerRadius = new CornerRadius(10),
                    Background = on
                        ? GlassTheme.Frozen(Color.FromRgb(10, 132, 255))
                        : GlassTheme.Frozen(Color.FromArgb(70, 255, 255, 255))
                };
                var knob = new Ellipse
                {
                    Width = 16,
                    Height = 16,
                    Fill = Brushes.White,
                    Margin = new Thickness(on ? 18 : 2, 2, 0, 0),
                    HorizontalAlignment = HorizontalAlignment.Left
                };
                var grid = new Grid();
                grid.Children.Add(track);
                grid.Children.Add(knob);
                return new Border { Child = grid };
            }

            private static double Clamp(double v, double lo, double hi)
            {
                if (hi < lo) return lo;
                return v < lo ? lo : (v > hi ? hi : v);
            }

            // ---- thin vector outline icons (18x18) -----------------------

            private static Path IconPath(string geometry, Brush stroke = null)
            {
                return new Path
                {
                    Data = Geometry.Parse(geometry),
                    Stroke = stroke ?? GlassTheme.TextPrimary,
                    StrokeThickness = 1.5,
                    StrokeLineJoin = PenLineJoin.Round,
                    StrokeStartLineCap = PenLineCap.Round,
                    StrokeEndLineCap = PenLineCap.Round,
                    Fill = Brushes.Transparent,
                    Width = 18,
                    Height = 18,
                    VerticalAlignment = VerticalAlignment.Center,
                    HorizontalAlignment = HorizontalAlignment.Left
                };
            }

            private static UIElement IconShape() =>
                IconPath("M2,6 L16,6 L16,12 L2,12 Z M5,9 L13,9"); // bar outline
            private static UIElement IconBackground() =>
                IconPath("M2,3 L16,3 L16,15 L2,15 Z M2,12 L6,8 L9,11 L12,8 L16,12 M6,6.5 A1.2,1.2 0 1 0 6,6.4"); // image
            private static UIElement IconWidgets() =>
                IconPath("M2,2 L8,2 L8,8 L2,8 Z M10,2 L16,2 L16,8 L10,8 Z M2,10 L8,10 L8,16 L2,16 Z M10,10 L16,10 L16,16 L10,16 Z");
            private static UIElement IconGear() =>
                IconPath("M9,2 L9,4.5 M9,13.5 L9,16 M2,9 L4.5,9 M13.5,9 L16,9 M4,4 L5.8,5.8 M12.2,12.2 L14,14 M14,4 L12.2,5.8 M5.8,12.2 L4,14 M9,6 A3,3 0 1 0 9,12 A3,3 0 1 0 9,6");
            private static UIElement IconPulse() =>
                IconPath("M1,9 L5,9 L7,4 L10,14 L12,9 L17,9");
            private static UIElement IconEye() =>
                IconPath("M1,9 C4,4.5 14,4.5 17,9 C14,13.5 4,13.5 1,9 Z M9,6.5 A2.5,2.5 0 1 0 9,11.5 A2.5,2.5 0 1 0 9,6.5");
            private static UIElement IconClose() =>
                IconPath("M4,4 L14,14 M14,4 L4,14", GlassTheme.SoftRed);
        }
    }

    /// <summary>Shared borderless popup window + outside-click catcher.</summary>
    internal static class GlassPopup
    {
        public static Window MakeWindow(double width, double height)
        {
            return new Window
            {
                Width = width,
                Height = height,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                Background = Brushes.Transparent,
                ShowInTaskbar = false,
                Topmost = true,
                ResizeMode = ResizeMode.NoResize,
                ShowActivated = true
            };
        }

        /// <summary>
        /// Full-virtual-screen, almost-invisible window under a popup.
        /// Any click on it (i.e. outside the popup) closes the popup;
        /// Esc closes too.
        /// </summary>
        public static Window MakeCatcher(Action onOutside)
        {
            var catcher = new Window
            {
                Left = SystemParameters.VirtualScreenLeft,
                Top = SystemParameters.VirtualScreenTop,
                Width = SystemParameters.VirtualScreenWidth,
                Height = SystemParameters.VirtualScreenHeight,
                WindowStyle = WindowStyle.None,
                AllowsTransparency = true,
                // Alpha 1: invisible but still hit-testable.
                Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0)),
                ShowInTaskbar = false,
                Topmost = true,
                ResizeMode = ResizeMode.NoResize,
                ShowActivated = false
            };
            catcher.MouseDown += (s, e) => { if (onOutside != null) onOutside(); };
            catcher.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Escape && onOutside != null) onOutside();
            };
            return catcher;
        }
    }
}
