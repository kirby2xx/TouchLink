using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;

namespace TouchLink
{
    public static class Log
    {
        static readonly object Gate = new object();
        public static string File;
        public static bool Echo;
        public static void Info(string m) => Write("INFO ", m);
        public static void Warn(string m) => Write("WARN ", m);
        static void Write(string l, string m)
        {
            var line = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff ") + l + m;
            lock (Gate)
            {
                if (Echo) Console.WriteLine(line);
                if (File == null) return;
                try
                {
                    var fi = new FileInfo(File);
                    if (fi.Exists && fi.Length > 1_000_000) { System.IO.File.Delete(File + ".1"); System.IO.File.Move(File, File + ".1"); }
                    System.IO.File.AppendAllText(File, line + "\r\n");
                }
                catch (IOException) { }
            }
        }
    }

    /// <summary>Windows DPAPI: secrets on disk can only be read by the same Windows user.</summary>
    public static class Dpapi
    {
        [StructLayout(LayoutKind.Sequential)] struct Blob { public int cb; public IntPtr pb; }
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptProtectData(ref Blob i, string d, IntPtr e, IntPtr r, IntPtr p, int f, out Blob o);
        [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)] static extern bool CryptUnprotectData(ref Blob i, IntPtr d, IntPtr e, IntPtr r, IntPtr p, int f, out Blob o);
        [DllImport("kernel32.dll")] static extern IntPtr LocalFree(IntPtr p);

        #if TEST_LINUX
        public static byte[] Protect(byte[] b) => b;
        public static byte[] Unprotect(byte[] b) => b;
#else
        public static byte[] Protect(byte[] b) => Run(b, true);
        public static byte[] Unprotect(byte[] b) => Run(b, false);
#endif
        static byte[] Run(byte[] b, bool enc)
        {
            var h = GCHandle.Alloc(b, GCHandleType.Pinned);
            try
            {
                var i = new Blob { cb = b.Length, pb = h.AddrOfPinnedObject() };
                Blob o;
                bool ok = enc ? CryptProtectData(ref i, "TouchLink", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out o)
                              : CryptUnprotectData(ref i, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 1, out o);
                if (!ok) throw new InvalidOperationException("DPAPI failed: " + Marshal.GetLastWin32Error());
                var r = new byte[o.cb]; Marshal.Copy(o.pb, r, 0, o.cb); LocalFree(o.pb); return r;
            }
            finally { h.Free(); }
        }
    }

    public sealed class Device
    {
        public static readonly string[] AllPerms = { "launch", "audio", "monitor", "input", "display", "screenshot", "system", "edit" };
        public string Id, Name, PubKey; public DateTime Paired, LastSeen;
        public HashSet<string> Perms = new HashSet<string>(AllPerms);
        public JObj ToJson(bool secret) { var o = new JObj { ["id"] = Id, ["name"] = Name, ["paired"] = Paired.ToString("o"), ["lastSeen"] = LastSeen.ToString("o"), ["perms"] = Perms.OrderBy(x => x).ToArray() }; if (secret) o["pub"] = PubKey; return o; }
    }

    public sealed class Store
    {
        public readonly string Dir;
        public readonly object Gate = new object();
        public string ServerId;
        public readonly List<Device> Devices = new List<Device>();
        public readonly List<JObj> CustomApps = new List<JObj>();   // {id,name,path}; only added on the PC itself
        public readonly List<string> GuardExtra = new List<string>(); // extra exe names that lock remote input
        public object Layout; public int LayoutRev;
        string FilePath => Path.Combine(Dir, "config.json");

        public Store(string dir)
        {
            Dir = dir; Directory.CreateDirectory(dir);
            if (File.Exists(FilePath))
            {
                try { Load(Json.ParseObj(File.ReadAllText(FilePath, Encoding.UTF8))); }
                catch (FormatException e)
                {
                    Log.Warn("Config unreadable, starting fresh (kept as config.bad.json): " + e.Message);
                    File.Copy(FilePath, Path.Combine(dir, "config.bad.json"), true);
                }
            }
            if (string.IsNullOrEmpty(ServerId)) { ServerId = Guid.NewGuid().ToString("N"); Save(); }
        }

        void Load(JObj o)
        {
            ServerId = o.Str("serverId");
            foreach (var d in o.Arr("devices").OfType<JObj>())
                Devices.Add(new Device
                {
                    Id = d.Str("id"), Name = d.Str("name"), PubKey = d.Str("pub"), Paired = Dt(d.Str("paired")), LastSeen = Dt(d.Str("lastSeen")),
                    Perms = new HashSet<string>(d.Arr("perms").OfType<string>().Where(Device.AllPerms.Contains))
                });
            CustomApps.AddRange(o.Arr("customApps").OfType<JObj>());
            GuardExtra.AddRange(o.Arr("guardExtra").OfType<string>());
            Layout = o.Obj("layout"); LayoutRev = o.Int("layoutRev");
        }
        static DateTime Dt(string s) => DateTime.TryParse(s, null, System.Globalization.DateTimeStyles.RoundtripKind, out var d) ? d : DateTime.MinValue;

        public void Save()
        {
            lock (Gate)
            {
                var o = new JObj
                {
                    ["serverId"] = ServerId, ["devices"] = Devices.Select(d => d.ToJson(true)).ToArray(), ["customApps"] = CustomApps,
                    ["guardExtra"] = GuardExtra, ["layout"] = Layout, ["layoutRev"] = LayoutRev
                };
                var tmp = FilePath + ".tmp";
                File.WriteAllText(tmp, Json.Write(o), new UTF8Encoding(false));
                if (File.Exists(FilePath)) File.Replace(tmp, FilePath, null); else File.Move(tmp, FilePath);
            }
        }
    }
}
