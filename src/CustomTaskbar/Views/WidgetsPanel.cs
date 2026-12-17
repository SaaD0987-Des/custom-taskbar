using System;
using System.Globalization;
using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace CustomTaskbar
{
    /// <summary>
    /// Glass widgets panel above the bar: real clock/date, current-month
    /// calendar with today highlighted, real battery status when present,
    /// and real Open-Meteo weather when enabled. Closes on outside
    /// click / Esc. No fake data — unavailable sections are hidden.
    /// </summary>
    public static class WidgetsPanel
    {
        private static Window _panel;
        private static Window _catcher;
        private static DispatcherTimer _clockTimer;

        internal static bool IsOpen => _panel != null;

        public static void Show(Window owner, Settings settings)
        {
            try
            {
                Close();
                if (settings == null) return;

                const double width = 380;
                var content = BuildContent(settings, out TextBlock clockText,
                    out TextBlock dateText, out StackPanel weatherHost);
                content.Measure(new Size(width - 40, double.PositiveInfinity));
                double height = Math.Min(640, content.DesiredSize.Height + 40);

                double x = owner != null ? owner.Left + 12 : 24;
                double y;
                if (owner != null && settings.Position == BarPosition.Bottom)
                    y = owner.Top + GlassTheme.BarHeadroom - height - 10;
                else if (owner != null)
                    y = owner.Top + settings.FloatMargin + settings.BarHeight + 10;
                else
                    y = 24;
                x = Clamp(x, SystemParameters.VirtualScreenLeft + 8,
                    SystemParameters.VirtualScreenLeft + SystemParameters.VirtualScreenWidth - width - 8);
                y = Clamp(y, SystemParameters.VirtualScreenTop + 8,
                    SystemParameters.VirtualScreenTop + SystemParameters.VirtualScreenHeight - height - 8);

                var style = GlassTheme.GetMenuStyle(settings);
                ImageSource backdrop = null;
                if (style.BlurDownFactor > 0)
                {
                    try
                    {
                        double dpi = owner != null ? VisualTreeHelper.GetDpi(owner).DpiScaleX : 1.0;
                        backdrop = BackdropService.CaptureBlur(
                            new Rect(x, y, width, height), dpi, style.BlurDownFactor);
                    }
                    catch (Exception ex) { Logger.Error("Widgets backdrop failed", ex); }
                }

                var border = GlassTheme.CreateGlassBorder(style, 18, content,
                    GlassTheme.BackdropBrushFull(backdrop), darkBase: true);

                _panel = GlassPopup.MakeWindow(width, height);
                _panel.Left = x;
                _panel.Top = y;
                _panel.Content = border;
                _panel.KeyDown += (s, e) => { if (e.Key == Key.Escape) Close(); };

                _catcher = GlassPopup.MakeCatcher(Close);
                _catcher.Show();
                _panel.Show();
                _panel.Activate();

                UpdateClock(settings, clockText, dateText);
                _clockTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(1) };
                _clockTimer.Tick += (s, e) => UpdateClock(settings, clockText, dateText);
                _clockTimer.Start();

                if (settings.ShowWeather && weatherHost != null)
                    LoadWeatherAsync(settings, weatherHost);
            }
            catch (Exception ex) { Logger.Error("WidgetsPanel.Show failed", ex); }
        }

        public static void Close()
        {
            try { if (_clockTimer != null) _clockTimer.Stop(); } catch { }
            _clockTimer = null;
            try { if (_panel != null) _panel.Close(); } catch { }
            try { if (_catcher != null) _catcher.Close(); } catch { }
            _panel = null;
            _catcher = null;
        }

        private static StackPanel BuildContent(Settings settings,
            out TextBlock clockText, out TextBlock dateText, out StackPanel weatherHost)
        {
            var root = new StackPanel { Margin = new Thickness(20, 18, 20, 18) };

            clockText = GlassTheme.Text("", 44, GlassTheme.TextPrimary, semibold: true);
            root.Children.Add(clockText);
            dateText = GlassTheme.Text("", 14, GlassTheme.TextSecondary);
            dateText.Margin = new Thickness(2, 0, 0, 14);
            root.Children.Add(dateText);

            root.Children.Add(BuildCalendar());

            // Battery — only when the machine really has one.
            try
            {
                int? battery = SystemStatusService.BatteryPercent();
                if (battery.HasValue)
                {
                    bool charging = SystemStatusService.IsCharging();
                    var row = new StackPanel
                    {
                        Orientation = Orientation.Horizontal,
                        Margin = new Thickness(2, 16, 0, 0)
                    };
                    row.Children.Add(BatteryGlyph(battery.Value));
                    var label = GlassTheme.Text(
                        battery.Value + "%" + (charging ? " · Charging" : " · On battery"),
                        14, GlassTheme.TextPrimary);
                    label.Margin = new Thickness(10, 0, 0, 0);
                    label.VerticalAlignment = VerticalAlignment.Center;
                    row.Children.Add(label);
                    root.Children.Add(row);
                }
            }
            catch (Exception ex) { Logger.Error("Widgets battery failed", ex); }

            weatherHost = null;
            if (settings.ShowWeather)
            {
                weatherHost = new StackPanel { Margin = new Thickness(2, 14, 0, 0) };
                root.Children.Add(weatherHost);
            }
            return root;
        }

        private static Grid BuildCalendar()
        {
            var now = DateTime.Now;
            var grid = new Grid();
            for (int i = 0; i < 7; i++)
                grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });

            var title = GlassTheme.Text(
                now.ToString("MMMM yyyy", CultureInfo.CurrentCulture), 15,
                GlassTheme.TextPrimary, semibold: true);
            title.Margin = new Thickness(2, 0, 0, 8);
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            Grid.SetRow(title, 0);
            Grid.SetColumnSpan(title, 7);
            grid.Children.Add(title);

            string[] days = { "Su", "Mo", "Tu", "We", "Th", "Fr", "Sa" };
            grid.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });
            for (int i = 0; i < 7; i++)
            {
                var h = GlassTheme.Text(days[i], 11, GlassTheme.TextMuted, semibold: true);
                h.HorizontalAlignment = HorizontalAlignment.Center;
                h.Margin = new Thickness(0, 0, 0, 4);
                Grid.SetRow(h, 1);
                Grid.SetColumn(h, i);
                grid.Children.Add(h);
            }

            var first = new DateTime(now.Year, now.Month, 1);
            int startCol = (int)first.DayOfWeek; // Sunday = 0
            int daysInMonth = DateTime.DaysInMonth(now.Year, now.Month);
            int rows = (startCol + daysInMonth + 6) / 7;
            for (int r = 0; r < rows; r++)
                grid.RowDefinitions.Add(new RowDefinition { Height = new GridLength(36) });

            for (int day = 1; day <= daysInMonth; day++)
            {
                int idx = startCol + day - 1;
                int row = 2 + idx / 7;
                int col = idx % 7;
                bool isToday = day == now.Day;
                var cell = new Border
                {
                    Width = 32,
                    Height = 32,
                    CornerRadius = new CornerRadius(16),
                    Background = isToday
                        ? GlassTheme.Frozen(Color.FromRgb(10, 132, 255))
                        : Brushes.Transparent,
                    HorizontalAlignment = HorizontalAlignment.Center,
                    VerticalAlignment = VerticalAlignment.Center
                };
                var t = GlassTheme.Text(day.ToString(CultureInfo.InvariantCulture), 13,
                    GlassTheme.TextPrimary, semibold: isToday);
                t.HorizontalAlignment = HorizontalAlignment.Center;
                t.VerticalAlignment = VerticalAlignment.Center;
                cell.Child = t;
                Grid.SetRow(cell, row);
                Grid.SetColumn(cell, col);
                grid.Children.Add(cell);
            }
            return grid;
        }

        private static UIElement BatteryGlyph(int percent)
        {
            var canvas = new Canvas { Width = 30, Height = 16, VerticalAlignment = VerticalAlignment.Center };
            var shell = new Border
            {
                Width = 26,
                Height = 14,
                CornerRadius = new CornerRadius(4),
                BorderBrush = GlassTheme.TextSecondary,
                BorderThickness = new Thickness(1.2),
                Background = Brushes.Transparent
            };
            Canvas.SetLeft(shell, 0);
            Canvas.SetTop(shell, 1);
            canvas.Children.Add(shell);
            double fillW = Math.Max(0, Math.Min(1, percent / 100.0)) * 21;
            if (fillW > 0.5)
            {
                var fill = new Border
                {
                    Width = fillW,
                    Height = 9,
                    CornerRadius = new CornerRadius(2),
                    Background = percent <= 20
                        ? GlassTheme.Frozen(Color.FromRgb(255, 90, 90))
                        : GlassTheme.Frozen(Color.FromRgb(80, 220, 120))
                };
                Canvas.SetLeft(fill, 2.5);
                Canvas.SetTop(fill, 3.5);
                canvas.Children.Add(fill);
            }
            var nub = new Border
            {
                Width = 3,
                Height = 7,
                CornerRadius = new CornerRadius(1.5),
                Background = GlassTheme.TextSecondary
            };
            Canvas.SetLeft(nub, 27);
            Canvas.SetTop(nub, 4.5);
            canvas.Children.Add(nub);
            return canvas;
        }

        private static void UpdateClock(Settings settings, TextBlock clock, TextBlock date)
        {
            try
            {
                var now = DateTime.Now;
                clock.Text = now.ToString(settings.Clock24Hour ? "HH:mm" : "h:mm tt",
                    CultureInfo.CurrentCulture);
                date.Text = now.ToString("dddd, MMMM d, yyyy", CultureInfo.CurrentCulture);
            }
            catch { }
        }

        private static async void LoadWeatherAsync(Settings settings, StackPanel host)
        {
            try
            {
                WeatherInfo info = await WeatherService.FetchAsync(
                    settings.WeatherLatitude, settings.WeatherLongitude);
                if (info == null || _panel == null) return; // hide on failure
                host.Children.Clear();
                var temp = GlassTheme.Text(
                    Math.Round(info.TempC).ToString(CultureInfo.InvariantCulture) + "°C",
                    28, GlassTheme.TextPrimary, semibold: true);
                host.Children.Add(temp);
                string detail = info.Description ?? "";
                if (!string.IsNullOrWhiteSpace(settings.WeatherCity))
                    detail = string.IsNullOrWhiteSpace(detail)
                        ? settings.WeatherCity
                        : detail + " · " + settings.WeatherCity;
                if (!string.IsNullOrWhiteSpace(detail))
                    host.Children.Add(GlassTheme.Text(detail, 13, GlassTheme.TextSecondary));
            }
            catch (Exception ex) { Logger.Error("Widgets weather failed", ex); }
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (hi < lo) return lo;
            return v < lo ? lo : (v > hi ? hi : v);
        }
    }
}
