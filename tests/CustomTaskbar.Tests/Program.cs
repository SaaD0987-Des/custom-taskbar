using System;
using System.Collections.Generic;
using CustomTaskbar;

// Plain-assert test harness for the pure-logic modules (Settings, AppMerge,
// Versioning). No test framework / NuGet: prints PASS/FAIL per test and
// exits nonzero if anything failed.
//
// Paths use forward slashes so the filename-fallback logic behaves the same
// on Linux (where these tests run in dev) and on Windows.

internal static class Program
{
    private static int _passed;
    private static int _failed;

    private static int Main()
    {
        SettingsDefaults();
        NormalizeClamps();
        NormalizeInvalidEnums();
        NormalizeDedupesPins();
        JsonRoundTrip();
        CorruptJsonGivesDefaults();
        VersioningParse();
        VersioningCompare();
        AppMergePinnedOrder();
        AppMergeRunningIntoPinned();
        AppMergeUnpinnedRunningAppended();
        AppMergeFilenameFallbackUniqueOnly();
        AppMergeDuplicateHandlesDeduped();
        AppMergeNullAndEmpty();

        Console.WriteLine();
        Console.WriteLine(_passed + " passed, " + _failed + " failed");
        return _failed == 0 ? 0 : 1;
    }

    // ---------- tiny assert helpers ----------

    private static void Test(string name, Action body)
    {
        try
        {
            body();
            _passed++;
            Console.WriteLine("PASS  " + name);
        }
        catch (Exception ex)
        {
            _failed++;
            Console.WriteLine("FAIL  " + name + "  --  " + ex.Message);
        }
    }

    private static void Eq<T>(T expected, T actual, string what)
    {
        if (!EqualityComparer<T>.Default.Equals(expected, actual))
            throw new Exception(what + ": expected <" + expected + "> got <" + actual + ">");
    }

    private static void True(bool condition, string what)
    {
        if (!condition) throw new Exception(what + ": expected true");
    }

    private static void False(bool condition, string what)
    {
        if (condition) throw new Exception(what + ": expected false");
    }

    // ---------- Settings ----------

    private static void SettingsDefaults()
    {
        Test("Settings defaults match design (shape/background/64/44/8/12)", () =>
        {
            var s = new Settings();
            Eq(TaskbarShape.FloatingFullWidth, s.Shape, "Shape");
            Eq(BackgroundKind.LiquidGlass, s.Background, "Background");
            Eq(BarPosition.Bottom, s.Position, "Position");
            Eq(64.0, s.BarHeight, "BarHeight");
            Eq(44.0, s.IconSize, "IconSize");
            Eq(8.0, s.IconSpacing, "IconSpacing");
            Eq(12.0, s.CornerRadius, "CornerRadius");
            Eq(12.0, s.FloatMargin, "FloatMargin");
            Eq(1.0, s.BackgroundOpacity, "BackgroundOpacity");
            Eq(1.0, s.BlurStrength, "BlurStrength");
            False(s.AutoHide, "AutoHide");
            True(s.HideWindowsTaskbar, "HideWindowsTaskbar");
            False(s.StartWithWindows, "StartWithWindows");
            True(s.PinnedApps == null, "PinnedApps null until first-run seeding");
        });
    }

    private static void NormalizeClamps()
    {
        Test("Normalize clamps out-of-range numbers", () =>
        {
            var s = new Settings
            {
                BarHeight = 500,
                IconSize = 1,
                IconSpacing = -5,
                CornerRadius = 999,
                FloatMargin = -1,
                BackgroundOpacity = 2.0,
                BlurStrength = 10.0,
                WeatherLatitude = 200,
                WeatherLongitude = -999
            };
            s.Normalize();
            Eq(96.0, s.BarHeight, "BarHeight clamped to max");
            Eq(28.0, s.IconSize, "IconSize clamped to min");
            Eq(2.0, s.IconSpacing, "IconSpacing clamped to min");
            Eq(32.0, s.CornerRadius, "CornerRadius clamped to max");
            Eq(0.0, s.FloatMargin, "FloatMargin clamped to min");
            Eq(1.0, s.BackgroundOpacity, "BackgroundOpacity clamped to max");
            Eq(2.0, s.BlurStrength, "BlurStrength clamped to max");
            Eq(90.0, s.WeatherLatitude, "WeatherLatitude clamped to max");
            Eq(-180.0, s.WeatherLongitude, "WeatherLongitude clamped to min");

            var nan = new Settings { BarHeight = double.NaN, IconSize = double.PositiveInfinity };
            nan.Normalize();
            Eq(44.0, nan.BarHeight, "NaN BarHeight falls back to min");
            Eq(28.0, nan.IconSize, "Infinity IconSize falls back to min");
        });
    }

