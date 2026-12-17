using System;
using System.Collections.Generic;
using System.IO;

namespace CustomTaskbar
{
    /// <summary>Pure merge of pinned + running apps into bar order. Unit-testable.</summary>
    public static class AppMerge
    {
        public static string NormalizeKey(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            var p = path.Trim().Trim('"');
            try { p = Path.GetFullPath(p); } catch { /* keep as-is */ }
            return p.ToLowerInvariant();
        }

        public static List<AppEntry> Merge(IList<PinnedApp> pinned, IList<RunningAppInfo> running)
        {
            var result = new List<AppEntry>();
            var byKey = new Dictionary<string, AppEntry>(StringComparer.OrdinalIgnoreCase);

            if (pinned != null)
            {
                foreach (var pin in pinned)
                {
                    if (pin == null || string.IsNullOrWhiteSpace(pin.Path)) continue;
                    var key = NormalizeKey(pin.Path);
                    if (byKey.ContainsKey(key)) continue;
                    var e = new AppEntry
                    {
                        Key = key,
                        Name = string.IsNullOrWhiteSpace(pin.Name) ? FriendlyName(pin.Path) : pin.Name,
                        ExePath = pin.Path,
                        Pin = pin
                    };
                    byKey[key] = e;
                    result.Add(e);
                }
            }

            if (running != null)
            {
                foreach (var run in running)
                {
                    if (run == null || string.IsNullOrWhiteSpace(run.ExePath)) continue;
                    var key = NormalizeKey(run.ExePath);
                    AppEntry e;
                    if (!byKey.TryGetValue(key, out e))
                    {
                        // A pinned shortcut may point at a launcher whose real
                        // process exe differs only by folder; match by file name
                        // only when exactly one pinned entry shares it.
                        e = FindUniqueByFileName(result, run.ExePath);
                    }
                    if (e == null)
                    {
                        e = new AppEntry
                        {
                            Key = key,
                            Name = string.IsNullOrWhiteSpace(run.Name) ? FriendlyName(run.ExePath) : run.Name,
                            ExePath = run.ExePath
                        };
                        byKey[key] = e;
                        result.Add(e);
                    }
                    foreach (var h in run.WindowHandles)
                        if (!e.WindowHandles.Contains(h)) e.WindowHandles.Add(h);
                    if (run.IsActive) e.IsActive = true;
                }
            }
            return result;
        }

        private static AppEntry FindUniqueByFileName(List<AppEntry> entries, string exePath)
        {
            var file = Path.GetFileName(exePath);
            AppEntry found = null;
            foreach (var e in entries)
            {
                if (!e.IsPinned || e.IsRunning) continue;
                if (string.Equals(Path.GetFileName(e.ExePath), file, StringComparison.OrdinalIgnoreCase))
                {
                    if (found != null) return null; // ambiguous
                    found = e;
                }
            }
            return found;
        }

        public static string FriendlyName(string path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "App";
            var name = Path.GetFileNameWithoutExtension(path.Trim().Trim('"'));
            return string.IsNullOrWhiteSpace(name) ? "App" : name;
        }
    }
}
