using System;
using System.Globalization;
using System.IO;
using System.Threading;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using Microsoft.Win32;

namespace CustomTaskbar
{
    /// <summary>
    /// Dark glass settings window (880x640). Every change mutates the shared
    /// Settings object, saves via the store, and calls onChanged so the bar
    /// updates live. Plain labels, lots of whitespace.
    /// </summary>
    public sealed class SettingsWindow : Window
    {
        private readonly Settings _settings;
        private readonly SettingsStore _store;
        private readonly Action<Settings> _onChanged;

        private readonly Border _contentHost = new Border();
        private readonly StackPanel _navPanel = new StackPanel();
        private string _section = "Taskbar";
        private bool _building;
        private readonly DispatcherTimer _commitTimer = new DispatcherTimer();

        // Update section state (survives section switches).
        private UpdateCheckResult _updateResult;
        private string _updateStatus = "";
        private bool _updateBusy;
        private double _downloadProgress = -1;
        private TextBlock _updateStatusText;
        private ProgressBar _downloadBar;

        private static readonly Brush CardBg = GlassTheme.Frozen(Color.FromArgb(18, 255, 255, 255));
        private static readonly Brush FieldBg = GlassTheme.Frozen(Color.FromArgb(26, 255, 255, 255));
        private static readonly Brush AccentBlue = GlassTheme.Frozen(Color.FromRgb(10, 132, 255));

        public SettingsWindow(Settings settings, SettingsStore store, Action<Settings> onChanged)
        {
            _settings = settings ?? new Settings();
            _settings.Normalize();
            _store = store;
            _onChanged = onChanged;

            Title = "Custom Taskbar Settings";
            Width = 880;
            Height = 640;
            MinWidth = 760;
            MinHeight = 520;
            WindowStyle = WindowStyle.None;
            AllowsTransparency = true;
            Background = Brushes.Transparent;
            ShowInTaskbar = true;
            ResizeMode = ResizeMode.CanResize;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;

            _commitTimer.Interval = TimeSpan.FromMilliseconds(140);
            _commitTimer.Tick += (s, e) => { _commitTimer.Stop(); Commit(); };

            Content = BuildShell();
            ShowSection("Taskbar");
        }

        // =================================================================
        // Shell / navigation
        // =================================================================