    private static void NormalizeInvalidEnums()
    {
        Test("Normalize resets invalid enum values to defaults", () =>
        {
            var s = new Settings
            {
                Shape = (TaskbarShape)99,
                Background = (BackgroundKind)(-1),
                Position = (BarPosition)42,
                Alignment = (BarAlignment)7,
                MultiMonitor = (MultiMonitorMode)5
            };
            s.Normalize();
            Eq(TaskbarShape.FloatingFullWidth, s.Shape, "Shape reset");
            Eq(BackgroundKind.LiquidGlass, s.Background, "Background reset");
            Eq(BarPosition.Bottom, s.Position, "Position reset");
            Eq(BarAlignment.Center, s.Alignment, "Alignment reset");
            Eq(MultiMonitorMode.PrimaryOnly, s.MultiMonitor, "MultiMonitor reset");
        });
    }

    private static void NormalizeDedupesPins()
    {
        Test("Normalize dedupes pins (case-insensitive) and drops empty paths", () =>
        {
            var s = new Settings
            {
                PinnedApps = new List<PinnedApp>
                {
                    new PinnedApp { Name = "Chrome", Path = "C:/Apps/Chrome/chrome.exe" },
                    new PinnedApp { Name = "Chrome again", Path = "c:/apps/chrome/CHROME.EXE" },
                    new PinnedApp { Name = "Empty", Path = "   " },
                    null,
                    new PinnedApp { Name = null, Path = "C:/Apps/Code/Code.exe", Arguments = null }
                }
            };
            s.Normalize();
            Eq(2, s.PinnedApps.Count, "pin count after dedupe");
            Eq("Chrome", s.PinnedApps[0].Name, "first pin kept");
            Eq("C:/Apps/Code/Code.exe", s.PinnedApps[1].Path, "second distinct pin kept");
            Eq("", s.PinnedApps[1].Name, "null Name normalized to empty");
            Eq("", s.PinnedApps[1].Arguments, "null Arguments normalized to empty");
        });
    }

    private static void JsonRoundTrip()
    {
        Test("Settings JSON round-trip preserves values", () =>
        {
            var original = new Settings
            {
                Shape = TaskbarShape.CenteredPill,
                Background = BackgroundKind.AuroraGlass,
                Position = BarPosition.Top,
                Alignment = BarAlignment.Left,
                MultiMonitor = MultiMonitorMode.AllMonitors,
                BarHeight = 72,
                IconSize = 40,
                IconSpacing = 10,
                CornerRadius = 16,
                AutoHide = true,
                Clock24Hour = true,
                WeatherCity = "Lahore",
                PinnedApps = new List<PinnedApp>
                {
                    new PinnedApp
                    {
                        Name = "Chrome",
                        Path = "C:/Apps/Chrome/chrome.exe",
                        Arguments = "--profile-directory=Default",
                        WorkingDirectory = "C:/Apps/Chrome"
                    },
                    new PinnedApp { Name = "Code", Path = "C:/Apps/Code/Code.exe" }
                }
            };

            var json = SettingsJson.Serialize(original);
            var restored = SettingsJson.DeserializeOrDefault(json);

            Eq(original.Shape, restored.Shape, "Shape");
            Eq(original.Background, restored.Background, "Background");
            Eq(original.Position, restored.Position, "Position");
            Eq(original.Alignment, restored.Alignment, "Alignment");
            Eq(original.MultiMonitor, restored.MultiMonitor, "MultiMonitor");
            Eq(original.BarHeight, restored.BarHeight, "BarHeight");
            Eq(original.IconSize, restored.IconSize, "IconSize");
            Eq(original.IconSpacing, restored.IconSpacing, "IconSpacing");
            Eq(original.CornerRadius, restored.CornerRadius, "CornerRadius");
            Eq(original.AutoHide, restored.AutoHide, "AutoHide");
            Eq(original.Clock24Hour, restored.Clock24Hour, "Clock24Hour");
            Eq(original.WeatherCity, restored.WeatherCity, "WeatherCity");
            Eq(2, restored.PinnedApps.Count, "PinnedApps count");
            Eq("Chrome", restored.PinnedApps[0].Name, "pin 0 name");
            Eq("--profile-directory=Default", restored.PinnedApps[0].Arguments, "pin 0 arguments");
            Eq("C:/Apps/Chrome", restored.PinnedApps[0].WorkingDirectory, "pin 0 working directory");
            Eq("C:/Apps/Code/Code.exe", restored.PinnedApps[1].Path, "pin 1 path");

            // Clone goes through the same JSON path.
            var clone = original.Clone();
            Eq(original.Shape, clone.Shape, "Clone Shape");
            Eq(2, clone.PinnedApps.Count, "Clone pin count");
        });
    }

