using System;
using System.IO;

namespace CustomTaskbar
{
    /// <summary>
    /// Loads/saves Settings as JSON. Default path:
    /// %APPDATA%\CustomTaskbar\settings.json. Save is atomic (write a temp
    /// file in the same folder, then replace), so a crash mid-save can
    /// never leave a half-written settings file. Corrupt/missing input
    /// yields defaults via SettingsJson.DeserializeOrDefault.
    /// </summary>
    public sealed class SettingsStore
    {
        private readonly string _path;
        private readonly object _gate = new object();

        public SettingsStore(string path = null)
        {
            _path = string.IsNullOrWhiteSpace(path)
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "CustomTaskbar", "settings.json")
                : path;
        }

        public string FilePath => _path;

        public Settings Load()
        {
            try
            {
                if (!File.Exists(_path)) return new Settings();
                var json = File.ReadAllText(_path);
                return SettingsJson.DeserializeOrDefault(json);
            }
            catch (Exception ex)
            {
                Logger.Error("SettingsStore.Load failed, using defaults", ex);
                return new Settings();
            }
        }

        public void Save(Settings settings)
        {
            if (settings == null) return;
            lock (_gate)
            {
                string tmp = null;
                try
                {
                    var dir = Path.GetDirectoryName(_path);
                    if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
                    var json = SettingsJson.Serialize(settings);
                    tmp = _path + ".tmp";
                    File.WriteAllText(tmp, json);
                    if (File.Exists(_path))
                        File.Replace(tmp, _path, null);
                    else
                        File.Move(tmp, _path);
                    tmp = null; // consumed by replace/move
                }
                catch (Exception ex)
                {
                    Logger.Error("SettingsStore.Save failed", ex);
                }
                finally
                {
                    try { if (tmp != null && File.Exists(tmp)) File.Delete(tmp); }
                    catch { /* best-effort cleanup */ }
                }
            }
        }
    }
}
