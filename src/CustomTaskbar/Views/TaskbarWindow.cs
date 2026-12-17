using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CustomTaskbar
{
    /// <summary>
    /// One taskbar window on one screen. Both locked shapes
    /// (FloatingFullWidth / CenteredPill three pieces), real pinned+running
    /// app tiles, tray status, clock, weather, auto-hide, right-click menu.
    /// Code-only WPF, absolute Canvas layout for exact design geometry.
    /// </summary>
    public sealed class TaskbarWindow : Window
    {
        public event EventHandler SettingsRequested;
        public event EventHandler CloseRequested;
        public event EventHandler SettingsChangedExternally;

        private Settings _settings;
        private readonly SettingsStore _store;
        private readonly System.Windows.Forms.Screen _screen;
        private readonly bool _isPrimary;

        private readonly Canvas _root = new Canvas();
        private readonly TranslateTransform _rootTransform = new TranslateTransform();
        private readonly Border _revealStrip = new Border();
        private readonly List<TextBlock> _clockTexts = new List<TextBlock>();
        private readonly List<TextBlock> _dateTexts = new List<TextBlock>();

        private double _dpiScale = 1.0;
        private Rect _screenDip;
        private ImageSource _backdrop;
        private bool _recapturePending;

        private List<AppEntry> _entries = new List<AppEntry>();
        private int? _battery;
        private bool _charging;
        private int? _volume;
        private bool _muted;
        private bool? _wifi;
        private WeatherInfo _weather;
        private bool _weatherFetching;
        private string _signature = null;

        private TaskbarShape _appliedShape;
        private bool _hidden;
        private bool _shutdown;
        private Window _tileMenu;
        private Window _tileCatcher;

        private readonly DispatcherTimer _pollTimer = new DispatcherTimer();
        private readonly DispatcherTimer _clockTimer = new DispatcherTimer();
        private readonly DispatcherTimer _weatherTimer = new DispatcherTimer();
        private readonly DispatcherTimer _hideTimer = new DispatcherTimer();

        public TaskbarWindow(Settings settings, SettingsStore store,
            System.Windows.Forms.Screen screen, bool isPrimary)
        {
            _settings = settings ?? new Settings();
            _settings.Normalize();
            _store = store;
            _screen = screen ?? System.Windows.Forms.Screen.PrimaryScreen;
            _isPrimary = isPrimary;
            _appliedShape = _settings.Shape;

            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = false;
            Topmost = true;
            ResizeMode = ResizeMode.NoResize;
            ShowActivated = false;
            Title = "Custom Taskbar";

            _root.RenderTransform = _rootTransform;
            _revealStrip.Background = new SolidColorBrush(Color.FromArgb(1, 0, 0, 0));
            _revealStrip.IsHitTestVisible = false;
            _revealStrip.MouseEnter += (s, e) => Reveal();
            var host = new Grid();
            host.Children.Add(_root);
            host.Children.Add(_revealStrip);
            Content = host;

            MouseEnter += (s, e) => Reveal();
            MouseLeave += (s, e) => ScheduleHide(600);
            MouseRightButtonUp += OnBarRightClick;

            // Create the HWND (without showing) so DPI + AppBar + the
            // pre-show backdrop capture all work before Program Shows us.
            var helper = new WindowInteropHelper(this);
            helper.EnsureHandle();
            MakeNoActivate(helper.Handle);
            _dpiScale = GetScreenDpiScale();
            PositionWindow();
            CaptureBackdrop();
            RefreshApps(force: true);
            RegisterAppBar();
            ApplyWindowsTaskbarVisibility();

            _pollTimer.Interval = TimeSpan.FromMilliseconds(700);
            _pollTimer.Tick += (s, e) => RefreshApps(force: false);
            _pollTimer.Start();

            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            _clockTimer.Tick += (s, e) => UpdateClock();
            _clockTimer.Start();
            UpdateClock();

            _weatherTimer.Interval = TimeSpan.FromMinutes(30);
            _weatherTimer.Tick += (s, e) => FetchWeather();
            _weatherTimer.Start();
            if (_settings.ShowWeather) FetchWeather();

            _hideTimer.Tick += (s, e) => { _hideTimer.Stop(); TryHide(); };
            if (_settings.AutoHide) ScheduleHide(1200);
        }

        // =================================================================
        // Public contract
        // =================================================================

        public void ApplySettings(Settings settings)
        {
            try
            {
                if (_shutdown) return;
                bool shapeChanged = settings != null && settings.Shape != _appliedShape;
                bool weatherWasOn = _settings.ShowWeather;
                double oldLat = _settings.WeatherLatitude, oldLon = _settings.WeatherLongitude;
                _settings = settings ?? _settings;
                _settings.Normalize();
                _appliedShape = _settings.Shape;

                PositionWindow();
                RegisterAppBar();
                ApplyWindowsTaskbarVisibility();
                RefreshState();
                _signature = ComputeSignature();
                RecaptureAndBuild(animateShape: shapeChanged && _settings.Animations);

                if (_settings.ShowWeather &&
                    (!weatherWasOn || oldLat != _settings.WeatherLatitude ||
                     oldLon != _settings.WeatherLongitude || _weather == null))
                    FetchWeather();
                if (!_settings.ShowWeather && _weather != null)
                {
                    _weather = null;
                    BuildLayout();
                }

                if (_settings.AutoHide) ScheduleHide(900);
                else Reveal();
            }
            catch (Exception ex) { Logger.Error("ApplySettings failed", ex); }
        }

        public void RefreshApps()
        {
            RefreshApps(force: false);
        }

        public void ShutdownBar()
        {
            if (_shutdown) return;
            _shutdown = true;
            try { _pollTimer.Stop(); } catch { }
            try { _clockTimer.Stop(); } catch { }
            try { _weatherTimer.Stop(); } catch { }
            try { _hideTimer.Stop(); } catch { }
            CloseTileMenu();
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd != IntPtr.Zero) AppBarService.Unregister(hwnd);
            }
            catch (Exception ex) { Logger.Error("AppBar unregister failed", ex); }
            try { Close(); } catch { }
        }

        // =================================================================
        // Positioning / AppBar / backdrop
        // =================================================================

        private double BarY => _settings.Position == BarPosition.Bottom
            ? GlassTheme.BarHeadroom
            : _settings.FloatMargin;

        private double WindowHeight =>
            GlassTheme.BarHeadroom + _settings.BarHeight + _settings.FloatMargin;

        private void PositionWindow()
        {
            var b = _screen.Bounds; // physical pixels
            _screenDip = new Rect(b.X / _dpiScale, b.Y / _dpiScale,
                b.Width / _dpiScale, b.Height / _dpiScale);
            Width = _screenDip.Width;
            Height = WindowHeight;
            Left = _screenDip.X;
            Top = _settings.Position == BarPosition.Bottom
                ? _screenDip.Bottom - Height
                : _screenDip.Y;
            _root.Width = Width;
            _root.Height = Height;
            _revealStrip.Height = 4;
            _revealStrip.VerticalAlignment = _settings.Position == BarPosition.Bottom
                ? VerticalAlignment.Bottom
                : VerticalAlignment.Top;
            if (_hidden) _rootTransform.Y = HiddenOffset();
        }

        private void RegisterAppBar()
        {
            try
            {
                var hwnd = new WindowInteropHelper(this).Handle;
                if (hwnd == IntPtr.Zero) return;
                double reserveDip = _settings.AutoHide
                    ? 2
                    : _settings.BarHeight + _settings.FloatMargin;
                int heightPx = (int)Math.Round(reserveDip * _dpiScale);
                AppBarService.Register(hwnd, _settings.Position, heightPx);
            }
            catch (Exception ex) { Logger.Error("AppBar register failed", ex); }
        }

        private void ApplyWindowsTaskbarVisibility()
        {
            try
            {
                if (_settings.HideWindowsTaskbar) AppBarService.HideWindowsTaskbar();
                else if (_isPrimary) AppBarService.RestoreWindowsTaskbar();
            }
            catch (Exception ex) { Logger.Error("Windows taskbar visibility failed", ex); }
        }

        private string _backdropKey = null;

        private string BackdropKey()
        {
            return Left + "," + Top + "," + Width + "," + Height + "|" +
                   _settings.Background + "|" + _settings.BlurStrength;
        }

        private void CaptureBackdrop()
        {
            _backdropKey = BackdropKey();
            var style = GlassTheme.GetStyle(_settings);
            if (style.BlurDownFactor <= 0)
            {
                _backdrop = null;
                return;
            }
            try
            {
                _backdrop = BackdropService.CaptureBlur(
                    new Rect(Left, Top, Width, Height), _dpiScale, style.BlurDownFactor);
            }
            catch (Exception ex)
            {
                Logger.Error("Backdrop capture failed", ex);
                _backdrop = null;
            }
        }

        /// <summary>
        /// Re-capture the backdrop without photographing ourselves: fade the
        /// window out for one frame, capture, rebuild, fade back.
        /// </summary>
        private void RecaptureAndBuild(bool animateShape)
        {
            // Only re-capture when the window geometry or background recipe
            // actually changed — avoids a flicker on unrelated live edits
            // (icon size, spacing, toggles…) from Settings.
            if (_backdropKey == BackdropKey())
            {
                BuildLayout();
                if (animateShape) AnimateShapeIn();
                return;
            }
            var style = GlassTheme.GetStyle(_settings);
            if (style.BlurDownFactor <= 0 || !IsVisible)
            {
                CaptureBackdrop();
                BuildLayout();
                if (animateShape) AnimateShapeIn();
                return;
            }
            if (_recapturePending) { BuildLayout(); return; }
            _recapturePending = true;
            Opacity = 0;
            Dispatcher.BeginInvoke(DispatcherPriority.Background, new Action(() =>
            {
                try
                {
                    CaptureBackdrop();
                    BuildLayout();
                }
                finally
                {
                    _recapturePending = false;
                    Opacity = 1;
                    if (animateShape) AnimateShapeIn();
                }
            }));
        }

        private void AnimateShapeIn()
        {
            if (_hidden || !_settings.Animations) return;
            double target = _rootTransform.Y;
            double from = target + (_settings.Position == BarPosition.Bottom ? 14 : -14);
            _rootTransform.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(from, target, TimeSpan.FromMilliseconds(240))
                {
                    EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                });
            _root.BeginAnimation(OpacityProperty,
                new DoubleAnimation(0.2, 1, TimeSpan.FromMilliseconds(220)));
        }

        // =================================================================
        // State polling (apps + status) with diff
        // =================================================================

        private void RefreshApps(bool force)
        {
            try
            {
                if (_shutdown) return;
                RefreshState();
                string sig = ComputeSignature();
                if (force || sig != _signature)
                {
                    _signature = sig;
                    BuildLayout();
                    UpdateClock();
                }
            }
            catch (Exception ex) { Logger.Error("RefreshApps failed", ex); }
        }

        private void RefreshState()
        {
            try
            {
                var running = RunningAppsService.GetRunningApps() ?? new List<RunningAppInfo>();
                _entries = AppMerge.Merge(
                    _settings.PinnedApps ?? new List<PinnedApp>(), running);
            }
            catch (Exception ex)
            {
                Logger.Error("GetRunningApps failed", ex);
                _entries = AppMerge.Merge(_settings.PinnedApps ?? new List<PinnedApp>(),
                    new List<RunningAppInfo>());
            }
            try { _battery = SystemStatusService.BatteryPercent(); } catch { _battery = null; }
            try { _charging = _battery.HasValue && SystemStatusService.IsCharging(); } catch { _charging = false; }
            try { _volume = SystemStatusService.VolumePercent(); } catch { _volume = null; }
            try { _muted = _volume.HasValue && SystemStatusService.IsMuted(); } catch { _muted = false; }
            try { _wifi = SystemStatusService.WifiConnected(); } catch { _wifi = null; }
        }

        private string ComputeSignature()
        {
            var sb = new System.Text.StringBuilder();
            sb.Append(_settings.Shape).Append('|').Append(_settings.Background)
              .Append('|').Append(_settings.Alignment).Append('|')
              .Append(_settings.BarHeight).Append('|').Append(_settings.IconSize)
              .Append('|').Append(_settings.IconSpacing).Append('|')
              .Append(_settings.CornerRadius).Append('|').Append(_settings.FloatMargin)
              .Append('|').Append(_settings.ShowWeather).Append('|')
              .Append(_battery).Append(_charging).Append(_volume).Append(_muted).Append(_wifi)
              .Append('|').Append(_weather != null ? _weather.TempC + _weather.Description : "-");
            foreach (var e in _entries)
            {
                sb.Append('|').Append(e.Key).Append(':').Append(e.Name)
                  .Append(e.IsRunning ? "R" : "-").Append(e.IsActive ? "A" : "-")
                  .Append(e.IsPinned ? "P" : "-");
            }
            return sb.ToString();
        }

        private async void FetchWeather()
        {
            if (_weatherFetching || !_settings.ShowWeather || _shutdown) return;
            _weatherFetching = true;
            try
            {
                var info = await WeatherService.FetchAsync(
                    _settings.WeatherLatitude, _settings.WeatherLongitude);
                if (_shutdown) return;
                _weather = info; // null hides the segment — never fake weather
                _signature = null;
                RefreshApps(force: true);
            }
            catch (Exception ex)
            {
                Logger.Error("Weather fetch failed", ex);
                _weather = null;
            }
            finally { _weatherFetching = false; }
        }

        // =================================================================
        // Layout
        // =================================================================

        private void BuildLayout()
        {
            try
            {
                _root.Children.Clear();
                _clockTexts.Clear();
                _dateTexts.Clear();

                var style = GlassTheme.GetStyle(_settings);
                double margin = _settings.FloatMargin;
                double radius = _settings.CornerRadius;
                double barH = _settings.BarHeight;
                var windowSize = new Size(Width, Height);

                var appsRow = BuildAppsRow();
                var trayRow = BuildTrayRow();
                var weatherSeg = (_settings.ShowWeather && _weather != null)
                    ? BuildWeatherSegment()
                    : null;

                if (_settings.Shape == TaskbarShape.FloatingFullWidth)
                {
                    var rect = new Rect(margin, BarY, Math.Max(200, Width - margin * 2), barH);
                    var grid = new Grid { Margin = new Thickness(12, 0, 12, 0) };
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                    grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                    if (weatherSeg != null)
                    {
                        weatherSeg.VerticalAlignment = VerticalAlignment.Center;
                        Grid.SetColumn(weatherSeg, 0);
                        grid.Children.Add(weatherSeg);
                    }
                    appsRow.VerticalAlignment = VerticalAlignment.Center;
                    appsRow.HorizontalAlignment = _settings.Alignment == BarAlignment.Left
                        ? HorizontalAlignment.Left
                        : HorizontalAlignment.Center;
                    Grid.SetColumn(appsRow, 1);
                    grid.Children.Add(appsRow);

                    trayRow.VerticalAlignment = VerticalAlignment.Center;
                    trayRow.HorizontalAlignment = HorizontalAlignment.Right;
                    Grid.SetColumn(trayRow, 2);
                    grid.Children.Add(trayRow);

                    AddPiece(style, radius, rect, grid, windowSize);
                }
                else // CenteredPill — three floating pieces
                {
                    double centerW = MeasureWidth(appsRow) + 24;
                    double rightW = MeasureWidth(trayRow) + 24;
                    double leftW = weatherSeg != null ? MeasureWidth(weatherSeg) + 24 : 0;

                    double leftX = margin;
                    double rightX = Width - margin - rightW;
                    double centerX = (Width - centerW) / 2;
                    double minX = leftW > 0 ? leftX + leftW + 8 : margin;
                    double maxX = rightX - centerW - 8;
                    if (maxX >= minX) centerX = Clamp(centerX, minX, maxX);

                    if (weatherSeg != null)
                    {
                        weatherSeg.HorizontalAlignment = HorizontalAlignment.Center;
                        weatherSeg.VerticalAlignment = VerticalAlignment.Center;
                        AddPiece(style, radius, new Rect(leftX, BarY, leftW, barH),
                            weatherSeg, windowSize);
                    }
                    appsRow.HorizontalAlignment = HorizontalAlignment.Center;
                    appsRow.VerticalAlignment = VerticalAlignment.Center;
                    AddPiece(style, radius, new Rect(centerX, BarY, centerW, barH),
                        appsRow, windowSize);
                    trayRow.HorizontalAlignment = HorizontalAlignment.Center;
                    trayRow.VerticalAlignment = VerticalAlignment.Center;
                    AddPiece(style, radius, new Rect(rightX, BarY, rightW, barH),
                        trayRow, windowSize);
                }
            }
            catch (Exception ex) { Logger.Error("BuildLayout failed", ex); }
        }

        private void AddPiece(GlassTheme.GlassStyle style, double radius, Rect rect,
            UIElement content, Size windowSize)
        {
            var backdrop = GlassTheme.BackdropBrushFor(_backdrop, rect, windowSize);
            var piece = GlassTheme.CreateGlassBorder(style, radius, content, backdrop);
            piece.Width = rect.Width;
            piece.Height = rect.Height;
            Canvas.SetLeft(piece, rect.X);
            Canvas.SetTop(piece, rect.Y);
            _root.Children.Add(piece);
        }

        private static double MeasureWidth(UIElement element)
        {
            element.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
            return element.DesiredSize.Width;
        }

        // ---- apps row ---------------------------------------------------

        private StackPanel BuildAppsRow()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(BuildStartTile());
            row.Children.Add(BuildSearchTile());
            foreach (var entry in _entries)
                row.Children.Add(BuildAppTile(entry));
            // Spacing: gap between tiles (design 8), none after the last.
            for (int i = 0; i < row.Children.Count - 1; i++)
            {
                var child = (FrameworkElement)row.Children[i];
                child.Margin = new Thickness(0, 0, _settings.IconSpacing, 0);
            }
            return row;
        }

        private Border TileShell(UIElement content, string tooltip, bool isActive)
        {
            double size = _settings.IconSize;
            var tile = new Border
            {
                Width = size,
                Height = size,
                CornerRadius = new CornerRadius(Math.Min(10, size / 3)),
                Background = isActive
                    ? GlassTheme.Frozen(Color.FromArgb(41, 255, 255, 255)) // white 16%
                    : Brushes.Transparent,
                Child = content,
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                RenderTransform = new TranslateTransform()
            };
            ToolTipService.SetInitialShowDelay(tile, 600);
            var baseBg = tile.Background;
            tile.MouseEnter += (s, e) =>
            {
                tile.Background = GlassTheme.Frozen(Color.FromArgb(51, 255, 255, 255)); // white 20%
                if (_settings.Animations)
                    ((TranslateTransform)tile.RenderTransform).BeginAnimation(
                        TranslateTransform.YProperty,
                        new DoubleAnimation(-2, TimeSpan.FromMilliseconds(120)));
            };
            tile.MouseLeave += (s, e) =>
            {
                tile.Background = baseBg;
                if (_settings.Animations)
                    ((TranslateTransform)tile.RenderTransform).BeginAnimation(
                        TranslateTransform.YProperty,
                        new DoubleAnimation(0, TimeSpan.FromMilliseconds(120)));
            };
            return tile;
        }

        private Border BuildAppTile(AppEntry entry)
        {
            var grid = new Grid();
            double iconSize = Math.Round(_settings.IconSize * 0.68);
            ImageSource icon = null;
            try { icon = IconService.GetIcon(entry.ExePath, 64); }
            catch (Exception ex) { Logger.Error("GetIcon failed for " + entry.ExePath, ex); }

            if (icon != null)
            {
                var img = new Image
                {
                    Source = icon,
                    Width = iconSize,
                    Height = iconSize,
                    Stretch = Stretch.Uniform,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(0, 0, 0, 5)
                };
                RenderOptions.SetBitmapScalingMode(img, BitmapScalingMode.HighQuality);
                grid.Children.Add(img);
            }
            else
            {
                string letter = string.IsNullOrWhiteSpace(entry.Name)
                    ? "?"
                    : entry.Name.Trim().Substring(0, 1).ToUpperInvariant();
                var t = GlassTheme.Text(letter, iconSize * 0.62, GlassTheme.TextPrimary, semibold: true);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                t.Margin = new Thickness(0, 0, 0, 5);
                grid.Children.Add(t);
            }

            if (entry.IsRunning)
            {
                var dot = new Border
                {
                    Width = entry.IsActive ? 14 : 5,
                    Height = 4,
                    CornerRadius = new CornerRadius(2),
                    Background = entry.IsActive
                        ? GlassTheme.TextPrimary
                        : GlassTheme.Frozen(Color.FromArgb(179, 255, 255, 255)),
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Bottom,
                    Margin = new Thickness(0, 0, 0, 3)
                };
                grid.Children.Add(dot);
            }

            var tile = TileShell(grid, entry.Name, entry.IsActive);
            var captured = entry;
            tile.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                OnTileClick(captured);
            };
            tile.MouseRightButtonUp += (s, e) =>
            {
                e.Handled = true;
                ShowTileMenu(captured, tile);
            };
            return tile;
        }

        private void OnTileClick(AppEntry entry)
        {
            try
            {
                if (entry.IsRunning)
                    RunningAppsService.FocusOrMinimize(entry.WindowHandles[0]);
                else if (entry.Pin != null)
                    RunningAppsService.Launch(entry.Pin);
                // Reflect the change quickly instead of waiting for the poll.
                var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                t.Tick += (s, e) => { t.Stop(); RefreshApps(force: false); };
                t.Start();
            }
            catch (Exception ex) { Logger.Error("Tile click failed", ex); }
        }

        private Border BuildStartTile()
        {
            // Windows logo, drawn as vector squares (white, per design).
            var canvas = new Canvas { Width = 24, Height = 24 };
            double sq = 11, gap = 2;
            for (int r = 0; r < 2; r++)
            for (int c = 0; c < 2; c++)
            {
                var rect = new Border
                {
                    Width = sq,
                    Height = sq,
                    CornerRadius = new CornerRadius(1.5),
                    Background = GlassTheme.Frozen(Color.FromArgb(
                        (byte)(r == 0 && c == 0 ? 255 : 225), 255, 255, 255))
                };
                Canvas.SetLeft(rect, c * (sq + gap));
                Canvas.SetTop(rect, r * (sq + gap));
                canvas.Children.Add(rect);
            }
            canvas.HorizontalAlignment = HorizontalAlignment.Center;
            canvas.VerticalAlignment = VerticalAlignment.Center;
            var tile = TileShell(canvas, "Start", false);
            tile.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                Safe(() => ShellService.OpenStart());
            };
            return tile;
        }

        private Border BuildSearchTile()
        {
            var path = new Path
            {
                Data = Geometry.Parse(
                    "M10,3 A7,7 0 1 0 10,17 A7,7 0 1 0 10,3 M15.5,15.5 L21,21"),
                Stroke = GlassTheme.TextPrimary,
                StrokeThickness = 2,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                Fill = Brushes.Transparent,
                Width = 24,
                Height = 24,
                HorizontalAlignment = HorizontalAlignment.Center,
                VerticalAlignment = VerticalAlignment.Center
            };
            var tile = TileShell(path, "Search", false);
            tile.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                Safe(() => ShellService.OpenSearch());
            };
            return tile;
        }

        // ---- tray + clock ------------------------------------------------

        private StackPanel BuildTrayRow()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };

            if (_wifi.HasValue)
                row.Children.Add(TraySegment(WifiGlyph(_wifi.Value),
                    _wifi.Value ? "Wi-Fi connected" : "Wi-Fi disconnected"));
            if (_volume.HasValue)
                row.Children.Add(TraySegment(VolumeGlyph(_volume.Value, _muted),
                    _muted ? "Muted" : "Volume " + _volume.Value + "%"));
            if (_battery.HasValue)
            {
                var seg = new StackPanel { Orientation = Orientation.Horizontal };
                seg.Children.Add(BatteryGlyph(_battery.Value, _charging));
                var pct = GlassTheme.Text(_battery.Value + "%", 12, GlassTheme.TextPrimary);
                pct.VerticalAlignment = VerticalAlignment.Center;
                pct.Margin = new Thickness(5, 0, 0, 0);
                seg.Children.Add(pct);
                row.Children.Add(TraySegment(seg,
                    "Battery " + _battery.Value + "%" + (_charging ? " (charging)" : "")));
            }

            // Clock (real, updates every second). Text is set now so pill
            // width measurement uses the real string, not an empty one.
            string timeText, dateText;
            ClockStrings(out timeText, out dateText);
            var clockStack = new StackPanel { Margin = new Thickness(8, 0, 2, 0) };
            var time = GlassTheme.Text(timeText, 13.5, GlassTheme.TextPrimary, semibold: true);
            time.HorizontalAlignment = HorizontalAlignment.Right;
            time.MinWidth = 76;
            time.TextAlignment = TextAlignment.Right;
            var date = GlassTheme.Text(dateText, 11, GlassTheme.TextSecondary);
            date.HorizontalAlignment = HorizontalAlignment.Right;
            date.TextAlignment = TextAlignment.Right;
            clockStack.Children.Add(time);
            clockStack.Children.Add(date);
            _clockTexts.Add(time);
            _dateTexts.Add(date);

            var clockSeg = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Padding = new Thickness(8, 4, 8, 4),
                Child = clockStack,
                Cursor = Cursors.Hand,
                ToolTip = "Calendar and notifications"
            };
            HoverHighlight(clockSeg);
            clockSeg.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                Safe(() => ShellService.OpenCalendar());
            };
            row.Children.Add(clockSeg);
            return row;
        }

        private Border TraySegment(UIElement content, string tooltip)
        {
            var seg = new Border
            {
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Padding = new Thickness(7, 6, 7, 6),
                Child = content,
                Cursor = Cursors.Hand,
                ToolTip = tooltip,
                VerticalAlignment = VerticalAlignment.Center
            };
            HoverHighlight(seg);
            seg.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                Safe(() => ShellService.OpenQuickSettings());
            };
            return seg;
        }

        private static void HoverHighlight(Border border)
        {
            border.MouseEnter += (s, e) =>
                border.Background = GlassTheme.Frozen(Color.FromArgb(41, 255, 255, 255));
            border.MouseLeave += (s, e) => border.Background = Brushes.Transparent;
        }

        private void ClockStrings(out string time, out string date)
        {
            var now = DateTime.Now;
            time = now.ToString(_settings.Clock24Hour ? "HH:mm" : "h:mm tt",
                CultureInfo.CurrentCulture);
            date = now.ToString("ddd, MMM d", CultureInfo.CurrentCulture);
        }

        private void UpdateClock()
        {
            try
            {
                string time, date;
                ClockStrings(out time, out date);
                foreach (var t in _clockTexts) t.Text = time;
                foreach (var t in _dateTexts) t.Text = date;
            }
            catch { }
        }

        // ---- weather segment ----------------------------------------------

        private Border BuildWeatherSegment()
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var glyph = (FrameworkElement)WeatherGlyph(_weather.Code);
            glyph.VerticalAlignment = VerticalAlignment.Center;
            row.Children.Add(glyph);

            var stack = new StackPanel { Margin = new Thickness(9, 0, 4, 0) };
            var temp = GlassTheme.Text(
                Math.Round(_weather.TempC).ToString(CultureInfo.InvariantCulture) + "°C",
                15, GlassTheme.TextPrimary, semibold: true);
            stack.Children.Add(temp);
            string detail = _weather.Description ?? "";
            if (!string.IsNullOrWhiteSpace(_settings.WeatherCity))
                detail = string.IsNullOrWhiteSpace(detail)
                    ? _settings.WeatherCity
                    : detail + " · " + _settings.WeatherCity;
            var sub = GlassTheme.Text(detail, 11, GlassTheme.TextSecondary);
            sub.MaxWidth = 140;
            stack.Children.Add(sub);
            row.Children.Add(stack);

            var seg = new Border
            {
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                Padding = new Thickness(8, 5, 8, 5),
                Child = row,
                Cursor = Cursors.Hand,
                ToolTip = "Widgets"
            };
            HoverHighlight(seg);
            seg.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                Safe(() => WidgetsPanel.Show(this, _settings));
            };
            return seg;
        }

        // ---- vector glyphs -------------------------------------------------

        private static Path Glyph(string geometry, double size = 20, double thickness = 1.7)
        {
            return new Path
            {
                Data = Geometry.Parse(geometry),
                Stroke = GlassTheme.TextPrimary,
                StrokeThickness = thickness,
                StrokeStartLineCap = PenLineCap.Round,
                StrokeEndLineCap = PenLineCap.Round,
                StrokeLineJoin = PenLineJoin.Round,
                Fill = Brushes.Transparent,
                Width = size,
                Height = size,
                VerticalAlignment = VerticalAlignment.Center
            };
        }

        private static UIElement WifiGlyph(bool connected)
        {
            var canvas = new Canvas { Width = 20, Height = 20 };
            var arcs = Glyph(
                "M2.5,8.5 A11,11 0 0 1 17.5,8.5 M5.5,12 A7,7 0 0 1 14.5,12 M8.5,15.2 A3,3 0 0 1 11.5,15.2",
                20, 1.8);
            if (!connected) arcs.Opacity = 0.45;
            canvas.Children.Add(arcs);
            var dot = new Ellipse
            {
                Width = 3, Height = 3, Fill = GlassTheme.TextPrimary,
                Opacity = connected ? 1 : 0.45
            };
            Canvas.SetLeft(dot, 8.5);
            Canvas.SetTop(dot, 16.5);
            canvas.Children.Add(dot);
            if (!connected)
            {
                var slash = Glyph("M3,3 L17,17", 20, 1.8);
                canvas.Children.Add(slash);
            }
            return canvas;
        }

        private static UIElement VolumeGlyph(int percent, bool muted)
        {
            var canvas = new Canvas { Width = 20, Height = 20 };
            var speaker = new Path
            {
                Data = Geometry.Parse("M3,8 L7,8 L12,4 L12,16 L7,12 L3,12 Z"),
                Fill = GlassTheme.TextPrimary,
                Stroke = GlassTheme.TextPrimary,
                StrokeThickness = 1.2,
                StrokeLineJoin = PenLineJoin.Round,
                Width = 20,
                Height = 20
            };
            canvas.Children.Add(speaker);
            if (muted || percent <= 0)
            {
                canvas.Children.Add(Glyph("M14.5,7.5 L18.5,12.5 M18.5,7.5 L14.5,12.5", 20, 1.7));
            }
            else
            {
                string waves = percent > 50
                    ? "M14.5,7 A4.5,4.5 0 0 1 14.5,13 M16.8,4.8 A8,8 0 0 1 16.8,15.2"
                    : "M14.5,7 A4.5,4.5 0 0 1 14.5,13";
                canvas.Children.Add(Glyph(waves, 20, 1.7));
            }
            return canvas;
        }

        private static UIElement BatteryGlyph(int percent, bool charging)
        {
            var canvas = new Canvas
            {
                Width = 28, Height = 16,
                VerticalAlignment = VerticalAlignment.Center
            };
            var shell = new Border
            {
                Width = 24, Height = 13,
                CornerRadius = new CornerRadius(4),
                BorderBrush = GlassTheme.TextSecondary,
                BorderThickness = new Thickness(1.2),
                Background = Brushes.Transparent
            };
            Canvas.SetLeft(shell, 0);
            Canvas.SetTop(shell, 1.5);
            canvas.Children.Add(shell);
            double fillW = Math.Max(0, Math.Min(1, percent / 100.0)) * 19;
            if (fillW > 0.5)
            {
                var fill = new Border
                {
                    Width = fillW, Height = 8,
                    CornerRadius = new CornerRadius(2),
                    Background = percent <= 20 && !charging
                        ? GlassTheme.Frozen(Color.FromRgb(255, 90, 90))
                        : GlassTheme.Frozen(Color.FromRgb(80, 220, 120))
                };
                Canvas.SetLeft(fill, 2.5);
                Canvas.SetTop(fill, 4);
                canvas.Children.Add(fill);
            }
            var nub = new Border
            {
                Width = 3, Height = 6,
                CornerRadius = new CornerRadius(1.5),
                Background = GlassTheme.TextSecondary
            };
            Canvas.SetLeft(nub, 25);
            Canvas.SetTop(nub, 5);
            canvas.Children.Add(nub);
            if (charging)
            {
                var bolt = new Path
                {
                    Data = Geometry.Parse("M13,1 L8,9 L11.5,9 L10,15 L16,7 L12.5,7 Z"),
                    Fill = GlassTheme.Frozen(Color.FromRgb(255, 210, 60)),
                    Width = 28, Height = 16
                };
                canvas.Children.Add(bolt);
            }
            return canvas;
        }

        private static UIElement WeatherGlyph(int code)
        {
            // WMO weather codes from Open-Meteo.
            if (code <= 1) // clear
                return Glyph(
                    "M13,7 A6,6 0 1 0 13,19 A6,6 0 1 0 13,7 " +
                    "M13,1 L13,3.5 M13,22.5 L13,25 M1,13 L3.5,13 M22.5,13 L25,13 " +
                    "M4.5,4.5 L6.2,6.2 M19.8,19.8 L21.5,21.5 M21.5,4.5 L19.8,6.2 M6.2,19.8 L4.5,21.5",
                    26, 1.8);
            if (code == 2 || code == 3 || code == 45 || code == 48) // cloudy / fog
                return Glyph(
                    "M7,20 L19,20 A4.5,4.5 0 0 0 19,11 A7,7 0 0 0 5.5,12.5 A4,4 0 0 0 7,20 Z",
                    26, 1.8);
            if ((code >= 71 && code <= 77) || code == 85 || code == 86) // snow
                return Glyph(
                    "M7,15 L19,15 A4.5,4.5 0 0 0 19,6 A7,7 0 0 0 5.5,7.5 A4,4 0 0 0 7,15 Z " +
                    "M8,19 L8,21 M13,19 L13,21 M18,19 L18,21", 26, 1.8);
            if (code >= 95) // thunder
                return Glyph(
                    "M7,14 L19,14 A4.5,4.5 0 0 0 19,5 A7,7 0 0 0 5.5,6.5 A4,4 0 0 0 7,14 Z " +
                    "M13,15 L10,21 L13,21 L11,26", 26, 1.8);
            // rain / drizzle / showers
            return Glyph(
                "M7,15 L19,15 A4.5,4.5 0 0 0 19,6 A7,7 0 0 0 5.5,7.5 A4,4 0 0 0 7,15 Z " +
                "M8,18.5 L7,22 M13,18.5 L12,22 M18,18.5 L17,22", 26, 1.8);
        }

        // =================================================================
        // Right-click menus
        // =================================================================

        private void OnBarRightClick(object sender, MouseButtonEventArgs e)
        {
            try
            {
                e.Handled = true;
                var p = e.GetPosition(this);
                var screenPoint = new Point(Left + p.X, Top + p.Y);
                var cb = new MenuCallbacks
                {
                    OnShape = shape =>
                    {
                        _settings.Shape = shape;
                        SaveSettings();
                        ApplySettings(_settings);
                        Raise(SettingsChangedExternally);
                    },
                    OnBackground = kind =>
                    {
                        _settings.Background = kind;
                        SaveSettings();
                        ApplySettings(_settings);
                        Raise(SettingsChangedExternally);
                    },
                    OnWidgets = () => WidgetsPanel.Show(this, _settings),
                    OnSettings = () => Raise(SettingsRequested),
                    OnTaskManager = () => ShellService.OpenTaskManager(),
                    OnAutoHide = on =>
                    {
                        _settings.AutoHide = on;
                        SaveSettings();
                        ApplySettings(_settings);
                        Raise(SettingsChangedExternally);
                    },
                    OnClose = () => Raise(CloseRequested)
                };
                GlassContextMenu.Show(this, screenPoint, _settings, cb);
            }
            catch (Exception ex) { Logger.Error("Bar right-click failed", ex); }
        }

        private void ShowTileMenu(AppEntry entry, FrameworkElement tile)
        {
            try
            {
                CloseTileMenu();
                var panel = new StackPanel { Margin = new Thickness(6) };
                panel.Children.Add(TileMenuRow(
                    entry.IsPinned ? "Unpin from taskbar" : "Pin to taskbar",
                    false, () => TogglePin(entry)));
                if (entry.IsRunning)
                {
                    panel.Children.Add(TileMenuRow("Close window", true, () =>
                    {
                        foreach (var h in entry.WindowHandles)
                            Safe(() => RunningAppsService.CloseWindow(h));
                        var t = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
                        t.Tick += (s, e) => { t.Stop(); RefreshApps(force: false); };
                        t.Start();
                    }));
                }

                const double menuW = 220;
                double menuH = 12 + panel.Children.Count * 34;
                Point tileScreenPx = tile.PointToScreen(new Point(0, 0));
                double tileX = tileScreenPx.X / _dpiScale;
                double tileY = tileScreenPx.Y / _dpiScale;
                double x = Clamp(tileX + tile.ActualWidth / 2 - menuW / 2,
                    _screenDip.Left + 8, _screenDip.Right - menuW - 8);
                double y = _settings.Position == BarPosition.Bottom
                    ? tileY - menuH - 10
                    : tileY + tile.ActualHeight + 10;

                var style = GlassTheme.GetMenuStyle(_settings);
                ImageSource backdrop = null;
                if (style.BlurDownFactor > 0)
                {
                    try
                    {
                        backdrop = BackdropService.CaptureBlur(
                            new Rect(x, y, menuW, menuH), _dpiScale, style.BlurDownFactor);
                    }
                    catch (Exception ex) { Logger.Error("Tile menu backdrop failed", ex); }
                }
                var border = GlassTheme.CreateGlassBorder(style, 15, panel,
                    GlassTheme.BackdropBrushFull(backdrop), darkBase: true);

                _tileMenu = GlassPopup.MakeWindow(menuW, menuH);
                _tileMenu.Left = x;
                _tileMenu.Top = y;
                _tileMenu.Content = border;
                _tileMenu.KeyDown += (s, e) => { if (e.Key == Key.Escape) CloseTileMenu(); };
                _tileCatcher = GlassPopup.MakeCatcher(CloseTileMenu);
                _tileCatcher.Show();
                _tileMenu.Show();
                _tileMenu.Activate();
            }
            catch (Exception ex) { Logger.Error("Tile menu failed", ex); }
        }

        private Border TileMenuRow(string label, bool danger, Action onClick)
        {
            var text = GlassTheme.Text(label, 13.5,
                danger ? GlassTheme.SoftRed : GlassTheme.TextPrimary);
            text.VerticalAlignment = VerticalAlignment.Center;
            text.Margin = new Thickness(10, 0, 10, 0);
            var inner = new Border
            {
                CornerRadius = new CornerRadius(9),
                Background = Brushes.Transparent,
                Margin = new Thickness(0, 1, 0, 1),
                Child = text
            };
            var row = new Border
            {
                Height = 34,
                Background = Brushes.Transparent,
                Child = inner,
                Cursor = Cursors.Hand
            };
            row.MouseEnter += (s, e) =>
                inner.Background = GlassTheme.Frozen(Color.FromArgb(51, 255, 255, 255));
            row.MouseLeave += (s, e) => inner.Background = Brushes.Transparent;
            row.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                CloseTileMenu();
                Safe(onClick);
            };
            return row;
        }

        private void CloseTileMenu()
        {
            try { if (_tileMenu != null) _tileMenu.Close(); } catch { }
            try { if (_tileCatcher != null) _tileCatcher.Close(); } catch { }
            _tileMenu = null;
            _tileCatcher = null;
        }

        private void TogglePin(AppEntry entry)
        {
            try
            {
                if (_settings.PinnedApps == null)
                    _settings.PinnedApps = new List<PinnedApp>();
                if (entry.IsPinned)
                {
                    _settings.PinnedApps.RemoveAll(p =>
                        string.Equals(p.Key, entry.Pin.Key, StringComparison.OrdinalIgnoreCase));
                }
                else
                {
                    _settings.PinnedApps.Add(new PinnedApp
                    {
                        Name = entry.Name,
                        Path = entry.ExePath
                    });
                }
                SaveSettings();
                _signature = null;
                RefreshApps(force: true);
                Raise(SettingsChangedExternally);
            }
            catch (Exception ex) { Logger.Error("TogglePin failed", ex); }
        }

        // =================================================================
        // Auto-hide
        // =================================================================

        private double HiddenOffset()
        {
            double travel = _settings.BarHeight + _settings.FloatMargin - 2; // 2px strip stays
            return _settings.Position == BarPosition.Bottom ? travel : -travel;
        }

        private void Reveal()
        {
            _hideTimer.Stop();
            if (!_hidden) return;
            _hidden = false;
            _revealStrip.IsHitTestVisible = false;
            SlideTo(0);
        }

        private void ScheduleHide(int delayMs)
        {
            if (!_settings.AutoHide || _shutdown) return;
            _hideTimer.Stop();
            _hideTimer.Interval = TimeSpan.FromMilliseconds(delayMs);
            _hideTimer.Start();
        }

        private void TryHide()
        {
            if (!_settings.AutoHide || _shutdown || _hidden) return;
            // Never hide under an open menu/panel or while hovered.
            if (IsMouseOver || GlassContextMenu.IsOpen || WidgetsPanel.IsOpen ||
                _tileMenu != null)
            {
                ScheduleHide(500);
                return;
            }
            _hidden = true;
            _revealStrip.IsHitTestVisible = true;
            SlideTo(HiddenOffset());
        }

        private void SlideTo(double offset)
        {
            if (_settings.Animations)
            {
                _rootTransform.BeginAnimation(TranslateTransform.YProperty,
                    new DoubleAnimation(offset, TimeSpan.FromMilliseconds(240))
                    {
                        EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut }
                    });
            }
            else
            {
                _rootTransform.BeginAnimation(TranslateTransform.YProperty, null);
                _rootTransform.Y = offset;
            }
        }

        // =================================================================
        // Helpers
        // =================================================================

        private void SaveSettings()
        {
            try { if (_store != null) _store.Save(_settings); }
            catch (Exception ex) { Logger.Error("SaveSettings failed", ex); }
        }

        private void Raise(EventHandler handler)
        {
            try { if (handler != null) handler(this, EventArgs.Empty); }
            catch (Exception ex) { Logger.Error("Event handler failed", ex); }
        }

        private static void Safe(Action action)
        {
            try { if (action != null) action(); }
            catch (Exception ex) { Logger.Error("Action failed", ex); }
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (hi < lo) return lo;
            return v < lo ? lo : (v > hi ? hi : v);
        }

        // ---- DPI -----------------------------------------------------------

        private double GetScreenDpiScale()
        {
            try
            {
                var b = _screen.Bounds;
                var center = new NativePoint
                {
                    X = b.X + b.Width / 2,
                    Y = b.Y + b.Height / 2
                };
                IntPtr monitor = MonitorFromPoint(center, 2 /* NEAREST */);
                if (monitor != IntPtr.Zero)
                {
                    uint dpiX, dpiY;
                    if (GetDpiForMonitor(monitor, 0 /* EFFECTIVE */, out dpiX, out dpiY) == 0
                        && dpiX > 0)
                        return dpiX / 96.0;
                }
            }
            catch (Exception ex) { Logger.Error("GetDpiForMonitor failed", ex); }
            try
            {
                double scale = VisualTreeHelper.GetDpi(this).DpiScaleX;
                if (scale > 0) return scale;
            }
            catch { }
            return 1.0;
        }

        [StructLayout(LayoutKind.Sequential)]
        private struct NativePoint { public int X; public int Y; }

        [DllImport("user32.dll")]
        private static extern IntPtr MonitorFromPoint(NativePoint pt, uint flags);

        [DllImport("shcore.dll")]
        private static extern int GetDpiForMonitor(IntPtr hMonitor, int dpiType,
            out uint dpiX, out uint dpiY);

        /// <summary>
        /// WS_EX_NOACTIVATE + WS_EX_TOOLWINDOW: clicking the bar never
        /// steals focus from the app the user is about to focus/minimize,
        /// and the bar stays out of Alt-Tab.
        /// </summary>
        private static void MakeNoActivate(IntPtr hwnd)
        {
            try
            {
                if (hwnd == IntPtr.Zero) return;
                const int GWL_EXSTYLE = -20;
                const long WS_EX_TOOLWINDOW = 0x00000080L;
                const long WS_EX_NOACTIVATE = 0x08000000L;
                long style = GetWindowLongPtr(hwnd, GWL_EXSTYLE).ToInt64();
                SetWindowLongPtr(hwnd, GWL_EXSTYLE,
                    new IntPtr(style | WS_EX_TOOLWINDOW | WS_EX_NOACTIVATE));
            }
            catch (Exception ex) { Logger.Error("MakeNoActivate failed", ex); }
        }

        [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
        private static extern IntPtr GetWindowLongPtr(IntPtr hWnd, int nIndex);

        [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
        private static extern IntPtr SetWindowLongPtr(IntPtr hWnd, int nIndex, IntPtr dwNewLong);
    }
}
