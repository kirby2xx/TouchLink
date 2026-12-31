using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace TouchLink
{
    public sealed class AppEntry { public string Id, Name, Source, Dir, IconPath, Shield, Exe; public Action Launch; }

    /// <summary>
    /// Finds installed games and apps. The phone can only launch an entry from this list by id; it can never send a path,
    /// a command line or arguments.
    /// </summary>
    public sealed class Apps
    {
        static readonly Worker W = new Worker("shell", true);
        static Dictionary<string, string> exeNames = new Dictionary<string, string>();
        readonly Store store; Dictionary<string, AppEntry> list; DateTime scanned; readonly object gate = new object();
        readonly Dictionary<string, string> icons = new Dictionary<string, string>();
        public Apps(Store s) { store = s; }

        public static string NameForExe(string exe) => exeNames.TryGetValue(exe, out var n) ? n : Regex.Replace(exe, @"\.exe$", "", RegexOptions.IgnoreCase);

        public Dictionary<string, AppEntry> List(bool refresh = false)
        {
            lock (gate)
            {
                if (list != null && !refresh && DateTime.UtcNow - scanned < TimeSpan.FromMinutes(10)) return list;
                var all = new List<AppEntry>();
                foreach (var src in new Func<IEnumerable<AppEntry>>[] { Steam, Epic, () => W.Run(Shell), Custom })
                    try { all.AddRange(src()); } catch (Exception e) { Log.Warn("app scan: " + e.Message); }
                var games = new HashSet<string>(all.Where(a => a.Source == "steam" || a.Source == "epic").Select(a => a.Name), StringComparer.OrdinalIgnoreCase);
                var d = new Dictionary<string, AppEntry>();
                foreach (var a in all.OrderBy(a => a.Name, StringComparer.OrdinalIgnoreCase))
                    if (!d.ContainsKey(a.Id) && !(a.Source == "app" && games.Contains(a.Name))) d[a.Id] = a;
                exeNames = all.Where(a => a.Exe != null).GroupBy(a => a.Exe).ToDictionary(g => g.Key, g => g.First().Name);
                scanned = DateTime.UtcNow; icons.Clear(); return list = d;
            }
        }
        public void Invalidate() { lock (gate) list = null; }

        public void Launch(string id)
        {
            if (!List().TryGetValue(id, out var a) && !List(true).TryGetValue(id, out a)) throw new UserError("That app is no longer installed");
            a.Launch(); Log.Info("Launched " + a.Name + " [" + a.Id + "]");
        }

        // ---- Steam ----
        static string SteamDir()
        {
            var p = Registry.GetValue(@"HKEY_CURRENT_USER\Software\Valve\Steam", "SteamPath", null) as string ?? Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\WOW6432Node\Valve\Steam", "InstallPath", null) as string;
            return p?.Replace('/', '\\');
        }
        static string Vdf(string t, string k) { var m = Regex.Match(t, "\"" + k + "\"\\s+\"((?:[^\"\\\\]|\\\\.)*)\"", RegexOptions.IgnoreCase); return m.Success ? m.Groups[1].Value.Replace("\\\\", "\\") : null; }

        static IEnumerable<AppEntry> Steam()
        {
            var root = SteamDir(); if (root == null || !Directory.Exists(root)) yield break;
            var libs = new HashSet<string>(StringComparer.OrdinalIgnoreCase) { root };
            var lf = Path.Combine(root, @"steamapps\libraryfolders.vdf");
            if (File.Exists(lf)) foreach (Match m in Regex.Matches(File.ReadAllText(lf), "\"path\"\\s+\"([^\"]+)\"")) libs.Add(m.Groups[1].Value.Replace("\\\\", "\\"));
            foreach (var l in libs)
            {
                var sa = Path.Combine(l, "steamapps"); if (!Directory.Exists(sa)) continue;
                foreach (var f in Directory.GetFiles(sa, "appmanifest_*.acf"))
                {
                    var t = File.ReadAllText(f); var id = Vdf(t, "appid"); var name = Vdf(t, "name"); var flags = Vdf(t, "StateFlags");
                    if (id == null || name == null || !Regex.IsMatch(id, @"^\d+$") || id == "228980" || Regex.IsMatch(name, @"^(Proton |Steam Linux Runtime|Steamworks Common)")) continue;
                    if (int.TryParse(flags, out var fl) && (fl & 4) == 0) continue; // not fully installed
                    var dir = Path.Combine(sa, "common", Vdf(t, "installdir") ?? "?");
                    yield return new AppEntry { Id = "steam:" + id, Name = name, Source = "steam", Dir = dir, Shield = Guard.ForFolder(dir), IconPath = SteamArt(root, id), Launch = () => Exec("steam://rungameid/" + id) };
                }
            }
        }
        static string SteamArt(string root, string id)
        {
            var c = Path.Combine(root, @"appcache\librarycache"); if (!Directory.Exists(c)) return null;
            foreach (var n in new[] { "library_600x900.jpg", "header.jpg", "library_header.jpg" })
            {
                var p = Path.Combine(c, id + "_" + n); if (File.Exists(p)) return p;
                var d = Path.Combine(c, id); if (!Directory.Exists(d)) continue;
                p = Directory.GetFiles(d, n, SearchOption.AllDirectories).FirstOrDefault(); if (p != null) return p;
            }
            return null;
        }

        // ---- Epic ----
        static IEnumerable<AppEntry> Epic()
        {
            var d = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), @"Epic\EpicGamesLauncher\Data\Manifests");
            if (!Directory.Exists(d)) yield break;
            foreach (var f in Directory.GetFiles(d, "*.item"))
            {
                JObj o; try { o = Json.ParseObj(File.ReadAllText(f)); } catch (FormatException) { continue; }
                string ns = o.Str("CatalogNamespace"), item = o.Str("CatalogItemId"), app = o.Str("AppName"), name = o.Str("DisplayName"), dir = o.Str("InstallLocation");
                if (app == "" || name == "" || o.Bool("bIsIncompleteInstall") || !o.Bool("bIsApplication", true) || (o.Str("MainGameAppName") != "" && o.Str("MainGameAppName") != app)) continue;
                var url = "com.epicgames.launcher://apps/" + (ns != "" && item != "" ? Uri.EscapeDataString(ns + ":" + item + ":" + app) : Uri.EscapeDataString(app)) + "?action=launch&silent=true";
                var exe = o.Str("LaunchExecutable");
                yield return new AppEntry { Id = "epic:" + app, Name = name, Source = "epic", Dir = dir, Shield = Guard.ForFolder(dir), IconPath = exe == "" ? null : Path.Combine(dir, exe), Exe = exe == "" ? null : Path.GetFileName(exe).ToLowerInvariant(), Launch = () => Exec(url) };
            }
        }

        // ---- Everything in the Windows Start menu (desktop, Store and Xbox apps) ----
        static readonly Regex Junk = new Regex(@"uninstall|readme|release notes|\bhelp\b|documentation|website|license|changelog", RegexOptions.IgnoreCase);
        static List<AppEntry> Shell()
        {
            var r = new List<AppEntry>();
            var iid = typeof(IShellItem2).GUID;
            if (SHCreateItemFromParsingName("shell:AppsFolder", IntPtr.Zero, ref iid, out var fo) == 0 && fo is IShellItem2 folder)
            {
                var bh = new Guid("94f60519-2850-4924-aa5a-d15e84868039"); var ie = typeof(IEnumShellItems).GUID;
                if (folder.BindToHandler(IntPtr.Zero, ref bh, ref ie, out var eo) == 0 && eo is IEnumShellItems en)
                    while (en.Next(1, out var it, out int got) == 0 && got == 1)
                    {
                        var name = Name(it, 0); var aumid = Name(it, unchecked((int)0x80018001)); if (name == null || aumid == null || aumid.StartsWith("http", StringComparison.OrdinalIgnoreCase) || Junk.IsMatch(name)) continue;
                        string target = null; var pk = new PropKey { fmt = new Guid("B9B4B3FC-2B51-4A42-B5D8-324146AFCF25"), pid = 2 };
                        if (it is IShellItem2 i2 && i2.GetString(ref pk, out var sp) == 0) { target = Marshal.PtrToStringUni(sp); Marshal.FreeCoTaskMem(sp); }
                        if (target != null && !target.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && !target.EndsWith(".msc", StringComparison.OrdinalIgnoreCase)) continue;
                        r.Add(new AppEntry { Id = "app:" + aumid, Name = name, Source = "app", IconPath = "shell:AppsFolder\\" + aumid, Exe = target == null ? null : Path.GetFileName(target).ToLowerInvariant(), Launch = () => Exec("shell:AppsFolder\\" + aumid) });
                    }
            }
            if (r.Count > 0) return r;
            // Fallback: Start menu shortcuts
            foreach (var root in new[] { Environment.SpecialFolder.CommonPrograms, Environment.SpecialFolder.Programs }.Select(Environment.GetFolderPath).Where(p => !string.IsNullOrEmpty(p) && Directory.Exists(p)))
                foreach (var f in Directory.GetFiles(root, "*.lnk", SearchOption.AllDirectories))
                {
                    var n = Path.GetFileNameWithoutExtension(f); if (Junk.IsMatch(n)) continue;
                    r.Add(new AppEntry { Id = "app:" + f.Substring(root.Length + 1), Name = n, Source = "app", IconPath = f, Launch = () => Exec(f) });
                }
            return r;
        }
        static string Name(IShellItem2 i, int k) { if (i.GetDisplayName(k, out var p) != 0) return null; var s = Marshal.PtrToStringUni(p); Marshal.FreeCoTaskMem(p); return s; }

        IEnumerable<AppEntry> Custom()
        {
            JObj[] c; lock (store.Gate) c = store.CustomApps.ToArray();
            return c.Where(a => File.Exists(a.Str("path"))).Select(a => new AppEntry { Id = a.Str("id"), Name = a.Str("name"), Source = "custom", IconPath = a.Str("path"), Exe = Path.GetFileName(a.Str("path")).ToLowerInvariant(), Shield = Guard.ForFolder(Path.GetDirectoryName(a.Str("path"))), Launch = () => Exec(a.Str("path")) }).ToList();
        }

        static void Exec(string target) => W.Run(() =>
        {
            var i = new SEI { cb = Marshal.SizeOf<SEI>(), mask = 0x400 | 0x100, file = target, show = 1, dir = Path.IsPathRooted(target) ? Path.GetDirectoryName(target) : null };
            if (!ShellExecuteExW(ref i)) { int e = Marshal.GetLastWin32Error(); throw new UserError(e == 1223 ? "Cancelled on the PC" : "Windows couldn't start it (error " + e + ")"); }
            return 0;
        });

        // ---- Icons ----
        public string Icon(string id)
        {
            AppEntry a; lock (gate) { if (icons.TryGetValue(id, out var c)) return c; if (!List().TryGetValue(id, out a)) return null; }
            string r = null;
            try
            {
                if (a.IconPath != null && a.IconPath.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase)) { if (new FileInfo(a.IconPath).Length < 1_500_000) r = "data:image/jpeg;base64," + Convert.ToBase64String(File.ReadAllBytes(a.IconPath)); }
                else if (a.IconPath != null) { var png = W.Run(() => ShellIcon(a.IconPath, 128)); if (png != null) r = "data:image/png;base64," + Convert.ToBase64String(png); }
            }
            catch (Exception e) { Log.Warn("icon " + id + ": " + e.Message); }
            lock (gate) icons[id] = r; return r;
        }
        static byte[] ShellIcon(string path, int px)
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref iid, out var o) != 0) return null;
            if (((IShellItemImageFactory)o).GetImage(new SIZE { w = px, h = px }, 4 | 1, out var hb) != 0 || hb == IntPtr.Zero) return null;
            try { return Gdi.BitmapToPng(hb, true); } finally { Gdi.DeleteObject(hb); }
        }

        /// <summary>Native file picker, shown on the PC only.</summary>
        static readonly Worker Picker = new Worker("picker", true);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        public static string PickExe() => Picker.Run(() =>
        {
            var o = new OFN { size = Marshal.SizeOf<OFN>(), owner = GetForegroundWindow(), filter = "Apps and shortcuts\0*.exe;*.lnk\0\0", file = Marshal.AllocHGlobal(2048), max = 1024, title = "Choose an app for TouchLink", flags = 0x80000 | 0x1000 | 0x800 | 8 | 0x100000 };
            try { Marshal.WriteInt16(o.file, 0); return GetOpenFileNameW(ref o) ? Marshal.PtrToStringUni(o.file) : null; } finally { Marshal.FreeHGlobal(o.file); }
        });

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct OFN { public int size; public IntPtr owner, inst; public string filter; public IntPtr cf; public int mcf, fi; public IntPtr file; public int max; public IntPtr ft; public int mft; public string idir, title; public int flags; public short fo, fe; public string ext; public IntPtr cd, hook; public string tpl; public IntPtr r; public int r2, fx; }
        [DllImport("comdlg32.dll", CharSet = CharSet.Unicode)] static extern bool GetOpenFileNameW(ref OFN o);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct SEI { public int cb; public uint mask; public IntPtr hwnd; public string verb, file, par, dir; public int show; public IntPtr inst, idl; public string cls; public IntPtr hk; public uint hot; public IntPtr icon, proc; }
        [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern bool ShellExecuteExW(ref SEI i);
        [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SHCreateItemFromParsingName(string p, IntPtr bc, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o);
        [StructLayout(LayoutKind.Sequential)] struct SIZE { public int w, h; }
        [StructLayout(LayoutKind.Sequential, Pack = 4)] struct PropKey { public Guid fmt; public int pid; }
        [ComImport, Guid("7E9FB0D3-919F-4307-AB2E-9B1860310C93"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItem2
        {
            [PreserveSig] int BindToHandler(IntPtr bc, ref Guid bh, ref Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object o); [PreserveSig] int GetParent(out IntPtr p);
            [PreserveSig] int GetDisplayName(int k, out IntPtr n); [PreserveSig] int GetAttributes(int m, out int a); [PreserveSig] int Compare(IntPtr i, int h, out int o);
            [PreserveSig] int GetPropertyStore(int f, ref Guid i, out IntPtr p); [PreserveSig] int GetPropertyStoreWithCreateObject(int f, IntPtr u, ref Guid i, out IntPtr p); [PreserveSig] int GetPropertyStoreForKeys(IntPtr k, int c, int f, ref Guid i, out IntPtr p);
            [PreserveSig] int GetPropertyDescriptionList(IntPtr k, ref Guid i, out IntPtr p); [PreserveSig] int Update(IntPtr b); [PreserveSig] int GetProperty(ref PropKey k, IntPtr v); [PreserveSig] int GetCLSID(ref PropKey k, out Guid g);
            [PreserveSig] int GetFileTime(ref PropKey k, out long t); [PreserveSig] int GetInt32(ref PropKey k, out int i); [PreserveSig] int GetString(ref PropKey k, out IntPtr s);
        }
        [ComImport, Guid("70629033-E363-4A28-A567-0DB78006E6D7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IEnumShellItems { [PreserveSig] int Next(int n, out IShellItem2 i, out int got); }
        [ComImport, Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IShellItemImageFactory { [PreserveSig] int GetImage(SIZE s, int f, out IntPtr hb); }
    }
}
