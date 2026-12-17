using System.Collections.Generic;

namespace CustomTaskbar
{
    /// <summary>A running application detected from real top-level windows.</summary>
    public sealed class RunningAppInfo
    {
        public string ExePath { get; set; } = "";
        public string Name { get; set; } = "";
        public List<long> WindowHandles { get; set; } = new List<long>();
        public bool IsActive { get; set; }
    }

    /// <summary>One icon slot on the bar: pinned and/or running.</summary>
    public sealed class AppEntry
    {
        public string Key { get; set; } = "";
        public string Name { get; set; } = "";
        public string ExePath { get; set; } = "";      // for icon extraction
        public PinnedApp Pin { get; set; }             // null when not pinned
        public List<long> WindowHandles { get; set; } = new List<long>();
        public bool IsActive { get; set; }
        public bool IsPinned => Pin != null;
        public bool IsRunning => WindowHandles.Count > 0;
    }
}
