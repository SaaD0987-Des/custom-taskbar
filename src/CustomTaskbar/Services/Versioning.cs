using System;

namespace CustomTaskbar
{
    /// <summary>Pure semantic-version compare for the GitHub updater. Unit-testable.</summary>
    public static class Versioning
    {
        public static bool TryParse(string text, out Version version)
        {
            version = null;
            if (string.IsNullOrWhiteSpace(text)) return false;
            var t = text.Trim();
            if (t.StartsWith("v", StringComparison.OrdinalIgnoreCase)) t = t.Substring(1);
            int dash = t.IndexOf('-');
            if (dash >= 0) t = t.Substring(0, dash); // strip prerelease for compare
            int plus = t.IndexOf('+');
            if (plus >= 0) t = t.Substring(0, plus);
            var parts = t.Split('.');
            if (parts.Length < 1 || parts.Length > 4) return false;
            var nums = new int[4];
            for (int i = 0; i < parts.Length; i++)
            {
                int n;
                if (!int.TryParse(parts[i], out n) || n < 0) return false;
                nums[i] = n;
            }
            version = new Version(nums[0], nums[1], nums[2], nums[3]);
            return true;
        }

        /// <summary>True when latest is strictly newer than current. Unparseable = false.</summary>
        public static bool IsNewer(string current, string latest)
        {
            Version c, l;
            if (!TryParse(current, out c) || !TryParse(latest, out l)) return false;
            return l > c;
        }

        public static string CurrentVersion =>
            typeof(Versioning).Assembly.GetName().Version?.ToString(3) ?? "0.1.0";
    }
}
