using System;
using System.IO;

namespace CustomTaskbar
{
    /// <summary>
    /// Append-only file logger at %APPDATA%\CustomTaskbar\logs\app.log.
    /// Never throws; logging must never take the taskbar down.
    /// </summary>
    public static class Logger
    {
        private static readonly object Gate = new object();
        private static string _logPath;
        private static bool _initialized;

        private const long MaxLogBytes = 2 * 1024 * 1024;

        public static void Init()
        {
            lock (Gate)
            {
                if (_initialized) return;
                try
                {
                    var dir = Path.Combine(
                        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                        "CustomTaskbar", "logs");
                    Directory.CreateDirectory(dir);
                    _logPath = Path.Combine(dir, "app.log");
                    RotateIfNeeded();
                    _initialized = true;
                }
                catch
                {
                    // Logging unavailable (e.g. profile not writable). Stay silent.
                    _logPath = null;
                    _initialized = true;
                }
            }
        }

        public static void Info(string message)
        {
            Write("INFO", message, null);
        }

        public static void Error(string message, Exception ex = null)
        {
            Write("ERROR", message, ex);
        }

        private static void Write(string level, string message, Exception ex)
        {
            try
            {
                if (!_initialized) Init();
                var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff")
                    + " [" + level + "] " + (message ?? "");
                if (ex != null)
                    line += " | " + ex.GetType().Name + ": " + ex.Message;
                lock (Gate)
                {
                    if (_logPath == null) return;
                    File.AppendAllText(_logPath, line + Environment.NewLine);
                }
            }
            catch
            {
                // Never throw from the logger.
            }
        }

        private static void RotateIfNeeded()
        {
            try
            {
                if (_logPath != null && File.Exists(_logPath)
                    && new FileInfo(_logPath).Length > MaxLogBytes)
                {
                    var old = _logPath + ".old";
                    if (File.Exists(old)) File.Delete(old);
                    File.Move(_logPath, old);
                }
            }
            catch { /* rotation is best-effort */ }
        }
    }
}