    private static void CorruptJsonGivesDefaults()
    {
        Test("Corrupt / empty JSON gives defaults, never throws", () =>
        {
            foreach (var bad in new[] { null, "", "   ", "not json at all", "{ broken", "[1,2,3]", "42" })
            {
                var s = SettingsJson.DeserializeOrDefault(bad);
                True(s != null, "result non-null for input <" + (bad ?? "null") + ">");
                Eq(TaskbarShape.FloatingFullWidth, s.Shape, "default Shape for <" + (bad ?? "null") + ">");
                Eq(BackgroundKind.LiquidGlass, s.Background, "default Background");
                Eq(64.0, s.BarHeight, "default BarHeight");
            }
        });
    }

    // ---------- Versioning ----------

    private static void VersioningParse()
    {
        Test("Versioning.TryParse: v prefix, prerelease, build metadata", () =>
        {
            Version v;
            True(Versioning.TryParse("0.1.0", out v), "plain version parses");
            Eq(new Version(0, 1, 0, 0), v, "plain version value");

            True(Versioning.TryParse("v1.2.3", out v), "v prefix parses");
            Eq(new Version(1, 2, 3, 0), v, "v prefix value");

            True(Versioning.TryParse("V2.0", out v), "capital V parses");
            Eq(new Version(2, 0, 0, 0), v, "capital V value");

            True(Versioning.TryParse("v0.2.0-beta.1", out v), "prerelease parses");
            Eq(new Version(0, 2, 0, 0), v, "prerelease stripped for compare");

            True(Versioning.TryParse("1.0.0+build.42", out v), "build metadata parses");
            Eq(new Version(1, 0, 0, 0), v, "build metadata stripped");

            True(Versioning.TryParse("  v3.4.5  ", out v), "surrounding whitespace parses");
            Eq(new Version(3, 4, 5, 0), v, "whitespace value");
        });
    }

    private static void VersioningCompare()
    {
        Test("Versioning.IsNewer: newer / equal / older / invalid", () =>
        {
            True(Versioning.IsNewer("0.1.0", "0.1.1"), "patch bump is newer");
            True(Versioning.IsNewer("0.1.0", "v0.2.0"), "minor bump with v prefix is newer");
            True(Versioning.IsNewer("0.9.9", "1.0.0"), "major bump is newer");
            True(Versioning.IsNewer("v0.1.0", "0.1.0.1"), "four-part bump is newer");

            False(Versioning.IsNewer("0.1.0", "0.1.0"), "equal is not newer");
            False(Versioning.IsNewer("0.1.0", "v0.1.0"), "equal with v prefix is not newer");
            False(Versioning.IsNewer("1.0.0", "0.9.9"), "older is not newer");
            False(Versioning.IsNewer("0.2.0", "0.1.9"), "older minor is not newer");

            // Invalid input never reports an update.
            False(Versioning.IsNewer("0.1.0", "garbage"), "invalid latest");
            False(Versioning.IsNewer("garbage", "9.9.9"), "invalid current");
            False(Versioning.IsNewer("0.1.0", ""), "empty latest");
            False(Versioning.IsNewer("0.1.0", null), "null latest");
            False(Versioning.IsNewer(null, null), "both null");
            False(Versioning.IsNewer("0.1.0", "1.2.3.4.5"), "too many parts");
            False(Versioning.IsNewer("0.1.0", "-1.0.0"), "negative part");
            False(Versioning.IsNewer("0.1.0", "v"), "bare v");
        });
    }

