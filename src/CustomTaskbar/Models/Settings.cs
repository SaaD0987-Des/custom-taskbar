using System;
using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace CustomTaskbar
{
    public enum TaskbarShape { FloatingFullWidth = 0, CenteredPill = 1 }
    public enum BackgroundKind { LiquidGlass = 0, FrostedGlass = 1, SolidBlack = 2, Midnight = 3, AuroraGlass = 4 }
    public enum BarPosition { Bottom = 0, Top = 1 }
    public enum BarAlignment { Center = 0, Left = 1 }
    public enum MultiMonitorMode { PrimaryOnly = 0, AllMonitors = 1 }

    public sealed class PinnedApp
    {
        public string Name { get; set; } = "";
        // Exe path, or .lnk path when the target could not be resolved.
        public string Path { get; set; } = "";
        public string Arguments { get; set; } = "";
        public string WorkingDirectory { get; set; } = "";

        [JsonIgnore]
        public string Key => AppMerge.NormalizeKey(Path);
    }

    /// <summary>All user preferences. Pure data, no WPF/Windows deps so it is unit-testable.</summary>
    public sealed class Settings
    {
        public TaskbarShape Shape { get; set; } = TaskbarShape.FloatingFullWidth;
        public BackgroundKind Background { get; set; } = BackgroundKind.LiquidGlass;
        public BarPosition Position { get; set; } = BarPosition.Bottom;
        public BarAlignment Alignment { get; set; } = BarAlignment.Center;
        public MultiMonitorMode MultiMonitor { get; set; } = MultiMonitorMode.PrimaryOnly;

        public double BarHeight { get; set; } = 64;          // DIP, design value
        public double IconSize { get; set; } = 44;           // DIP tile size, design value
        public double IconSpacing { get; set; } = 8;         // DIP gap, design value
        public double CornerRadius { get; set; } = 12;       // DIP, low-round design value
        public double FloatMargin { get; set; } = 12;        // DIP, design value
        public double BackgroundOpacity { get; set; } = 1.0; // multiplier on design alpha
        public double BlurStrength { get; set; } = 1.0;      // multiplier on design blur

        public bool AutoHide { get; set; } = false;
        public bool Animations { get; set; } = true;
        public bool StartWithWindows { get; set; } = false;
        public bool HideWindowsTaskbar { get; set; } = true;
        public bool ShowWeather { get; set; } = false;       // opt-in, real Open-Meteo data only
        public double WeatherLatitude { get; set; } = 31.4504;   // Faisalabad default, editable
        public double WeatherLongitude { get; set; } = 73.1350;
        public string WeatherCity { get; set; } = "Faisalabad";
        public bool Clock24Hour { get; set; } = false;

        // Null until first run seeds it from the real Windows pinned apps.
        public List<PinnedApp> PinnedApps { get; set; } = null;

        public void Normalize()
        {
            BarHeight = Clamp(BarHeight, 44, 96);
            IconSize = Clamp(IconSize, 28, 64);
            IconSpacing = Clamp(IconSpacing, 2, 24);
            CornerRadius = Clamp(CornerRadius, 0, 32);
            FloatMargin = Clamp(FloatMargin, 0, 32);
            BackgroundOpacity = Clamp(BackgroundOpacity, 0.3, 1.0);
            BlurStrength = Clamp(BlurStrength, 0.0, 2.0);
            WeatherLatitude = Clamp(WeatherLatitude, -90, 90);
            WeatherLongitude = Clamp(WeatherLongitude, -180, 180);
            if (!Enum.IsDefined(typeof(TaskbarShape), Shape)) Shape = TaskbarShape.FloatingFullWidth;
            if (!Enum.IsDefined(typeof(BackgroundKind), Background)) Background = BackgroundKind.LiquidGlass;
            if (!Enum.IsDefined(typeof(BarPosition), Position)) Position = BarPosition.Bottom;
            if (!Enum.IsDefined(typeof(BarAlignment), Alignment)) Alignment = BarAlignment.Center;
            if (!Enum.IsDefined(typeof(MultiMonitorMode), MultiMonitor)) MultiMonitor = MultiMonitorMode.PrimaryOnly;
            if (PinnedApps != null)
            {
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                PinnedApps.RemoveAll(p => p == null || string.IsNullOrWhiteSpace(p.Path) || !seen.Add(p.Key));
                foreach (var p in PinnedApps)
                {
                    p.Name = p.Name ?? "";
                    p.Arguments = p.Arguments ?? "";
                    p.WorkingDirectory = p.WorkingDirectory ?? "";
                }
            }
        }

        private static double Clamp(double v, double lo, double hi)
        {
            if (double.IsNaN(v) || double.IsInfinity(v)) return lo;
            return v < lo ? lo : (v > hi ? hi : v);
        }

        public Settings Clone()
        {
            var json = JsonSerializer.Serialize(this, SettingsJson.Options);
            var copy = JsonSerializer.Deserialize<Settings>(json, SettingsJson.Options);
            copy.Normalize();
            return copy;
        }
    }

    public static class SettingsJson
    {
        public static readonly JsonSerializerOptions Options = new JsonSerializerOptions
        {
            WriteIndented = true,
            Converters = { new JsonStringEnumConverter() }
        };

        public static string Serialize(Settings s)
        {
            s.Normalize();
            return JsonSerializer.Serialize(s, Options);
        }

        /// <summary>Returns defaults on null/empty/corrupt input. Never throws.</summary>
        public static Settings DeserializeOrDefault(string json)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(json)) return new Settings();
                var s = JsonSerializer.Deserialize<Settings>(json, Options);
                if (s == null) return new Settings();
                s.Normalize();
                return s;
            }
            catch
            {
                return new Settings();
            }
        }
    }
}