        private Border BuildShell()
        {
            var root = new Grid();
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(212) });
            root.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(56) });
            root.RowDefinitions.Add(new RowDefinition { Height = new GridLength(1, GridUnitType.Star) });

            // Header (drag area + window buttons)
            var header = new Grid { Background = Brushes.Transparent };
            var title = GlassTheme.Text("Custom Taskbar", 16, GlassTheme.TextPrimary, semibold: true);
            title.Margin = new Thickness(22, 0, 0, 0);
            title.VerticalAlignment = VerticalAlignment.Center;
            header.Children.Add(title);
            var buttons = new StackPanel
            {
                Orientation = Orientation.Horizontal,
                HorizontalAlignment = HorizontalAlignment.Right,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 14, 0)
            };
            buttons.Children.Add(WindowButton("—", () => WindowState = WindowState.Minimized));
            buttons.Children.Add(WindowButton("✕", Close));
            header.Children.Add(buttons);
            header.MouseLeftButtonDown += (s, e) =>
            {
                if (e.ClickCount == 1 && e.OriginalSource == header ||
                    e.OriginalSource == title)
                {
                    try { DragMove(); } catch { }
                }
            };
            Grid.SetRow(header, 0);
            Grid.SetColumnSpan(header, 2);
            root.Children.Add(header);

            // Left nav
            _navPanel.Margin = new Thickness(14, 6, 14, 14);
            string[] sections = { "Taskbar", "Appearance", "Apps", "System", "Update" };
            foreach (var name in sections)
                _navPanel.Children.Add(NavButton(name));
            var restore = MakeButton("Restore defaults", false);
            restore.Margin = new Thickness(0, 22, 0, 0);
            restore.Click += (s, e) => RestoreDefaults();
            _navPanel.Children.Add(restore);
            var restoreNote = GlassTheme.Text("Pinned apps are kept.", 11, GlassTheme.TextMuted);
            restoreNote.Margin = new Thickness(2, 8, 0, 0);
            restoreNote.TextWrapping = TextWrapping.Wrap;
            _navPanel.Children.Add(restoreNote);
            Grid.SetRow(_navPanel, 1);
            Grid.SetColumn(_navPanel, 0);
            root.Children.Add(_navPanel);

            _contentHost.Padding = new Thickness(30, 4, 34, 24);
            Grid.SetRow(_contentHost, 1);
            Grid.SetColumn(_contentHost, 1);
            root.Children.Add(_contentHost);

            var shell = new Border
            {
                CornerRadius = new CornerRadius(16),
                Background = GlassTheme.Vertical(
                    Color.FromArgb(246, 26, 27, 34), Color.FromArgb(246, 16, 16, 21)),
                BorderBrush = GlassTheme.Frozen(Color.FromArgb(46, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Child = root,
                Margin = new Thickness(10)
            };
            shell.Effect = new System.Windows.Media.Effects.DropShadowEffect
            {
                Color = Colors.Black, Opacity = 0.5, BlurRadius = 28, ShadowDepth = 6
            };
            return shell;
        }

        private Border WindowButton(string glyph, Action onClick)
        {
            var t = GlassTheme.Text(glyph, 13, GlassTheme.TextSecondary);
            t.HorizontalAlignment = HorizontalAlignment.Center;
            t.VerticalAlignment = VerticalAlignment.Center;
            var b = new Border
            {
                Width = 38, Height = 32,
                CornerRadius = new CornerRadius(8),
                Background = Brushes.Transparent,
                Child = t,
                Cursor = Cursors.Hand
            };
            b.MouseEnter += (s, e) => b.Background = FieldBg;
            b.MouseLeave += (s, e) => b.Background = Brushes.Transparent;
            b.MouseLeftButtonUp += (s, e) => { e.Handled = true; onClick(); };
            return b;
        }

        private Border NavButton(string name)
        {
            var t = GlassTheme.Text(name, 14, GlassTheme.TextPrimary);
            t.Margin = new Thickness(14, 0, 0, 0);
            t.VerticalAlignment = VerticalAlignment.Center;
            var b = new Border
            {
                Height = 42,
                CornerRadius = new CornerRadius(10),
                Background = Brushes.Transparent,
                Child = t,
                Cursor = Cursors.Hand,
                Margin = new Thickness(0, 0, 0, 4),
                Tag = name
            };
            b.MouseEnter += (s, e) =>
            {
                if (_section != name) b.Background = CardBg;
            };
            b.MouseLeave += (s, e) => RefreshNav();
            b.MouseLeftButtonUp += (s, e) => ShowSection(name);
            return b;
        }

        private void RefreshNav()
        {
            foreach (var child in _navPanel.Children)
            {
                var b = child as Border;
                if (b == null || !(b.Tag is string)) continue;
                bool selected = (string)b.Tag == _section;
                b.Background = selected
                    ? GlassTheme.Frozen(Color.FromArgb(46, 255, 255, 255))
                    : Brushes.Transparent;
            }
        }

        private void ShowSection(string name)
        {
            _section = name;
            RefreshNav();
            _building = true;
            try
            {
                StackPanel panel;
                switch (name)
                {
                    case "Appearance": panel = BuildAppearance(); break;
                    case "Apps": panel = BuildApps(); break;
                    case "System": panel = BuildSystem(); break;
                    case "Update": panel = BuildUpdate(); break;
                    default: panel = BuildTaskbar(); break;
                }
                _contentHost.Child = new ScrollViewer
                {
                    Content = panel,
                    VerticalScrollBarVisibility = ScrollBarVisibility.Auto,
                    HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled
                };
            }
            catch (Exception ex) { Logger.Error("Settings section failed: " + name, ex); }
            finally { _building = false; }
        }

        private void RebuildSection() => ShowSection(_section);

        // =================================================================
        // Sections
        // =================================================================

        private StackPanel BuildTaskbar()
        {
            var p = SectionPanel("Taskbar", "Shape, position and behaviour of the bar.");

            p.Children.Add(Row("Shape", "Floating full width, or three centered pieces.",
                Segmented(new[] { "Floating Full Width", "Centered Pill" },
                    (int)_settings.Shape,
                    i => { _settings.Shape = (TaskbarShape)i; Commit(); })));
            p.Children.Add(Row("Position", "Which screen edge the bar sits on.",
                Segmented(new[] { "Bottom", "Top" },
                    (int)_settings.Position,
                    i => { _settings.Position = (BarPosition)i; Commit(); })));
            p.Children.Add(Row("Alignment", "Where Start, Search and apps sit in full-width shape.",
                Segmented(new[] { "Center", "Left" },
                    (int)_settings.Alignment,
                    i => { _settings.Alignment = (BarAlignment)i; Commit(); })));
            p.Children.Add(Row("Auto-hide", "Slide away and reveal from the screen edge.",
                Toggle(() => _settings.AutoHide,
                    v => { _settings.AutoHide = v; Commit(); })));
            p.Children.Add(Row("Animations", "Hover lift, shape switch and auto-hide motion.",
                Toggle(() => _settings.Animations,
                    v => { _settings.Animations = v; Commit(); })));
            p.Children.Add(Row("Hide Windows taskbar",
                "Hide the built-in Windows taskbar while this bar runs. It comes back when you close the bar.",
                Toggle(() => _settings.HideWindowsTaskbar,
                    v => { _settings.HideWindowsTaskbar = v; Commit(); })));
            return p;
        }

        private StackPanel BuildAppearance()
        {
            var p = SectionPanel("Appearance", "Glass background and sizes. Changes apply live.");

            p.Children.Add(Label("Background"));
            var cards = new WrapPanel { Margin = new Thickness(0, 8, 0, 20) };
            foreach (BackgroundKind kind in Enum.GetValues(typeof(BackgroundKind)))
                cards.Children.Add(BackgroundCard(kind));
            p.Children.Add(cards);

            p.Children.Add(SliderRow("Bar height", 44, 96, _settings.BarHeight, 1, "0",
                v => _settings.BarHeight = v));
            p.Children.Add(SliderRow("Icon tile size", 28, 64, _settings.IconSize, 1, "0",
                v => _settings.IconSize = v));
            p.Children.Add(SliderRow("Icon spacing", 2, 24, _settings.IconSpacing, 1, "0",
                v => _settings.IconSpacing = v));
            p.Children.Add(SliderRow("Corner radius", 0, 32, _settings.CornerRadius, 1, "0",
                v => _settings.CornerRadius = v));
            p.Children.Add(SliderRow("Float margin", 0, 32, _settings.FloatMargin, 1, "0",
                v => _settings.FloatMargin = v));
            p.Children.Add(SliderRow("Background opacity", 0.3, 1.0, _settings.BackgroundOpacity, 0.05, "0.00",
                v => _settings.BackgroundOpacity = v));
            p.Children.Add(SliderRow("Blur strength", 0, 2.0, _settings.BlurStrength, 0.05, "0.00",
                v => _settings.BlurStrength = v));
            return p;
        }

        private Border BackgroundCard(BackgroundKind kind)
        {
            bool selected = _settings.Background == kind;
            var stack = new StackPanel();
            var preview = new Border
            {
                Height = 54,
                CornerRadius = new CornerRadius(10),
                Background = GlassTheme.PreviewBrush(kind),
                BorderBrush = GlassTheme.Frozen(Color.FromArgb(70, 255, 255, 255)),
                BorderThickness = new Thickness(1)
            };
            if (selected)
            {
                var check = GlassTheme.Text("✓", 15, GlassTheme.TextPrimary, semibold: true);
                check.HorizontalAlignment = HorizontalAlignment.Right;
                check.VerticalAlignment = VerticalAlignment.Top;
                check.Margin = new Thickness(0, 4, 8, 0);
                var grid = new Grid();
                grid.Children.Add(preview);
                grid.Children.Add(check);
                stack.Children.Add(grid);
            }
            else
            {
                stack.Children.Add(preview);
            }
            var name = GlassTheme.Text(GlassTheme.DisplayName(kind), 12.5,
                selected ? GlassTheme.TextPrimary : GlassTheme.TextSecondary,
                semibold: selected);
            name.Margin = new Thickness(2, 7, 0, 0);
            stack.Children.Add(name);

            var card = new Border
            {
                Width = 128,
                Padding = new Thickness(8),
                Margin = new Thickness(0, 0, 10, 10),
                CornerRadius = new CornerRadius(14),
                Background = CardBg,
                BorderBrush = selected ? AccentBlue : Brushes.Transparent,
                BorderThickness = new Thickness(2),
                Child = stack,
                Cursor = Cursors.Hand
            };
            card.MouseLeftButtonUp += (s, e) =>
            {
                _settings.Background = kind;
                Commit();
                RebuildSection();
            };
            return card;
        }

        private StackPanel BuildApps()
        {
            var p = SectionPanel("Apps", "Pinned apps always stay on the bar. Running apps appear next to them.");

            var add = MakeButton("Add app…", true);
            add.HorizontalAlignment = HorizontalAlignment.Left;
            add.Margin = new Thickness(0, 0, 0, 18);
            add.Click += (s, e) => AddApp();
            p.Children.Add(add);

            if (_settings.PinnedApps == null || _settings.PinnedApps.Count == 0)
            {
                p.Children.Add(GlassTheme.Text("No pinned apps yet.", 13, GlassTheme.TextMuted));
                return p;
            }

            foreach (var pin in _settings.PinnedApps)
            {
                var captured = pin;
                var row = new Grid { Margin = new Thickness(0, 0, 0, 10) };
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(44) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
                row.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });

                ImageSource icon = null;
                try { icon = IconService.GetIcon(pin.Path, 64); } catch { }
                if (icon != null)
                {
                    var img = new Image
                    {
                        Source = icon, Width = 32, Height = 32,
                        Stretch = Stretch.Uniform,
                        VerticalAlignment = VerticalAlignment.Center
                    };
                    Grid.SetColumn(img, 0);
                    row.Children.Add(img);
                }
                var texts = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
                texts.Children.Add(GlassTheme.Text(
                    string.IsNullOrWhiteSpace(pin.Name) ? AppMerge.FriendlyName(pin.Path) : pin.Name,
                    14, GlassTheme.TextPrimary, semibold: true));
                var pathText = GlassTheme.Text(pin.Path, 11.5, GlassTheme.TextMuted);
                pathText.TextTrimming = TextTrimming.CharacterEllipsis;
                texts.Children.Add(pathText);
                Grid.SetColumn(texts, 1);
                row.Children.Add(texts);

                var remove = MakeButton("Remove", false);
                remove.VerticalAlignment = VerticalAlignment.Center;
                remove.Click += (s, e) =>
                {
                    _settings.PinnedApps.Remove(captured);
                    Commit();
                    RebuildSection();
                };
                Grid.SetColumn(remove, 2);
                row.Children.Add(remove);

                p.Children.Add(new Border
                {
                    Background = CardBg,
                    CornerRadius = new CornerRadius(12),
                    Padding = new Thickness(14, 10, 14, 10),
                    Child = row
                });
            }
            return p;
        }

        private void AddApp()
        {
            try
            {
                var dialog = new OpenFileDialog
                {
                    Title = "Choose an app to pin",
                    Filter = "Apps (*.exe;*.lnk)|*.exe;*.lnk|All files (*.*)|*.*",
                    Multiselect = false
                };
                if (dialog.ShowDialog(this) != true) return;
                var pin = AppDiscovery.FromFile(dialog.FileName);
                if (pin == null) return;
                if (_settings.PinnedApps == null)
                    _settings.PinnedApps = new System.Collections.Generic.List<PinnedApp>();
                bool exists = _settings.PinnedApps.Exists(x =>
                    string.Equals(x.Key, pin.Key, StringComparison.OrdinalIgnoreCase));
                if (!exists) _settings.PinnedApps.Add(pin);
                Commit();
                RebuildSection();
            }
            catch (Exception ex) { Logger.Error("AddApp failed", ex); }
        }

        private StackPanel BuildSystem()
        {
            var p = SectionPanel("System", "Startup, monitors, weather and clock.");

            p.Children.Add(Row("Start with Windows", "Open the bar automatically when you sign in.",
                Toggle(() => _settings.StartWithWindows, v =>
                {
                    _settings.StartWithWindows = v;
                    try { StartupService.SetEnabled(v); }
                    catch (Exception ex) { Logger.Error("StartupService failed", ex); }
                    Commit();
                })));
            p.Children.Add(Row("Monitors", "Show the bar on the primary monitor only, or on every monitor.",
                Segmented(new[] { "Primary only", "All monitors" },
                    (int)_settings.MultiMonitor,
                    i => { _settings.MultiMonitor = (MultiMonitorMode)i; Commit(); })));
            p.Children.Add(Row("24-hour clock", "Show 14:30 instead of 2:30 PM.",
                Toggle(() => _settings.Clock24Hour,
                    v => { _settings.Clock24Hour = v; Commit(); })));

            p.Children.Add(Label("Weather"));
            var weatherNote = GlassTheme.Text(
                "Real weather from Open-Meteo. No account or key needed.",
                12.5, GlassTheme.TextMuted);
            weatherNote.Margin = new Thickness(0, 4, 0, 6);
            p.Children.Add(weatherNote);
            p.Children.Add(Row("Show weather", "Temperature on the bar and in Widgets.",
                Toggle(() => _settings.ShowWeather,
                    v => { _settings.ShowWeather = v; Commit(); })));
            p.Children.Add(FieldRow("City name", _settings.WeatherCity, text =>
            {
                _settings.WeatherCity = text;
                Commit();
            }));
            p.Children.Add(FieldRow("Latitude",
                _settings.WeatherLatitude.ToString(CultureInfo.InvariantCulture), text =>
                {
                    double v;
                    if (double.TryParse(text, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out v))
                    {
                        _settings.WeatherLatitude = v;
                        Commit();
                    }
                }));
            p.Children.Add(FieldRow("Longitude",
                _settings.WeatherLongitude.ToString(CultureInfo.InvariantCulture), text =>
                {
                    double v;
                    if (double.TryParse(text, NumberStyles.Float,
                            CultureInfo.InvariantCulture, out v))
                    {
                        _settings.WeatherLongitude = v;
                        Commit();
                    }
                }));
            return p;
        }

        private StackPanel BuildUpdate()
        {
            var p = SectionPanel("Update", "Updates come from GitHub Releases.");

            p.Children.Add(Row("Current version", null,
                GlassTheme.Text(Versioning.CurrentVersion, 14,
                    GlassTheme.TextPrimary, semibold: true)));

            var check = MakeButton("Check for Updates", true);
            check.HorizontalAlignment = HorizontalAlignment.Left;
            check.Margin = new Thickness(0, 10, 0, 14);
            check.IsEnabled = !_updateBusy;
            check.Click += async (s, e) => await CheckForUpdatesAsync();
            p.Children.Add(check);

            _updateStatusText = GlassTheme.Text(_updateStatus, 13.5, GlassTheme.TextSecondary);
            _updateStatusText.TextWrapping = TextWrapping.Wrap;
            _updateStatusText.Margin = new Thickness(0, 0, 0, 12);
            p.Children.Add(_updateStatusText);

            if (_updateResult != null && _updateResult.UpdateAvailable &&
                !string.IsNullOrWhiteSpace(_updateResult.DownloadUrl))
            {
                if (!string.IsNullOrWhiteSpace(_updateResult.ReleaseNotes))
                {
                    p.Children.Add(Label("Release notes"));
                    var notes = GlassTheme.Text(_updateResult.ReleaseNotes, 13, GlassTheme.TextSecondary);
                    notes.TextWrapping = TextWrapping.Wrap;
                    notes.Margin = new Thickness(0, 6, 0, 16);
                    p.Children.Add(new ScrollViewer
                    {
                        Content = notes,
                        MaxHeight = 180,
                        VerticalScrollBarVisibility = ScrollBarVisibility.Auto
                    });
                }
                var download = MakeButton("Download & Install", true);
                download.HorizontalAlignment = HorizontalAlignment.Left;
                download.IsEnabled = !_updateBusy;
                download.Click += async (s, e) => await DownloadAndInstallAsync();
                p.Children.Add(download);

                _downloadBar = new ProgressBar
                {
                    Height = 6,
                    Minimum = 0,
                    Maximum = 1,
                    Margin = new Thickness(0, 14, 0, 0),
                    Visibility = _downloadProgress >= 0 ? Visibility.Visible : Visibility.Collapsed
                };
                if (_downloadProgress >= 0) _downloadBar.Value = _downloadProgress;
                p.Children.Add(_downloadBar);

                var note = GlassTheme.Text(
                    "The installer will open when the download finishes. " +
                    "If it asks, close Custom Taskbar first, then open it again after installing.",
                    12, GlassTheme.TextMuted);
                note.TextWrapping = TextWrapping.Wrap;
                note.Margin = new Thickness(0, 12, 0, 0);
                p.Children.Add(note);
            }
            return p;
        }

        private async System.Threading.Tasks.Task CheckForUpdatesAsync()
        {
            if (_updateBusy) return;
            _updateBusy = true;
            _updateStatus = "Checking…";
            RebuildSection();
            try
            {
                var service = new UpdateService();
                _updateResult = await service.CheckAsync();
                if (_updateResult == null || !_updateResult.Success)
                {
                    _updateStatus = "Update check failed." +
                        (_updateResult != null && !string.IsNullOrWhiteSpace(_updateResult.Error)
                            ? " " + _updateResult.Error
                            : "");
                }
                else if (_updateResult.UpdateAvailable)
                {
                    _updateStatus = "Version " + _updateResult.LatestVersion + " is available.";
                }
                else
                {
                    _updateStatus = !string.IsNullOrWhiteSpace(_updateResult.Error)
                        ? _updateResult.Error
                        : "You are on the latest version.";
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Update check failed", ex);
                _updateStatus = "Update check failed. " + ex.Message;
            }
            finally
            {
                _updateBusy = false;
                if (_section == "Update") RebuildSection();
            }
        }

        private async System.Threading.Tasks.Task DownloadAndInstallAsync()
        {
            if (_updateBusy || _updateResult == null) return;
            _updateBusy = true;
            _downloadProgress = 0;
            _updateStatus = "Downloading…";
            RebuildSection();
            try
            {
                var progress = new Progress<double>(v =>
                {
                    _downloadProgress = v;
                    if (_downloadBar != null)
                    {
                        _downloadBar.Visibility = Visibility.Visible;
                        _downloadBar.Value = v;
                    }
                });
                var service = new UpdateService();
                string path = await service.DownloadAsync(
                    _updateResult.DownloadUrl, progress, CancellationToken.None);
                _downloadProgress = 1;
                if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
                {
                    _updateStatus = "Download failed. Please try again.";
                    return;
                }
                string ext = System.IO.Path.GetExtension(path).ToLowerInvariant();
                if (ext == ".exe" || ext == ".msi")
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = path,
                        UseShellExecute = true
                    });
                    _updateStatus = "Installer started. Follow its steps, then reopen Custom Taskbar.";
                }
                else
                {
                    System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo
                    {
                        FileName = "explorer.exe",
                        Arguments = "/select,\"" + path + "\"",
                        UseShellExecute = true
                    });
                    _updateStatus = "Downloaded to " + path + ". Open it to install.";
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Update download failed", ex);
                _updateStatus = "Download failed. " + ex.Message;
            }
            finally
            {
                _updateBusy = false;
                if (_section == "Update") RebuildSection();
            }
        }

        private void RestoreDefaults()
        {
            try
            {
                var pinned = _settings.PinnedApps;
                var d = new Settings();
                _settings.Shape = d.Shape;
                _settings.Background = d.Background;
                _settings.Position = d.Position;
                _settings.Alignment = d.Alignment;
                _settings.MultiMonitor = d.MultiMonitor;
                _settings.BarHeight = d.BarHeight;
                _settings.IconSize = d.IconSize;
                _settings.IconSpacing = d.IconSpacing;
                _settings.CornerRadius = d.CornerRadius;
                _settings.FloatMargin = d.FloatMargin;
                _settings.BackgroundOpacity = d.BackgroundOpacity;
                _settings.BlurStrength = d.BlurStrength;
                _settings.AutoHide = d.AutoHide;
                _settings.Animations = d.Animations;
                _settings.StartWithWindows = d.StartWithWindows;
                _settings.HideWindowsTaskbar = d.HideWindowsTaskbar;
                _settings.ShowWeather = d.ShowWeather;
                _settings.WeatherLatitude = d.WeatherLatitude;
                _settings.WeatherLongitude = d.WeatherLongitude;
                _settings.WeatherCity = d.WeatherCity;
                _settings.Clock24Hour = d.Clock24Hour;
                _settings.PinnedApps = pinned;
                try { StartupService.SetEnabled(_settings.StartWithWindows); } catch { }
                Commit();
                RebuildSection();
            }
            catch (Exception ex) { Logger.Error("RestoreDefaults failed", ex); }
        }

        // =================================================================
        // Controls
        // =================================================================

        private StackPanel SectionPanel(string title, string subtitle)
        {
            var p = new StackPanel();
            p.Children.Add(GlassTheme.Text(title, 22, GlassTheme.TextPrimary, semibold: true));
            if (!string.IsNullOrWhiteSpace(subtitle))
            {
                var sub = GlassTheme.Text(subtitle, 13, GlassTheme.TextMuted);
                sub.Margin = new Thickness(0, 5, 0, 22);
                sub.TextWrapping = TextWrapping.Wrap;
                p.Children.Add(sub);
            }
            return p;
        }

        private TextBlock Label(string text)
        {
            var t = GlassTheme.Text(text, 14, GlassTheme.TextPrimary, semibold: true);
            t.Margin = new Thickness(0, 18, 0, 0);
            return t;
        }

        private Border Row(string label, string description, UIElement control)
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            var texts = new StackPanel
            {
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 24, 0)
            };
            texts.Children.Add(GlassTheme.Text(label, 14, GlassTheme.TextPrimary, semibold: true));
            if (!string.IsNullOrWhiteSpace(description))
            {
                var d = GlassTheme.Text(description, 12.5, GlassTheme.TextMuted);
                d.TextWrapping = TextWrapping.Wrap;
                d.Margin = new Thickness(0, 3, 0, 0);
                texts.Children.Add(d);
            }
            Grid.SetColumn(texts, 0);
            grid.Children.Add(texts);
            var c = (FrameworkElement)control;
            c.VerticalAlignment = VerticalAlignment.Center;
            Grid.SetColumn(c, 1);
            grid.Children.Add(c);
            return new Border
            {
                Padding = new Thickness(0, 13, 0, 13),
                BorderBrush = GlassTheme.Frozen(Color.FromArgb(20, 255, 255, 255)),
                BorderThickness = new Thickness(0, 0, 0, 1),
                Child = grid
            };
        }

        private Border FieldRow(string label, string value, Action<string> onCommit)
        {
            var box = new TextBox
            {
                Text = value ?? "",
                Width = 220,
                FontFamily = GlassTheme.Font,
                FontSize = 13.5,
                Foreground = GlassTheme.TextPrimary,
                Background = FieldBg,
                BorderBrush = GlassTheme.Frozen(Color.FromArgb(40, 255, 255, 255)),
                BorderThickness = new Thickness(1),
                Padding = new Thickness(10, 7, 10, 7),
                CaretBrush = GlassTheme.TextPrimary
            };
            box.LostFocus += (s, e) => { if (!_building) onCommit(box.Text.Trim()); };
            box.KeyDown += (s, e) =>
            {
                if (e.Key == Key.Enter) { onCommit(box.Text.Trim()); e.Handled = true; }
            };
            return Row(label, null, box);
        }

        private Border Toggle(Func<bool> get, Action<bool> set)
        {
            var host = new Border { Cursor = Cursors.Hand };
            Action refresh = () =>
            {
                bool on = get();
                var grid = new Grid { Width = 46, Height = 26 };
                grid.Children.Add(new Border
                {
                    CornerRadius = new CornerRadius(13),
                    Background = on ? AccentBlue : GlassTheme.Frozen(Color.FromArgb(70, 255, 255, 255))
                });
                grid.Children.Add(new Ellipse
                {
                    Width = 20, Height = 20,
                    Fill = Brushes.White,
                    HorizontalAlignment = HorizontalAlignment.Left,
                    VerticalAlignment = VerticalAlignment.Center,
                    Margin = new Thickness(on ? 23 : 3, 0, 0, 0)
                });
                host.Child = grid;
            };
            refresh();
            host.MouseLeftButtonUp += (s, e) =>
            {
                e.Handled = true;
                set(!get());
                refresh();
            };
            return host;
        }

        private Border Segmented(string[] options, int selected, Action<int> onSelect)
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            var buttons = new Border[options.Length];
            for (int i = 0; i < options.Length; i++)
            {
                int index = i;
                var t = GlassTheme.Text(options[i], 13, GlassTheme.TextPrimary);
                t.Margin = new Thickness(14, 7, 14, 7);
                var b = new Border
                {
                    CornerRadius = new CornerRadius(8),
                    Background = i == selected ? AccentBlue : Brushes.Transparent,
                    Child = t,
                    Cursor = Cursors.Hand,
                    Margin = new Thickness(i == 0 ? 0 : 3, 0, 0, 0)
                };
                b.MouseLeftButtonUp += (s, e) =>
                {
                    e.Handled = true;
                    for (int j = 0; j < buttons.Length; j++)
                        buttons[j].Background = j == index ? AccentBlue : Brushes.Transparent;
                    onSelect(index);
                };
                buttons[i] = b;
                row.Children.Add(b);
            }
            return new Border
            {
                Background = FieldBg,
                CornerRadius = new CornerRadius(11),
                Padding = new Thickness(3),
                Child = row
            };
        }

        private Border SliderRow(string label, double min, double max, double value,
            double step, string format, Action<double> apply)
        {
            var host = new StackPanel { Orientation = Orientation.Horizontal };
            var slider = new Slider
            {
                Minimum = min,
                Maximum = max,
                Value = value,
                Width = 250,
                TickFrequency = step,
                IsSnapToTickEnabled = true,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = GlassTheme.TextPrimary
            };
            var valueText = GlassTheme.Text(value.ToString(format, CultureInfo.InvariantCulture),
                13, GlassTheme.TextSecondary);
            valueText.Width = 52;
            valueText.TextAlignment = TextAlignment.Right;
            valueText.VerticalAlignment = VerticalAlignment.Center;
            slider.ValueChanged += (s, e) =>
            {
                valueText.Text = e.NewValue.ToString(format, CultureInfo.InvariantCulture);
                if (_building) return;
                apply(e.NewValue);
                ScheduleCommit();
            };
            host.Children.Add(slider);
            host.Children.Add(valueText);
            return Row(label, null, host);
        }

        private Button MakeButton(string text, bool primary)
        {
            var b = new Button
            {
                Content = text,
                FontFamily = GlassTheme.Font,
                FontSize = 13.5,
                FontWeight = FontWeights.SemiBold,
                Foreground = GlassTheme.TextPrimary,
                Background = primary ? AccentBlue : FieldBg,
                BorderBrush = Brushes.Transparent,
                BorderThickness = new Thickness(0),
                Padding = new Thickness(18, 9, 18, 9),
                Cursor = Cursors.Hand
            };
            return b;
        }

        // =================================================================
        // Commit
        // =================================================================

        private void ScheduleCommit()
        {
            _commitTimer.Stop();
            _commitTimer.Start();
        }

        private void Commit()
        {
            try
            {
                _settings.Normalize();
                if (_store != null) _store.Save(_settings);
                if (_onChanged != null) _onChanged(_settings);
            }
            catch (Exception ex) { Logger.Error("Settings commit failed", ex); }
        }
    }
}