    // ---------- AppMerge ----------

    private static PinnedApp Pin(string name, string path)
    {
        return new PinnedApp { Name = name, Path = path };
    }

    private static RunningAppInfo Run(string path, bool active, params long[] handles)
    {
        return new RunningAppInfo
        {
            ExePath = path,
            Name = "",
            IsActive = active,
            WindowHandles = new List<long>(handles)
        };
    }

    private static void AppMergePinnedOrder()
    {
        Test("AppMerge: pinned order preserved, duplicate pins skipped", () =>
        {
            var pinned = new List<PinnedApp>
            {
                Pin("Code", "C:/Apps/Code/Code.exe"),
                Pin("Chrome", "C:/Apps/Chrome/chrome.exe"),
                Pin("Code dup", "c:/apps/code/code.exe"),
                Pin("Terminal", "C:/Apps/Terminal/Terminal.exe")
            };
            var result = AppMerge.Merge(pinned, new List<RunningAppInfo>());

            Eq(3, result.Count, "entry count");
            Eq("Code", result[0].Name, "first pin stays first");
            Eq("Chrome", result[1].Name, "second pin stays second");
            Eq("Terminal", result[2].Name, "third pin stays third");
            True(result[0].IsPinned, "entry is pinned");
            False(result[0].IsRunning, "entry not running");
        });
    }

    private static void AppMergeRunningIntoPinned()
    {
        Test("AppMerge: running app merges into its pinned slot", () =>
        {
            var pinned = new List<PinnedApp>
            {
                Pin("Chrome", "C:/Apps/Chrome/chrome.exe"),
                Pin("Code", "C:/Apps/Code/Code.exe")
            };
            var running = new List<RunningAppInfo>
            {
                Run("c:/apps/code/CODE.EXE", active: true, handles: new long[] { 101, 102 })
            };
            var result = AppMerge.Merge(pinned, running);

            Eq(2, result.Count, "no extra entry created");
            Eq("Chrome", result[0].Name, "pinned order unchanged (1)");
            Eq("Code", result[1].Name, "pinned order unchanged (2)");
            False(result[0].IsRunning, "Chrome not running");
            True(result[1].IsRunning, "Code running");
            True(result[1].IsPinned, "Code still pinned");
            True(result[1].IsActive, "Code active flag carried over");
            Eq(2, result[1].WindowHandles.Count, "both window handles present");
        });
    }

    private static void AppMergeUnpinnedRunningAppended()
    {
        Test("AppMerge: unpinned running apps appended after pins", () =>
        {
            var pinned = new List<PinnedApp> { Pin("Chrome", "C:/Apps/Chrome/chrome.exe") };
            var running = new List<RunningAppInfo>
            {
                Run("C:/Apps/Spotify/Spotify.exe", active: false, handles: new long[] { 201 }),
                Run("C:/Apps/Chrome/chrome.exe", active: false, handles: new long[] { 202 }),
                Run("C:/Apps/Discord/Discord.exe", active: true, handles: new long[] { 203 })
            };
            var result = AppMerge.Merge(pinned, running);

            Eq(3, result.Count, "entry count");
            Eq("Chrome", result[0].Name, "pin first");
            True(result[0].IsRunning, "pin merged with its running instance");
            Eq("Spotify", result[1].Name, "first unpinned running appended (friendly name)");
            False(result[1].IsPinned, "appended entry not pinned");
            True(result[1].IsRunning, "appended entry running");
            Eq("Discord", result[2].Name, "second unpinned running appended in order");
            True(result[2].IsActive, "active flag on appended entry");
        });
    }

