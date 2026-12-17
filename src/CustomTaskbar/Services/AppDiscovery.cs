using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;

namespace CustomTaskbar
{
    /// <summary>
    /// Reads the real apps the user pinned to the Windows taskbar and
    /// resolves .lnk shortcuts to their targets via IShellLink COM.
    /// A shortcut whose target cannot be resolved (e.g. a Store/UWP pin
    /// with no file target) keeps the .lnk path itself, so launching it
    /// through the shell still works.
    /// </summary>
    public static class AppDiscovery
    {
        /// <summary>
        /// Pinned apps from
        /// %APPDATA%\Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar.
        /// Windows keeps the visual pin order in a binary registry blob
        /// (Taskband\Favorites) that is not documented; shortcuts are
        /// returned sorted by name instead of guessing at that format.
        /// </summary>
        public static List<PinnedApp> ReadWindowsPinned()
        {
            var result = new List<PinnedApp>();
            try
            {
                var dir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    "Microsoft", "Internet Explorer", "Quick Launch",
                    "User Pinned", "TaskBar");
                if (!Directory.Exists(dir)) return result;

                var files = Directory.GetFiles(dir, "*.lnk");
                Array.Sort(files, StringComparer.OrdinalIgnoreCase);
                var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var file in files)
                {
                    var pin = FromFile(file);
                    if (pin == null || string.IsNullOrWhiteSpace(pin.Path)) continue;
                    if (!seen.Add(pin.Key)) continue;
                    result.Add(pin);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("AppDiscovery.ReadWindowsPinned failed", ex);
            }
            return result;
        }

        /// <summary>
        /// Builds a PinnedApp from any file the user picked (.lnk, .exe,
        /// or anything launchable). Returns null only for empty input.
        /// </summary>
        public static PinnedApp FromFile(string path)
        {
            try
            {
                if (string.IsNullOrWhiteSpace(path)) return null;
                path = path.Trim().Trim('"');
                var pin = new PinnedApp
                {
                    Name = AppMerge.FriendlyName(path),
                    Path = path,
                    Arguments = "",
                    WorkingDirectory = ""
                };

                if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
                    && File.Exists(path))
                {
                    string target, args, workDir;
                    if (TryResolveShortcut(path, out target, out args, out workDir)
                        && !string.IsNullOrWhiteSpace(target))
                    {
                        pin.Path = target;
                        pin.Arguments = args ?? "";
                        pin.WorkingDirectory = workDir ?? "";
                        // Keep the shortcut's display name: that is the name
                        // the user pinned it under.
                    }
                    // Unresolvable target: keep the .lnk path (see class doc).
                }
                return pin;
            }
            catch (Exception ex)
            {
                Logger.Error("AppDiscovery.FromFile failed for " + path, ex);
                return null;
            }
        }

        private static bool TryResolveShortcut(string lnkPath,
            out string target, out string arguments, out string workingDirectory)
        {
            target = null;
            arguments = null;
            workingDirectory = null;
            object linkObj = null;
            try
            {
                var clsid = new Guid("00021401-0000-0000-C000-000000000046"); // CLSID_ShellLink
                var type = Type.GetTypeFromCLSID(clsid);
                if (type == null) return false;
                linkObj = Activator.CreateInstance(type);
                var persist = (IPersistFile)linkObj;
                if (persist.Load(lnkPath, 0) != 0) return false;

                var link = (IShellLinkW)linkObj;
                var sb = new StringBuilder(1024);
                NativeMethods.WIN32_FIND_DATAW fd;
                if (link.GetPath(sb, sb.Capacity, out fd, 0) != 0) return false;
                target = sb.ToString();

                sb.Length = 0;
                if (link.GetArguments(sb, sb.Capacity) == 0) arguments = sb.ToString();
                sb.Length = 0;
                if (link.GetWorkingDirectory(sb, sb.Capacity) == 0)
                    workingDirectory = sb.ToString();
                return !string.IsNullOrWhiteSpace(target);
            }
            catch (Exception ex)
            {
                Logger.Error("AppDiscovery: shortcut resolve failed for " + lnkPath, ex);
                return false;
            }
            finally
            {
                if (linkObj != null && Marshal.IsComObject(linkObj))
                    Marshal.ReleaseComObject(linkObj);
            }
        }

        [ComImport, Guid("000214F9-0000-0000-C000-000000000046"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IShellLinkW
        {
            [PreserveSig] int GetPath([MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszFile,
                int cchMaxPath, out NativeMethods.WIN32_FIND_DATAW pfd, uint fFlags);
            [PreserveSig] int GetIDList(out IntPtr ppidl);
            [PreserveSig] int SetIDList(IntPtr pidl);
            [PreserveSig] int GetDescription([MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszName, int cchMaxName);
            [PreserveSig] int SetDescription([MarshalAs(UnmanagedType.LPWStr)] string pszName);
            [PreserveSig] int GetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszDir, int cchMaxPath);
            [PreserveSig] int SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string pszDir);
            [PreserveSig] int GetArguments([MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszArgs, int cchMaxPath);
            [PreserveSig] int SetArguments([MarshalAs(UnmanagedType.LPWStr)] string pszArgs);
            [PreserveSig] int GetHotkey(out short pwHotkey);
            [PreserveSig] int SetHotkey(short wHotkey);
            [PreserveSig] int GetShowCmd(out int piShowCmd);
            [PreserveSig] int SetShowCmd(int iShowCmd);
            [PreserveSig] int GetIconLocation([MarshalAs(UnmanagedType.LPWStr)] StringBuilder pszIconPath,
                int cchIconPath, out int piIcon);
            [PreserveSig] int SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string pszIconPath, int iIcon);
            [PreserveSig] int SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string pszPathRel, uint dwReserved);
            [PreserveSig] int Resolve(IntPtr hwnd, uint fFlags);
            [PreserveSig] int SetPath([MarshalAs(UnmanagedType.LPWStr)] string pszFile);
        }

        [ComImport, Guid("0000010B-0000-0000-C000-000000000046"),
         InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IPersistFile
        {
            [PreserveSig] int GetClassID(out Guid pClassID);
            [PreserveSig] int IsDirty();
            [PreserveSig] int Load([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, uint dwMode);
            [PreserveSig] int Save([MarshalAs(UnmanagedType.LPWStr)] string pszFileName, bool fRemember);
            [PreserveSig] int SaveCompleted([MarshalAs(UnmanagedType.LPWStr)] string pszFileName);
            [PreserveSig] int GetCurFile([MarshalAs(UnmanagedType.LPWStr)] out string ppszFileName);
        }
    }
}