    private static void AppMergeFilenameFallbackUniqueOnly()
    {
        Test("AppMerge: filename fallback only when exactly one pin matches", () =>
        {
            // Unique match: pinned shortcut lives in a different folder than
            // the real process, same exe file name -> merges into the pin.
            var pinnedUnique = new List<PinnedApp>
            {
                Pin("Launcher App", "C:/Shortcuts/app.exe"),
                Pin("Other", "C:/Apps/Other/other.exe")
            };
            var runningUnique = new List<RunningAppInfo>
            {
                Run("C:/Program Files/RealApp/app.exe", active: false, handles: new long[] { 301 })
            };
            var merged = AppMerge.Merge(pinnedUnique, runningUnique);
            Eq(2, merged.Count, "unique filename match merges, no extra entry");
            True(merged[0].IsRunning, "running state landed on the unique pin");
            Eq(1, merged[0].WindowHandles.Count, "handle on the pin");

            // Ambiguous: two pins share the file name -> no guessing, the
            // running app gets its own appended entry.
            var pinnedAmbiguous = new List<PinnedApp>
            {
                Pin("App One", "C:/One/app.exe"),
                Pin("App Two", "C:/Two/app.exe")
            };
            var runningAmbiguous = new List<RunningAppInfo>
            {
                Run("C:/Three/app.exe", active: false, handles: new long[] { 302 })
            };
            var separate = AppMerge.Merge(pinnedAmbiguous, runningAmbiguous);
            Eq(3, separate.Count, "ambiguous filename match does not merge");
            False(separate[0].IsRunning, "first ambiguous pin untouched");
            False(separate[1].IsRunning, "second ambiguous pin untouched");
            True(separate[2].IsRunning, "running app appended separately");
            False(separate[2].IsPinned, "appended entry not pinned");
        });
    }

    private static void AppMergeDuplicateHandlesDeduped()
    {
        Test("AppMerge: duplicate window handles deduped across reports", () =>
        {
            var pinned = new List<PinnedApp> { Pin("Chrome", "C:/Apps/Chrome/chrome.exe") };
            var running = new List<RunningAppInfo>
            {
                Run("C:/Apps/Chrome/chrome.exe", active: false, handles: new long[] { 401, 402, 402 }),
                Run("C:/Apps/Chrome/chrome.exe", active: true, handles: new long[] { 402, 403 })
            };
            var result = AppMerge.Merge(pinned, running);

            Eq(1, result.Count, "single entry");
            Eq(3, result[0].WindowHandles.Count, "handles deduped to 401/402/403");
            True(result[0].WindowHandles.Contains(401), "handle 401 present");
            True(result[0].WindowHandles.Contains(402), "handle 402 present once");
            True(result[0].WindowHandles.Contains(403), "handle 403 present");
            True(result[0].IsActive, "active if any report was active");
        });
    }

    private static void AppMergeNullAndEmpty()
    {
        Test("AppMerge: null/empty inputs and blank paths are safe", () =>
        {
            Eq(0, AppMerge.Merge(null, null).Count, "both null -> empty");
            Eq(0, AppMerge.Merge(new List<PinnedApp>(), new List<RunningAppInfo>()).Count, "both empty -> empty");

            var pinned = new List<PinnedApp> { null, Pin("Blank", "  "), Pin("Real", "C:/Apps/Real/real.exe") };
            var running = new List<RunningAppInfo> { null, Run("", false, 501) };
            var result = AppMerge.Merge(pinned, running);
            Eq(1, result.Count, "only the real pin survives");
            Eq("Real", result[0].Name, "real pin kept");
            False(result[0].IsRunning, "blank running report ignored");

            Eq("", AppMerge.NormalizeKey(null), "NormalizeKey null");
            Eq("", AppMerge.NormalizeKey("   "), "NormalizeKey blank");
            Eq("App", AppMerge.FriendlyName(""), "FriendlyName blank fallback");
            Eq("chrome", AppMerge.FriendlyName("C:/Apps/Chrome/chrome.exe"), "FriendlyName from path");
        });
    }
}
