using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace TouchLink
{
    public static class Gdi
    {
        [DllImport("gdi32.dll")] public static extern bool DeleteObject(IntPtr o);
        [DllImport("gdi32.dll")] static extern int GetObjectW(IntPtr h, int n, out BITMAP b);
        [DllImport("gdi32.dll")] static extern int GetDIBits(IntPtr dc, IntPtr bm, uint s, uint n, byte[] bits, ref BIH bi, uint u);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleBitmap(IntPtr dc, int w, int h);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, uint op);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int m);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [StructLayout(LayoutKind.Sequential)] struct BITMAP { public int type, w, h, stride; public short planes, bpp; public IntPtr bits; }
        [StructLayout(LayoutKind.Sequential)] struct BIH { public int size, w, h; public short planes, bpp; public int comp, img, xp, yp, used, imp; }

        static byte[] Bits(IntPtr hb, out int w, out int h)
        {
            GetObjectW(hb, Marshal.SizeOf<BITMAP>(), out var b); w = b.w; h = Math.Abs(b.h);
            var bi = new BIH { size = 40, w = w, h = -h, planes = 1, bpp = 32 }; var px = new byte[w * h * 4]; var dc = GetDC(IntPtr.Zero);
            try { if (GetDIBits(dc, hb, 0, (uint)h, px, ref bi, 0) == 0) throw new InvalidOperationException("GetDIBits failed"); } finally { ReleaseDC(IntPtr.Zero, dc); }
            return px;
        }
        public static byte[] BitmapToPng(IntPtr hb, bool alpha)
        {
            var px = Bits(hb, out int w, out int h);
            if (alpha)
            {
                bool any = false; for (int i = 3; i < px.Length; i += 4) if (px[i] != 0) { any = true; break; }
                if (!any) alpha = false;
                else for (int i = 0; i < px.Length; i += 4) { int a = px[i + 3]; if (a == 0 || a == 255) continue; for (int c = 0; c < 3; c++) px[i + c] = (byte)Math.Min(255, px[i + c] * 255 / a); } // un-premultiply
            }
            return Png.Encode(px, w, h, alpha);
        }
        /// <summary>Copies an area of the desktop, scaled to at most <paramref name="maxW"/> wide.</summary>
        public static byte[] Capture(RECT r, int maxW)
        {
            int sw = r.r - r.l, sh = r.b - r.t, w = Math.Min(sw, maxW), h = Math.Max(1, (int)((long)sh * w / sw)); var s = GetDC(IntPtr.Zero); var m = CreateCompatibleDC(s); var hb = CreateCompatibleBitmap(s, w, h); var old = SelectObject(m, hb);
            try
            {
                SetStretchBltMode(m, 4); if (!StretchBlt(m, 0, 0, w, h, s, r.l, r.t, sw, sh, 0x40CC0020)) throw new UserError("Windows refused the screen capture");
                SelectObject(m, old); return BitmapToPng(hb, false);
            }
            finally { SelectObject(m, old); DeleteObject(hb); DeleteDC(m); ReleaseDC(IntPtr.Zero, s); }
        }
    }
    [StructLayout(LayoutKind.Sequential)] public struct RECT { public int l, t, r, b; }

    /// <summary>Monitor layout through Windows, and brightness/contrast/input through DDC/CI where the monitor supports it.</summary>
    public static class Displays
    {
        static readonly Worker W = new Worker("displays", false);
        public sealed class Mon { public IntPtr H; public RECT R; public string Device, Name; public bool Primary; }

        delegate bool MonProc(IntPtr h, IntPtr dc, ref RECT r, IntPtr p);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)] struct MIEX { public int cb; public RECT mon, work; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string dev; }
        [DllImport("user32.dll")] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonProc p, IntPtr d);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetMonitorInfoW(IntPtr h, ref MIEX i);
        [DllImport("dxva2.dll")] static extern bool GetNumberOfPhysicalMonitorsFromHMONITOR(IntPtr h, out int n);
        [DllImport("dxva2.dll")] static extern bool GetPhysicalMonitorsFromHMONITOR(IntPtr h, int n, IntPtr a);
        [DllImport("dxva2.dll")] static extern bool DestroyPhysicalMonitor(IntPtr h);
        [DllImport("dxva2.dll")] static extern bool GetVCPFeatureAndVCPFeatureReply(IntPtr h, byte c, out int t, out uint cur, out uint max);
        [DllImport("dxva2.dll")] static extern bool SetVCPFeature(IntPtr h, byte c, uint v);
        [DllImport("user32.dll")] static extern int GetDisplayConfigBufferSizes(uint f, out int p, out int m);
        [DllImport("user32.dll")] static extern int QueryDisplayConfig(uint f, ref int pn, IntPtr p, ref int mn, IntPtr m, IntPtr t);
        [DllImport("user32.dll")] static extern int DisplayConfigGetDeviceInfo(IntPtr p);
        [DllImport("user32.dll")] static extern int SetDisplayConfig(int pn, IntPtr p, int mn, IntPtr m, uint f);
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct DEVMODE { [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string name; public short spec, drv, size, extra; public int fields, x, y, orient, fixedOut; public short color, duplex, yres, tt, collate; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 32)] public string form; public short log; public int bpp, w, h, flags, freq, a, b, c, d, e, f, g, i; }
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool EnumDisplaySettingsExW(string d, int m, ref DEVMODE dm, int f);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int ChangeDisplaySettingsExW(string d, ref DEVMODE dm, IntPtr h, uint f, IntPtr p);
        [DllImport("user32.dll", CharSet = CharSet.Unicode, EntryPoint = "ChangeDisplaySettingsExW")] static extern int ApplySettings(IntPtr d, IntPtr dm, IntPtr h, uint f, IntPtr p);

        public static List<Mon> All()
        {
            var l = new List<Mon>(); var names = Friendly();
            MonProc cb = (IntPtr h, IntPtr dc, ref RECT r, IntPtr p) =>
            {
                var i = new MIEX { cb = Marshal.SizeOf<MIEX>() };
                if (GetMonitorInfoW(h, ref i)) l.Add(new Mon { H = h, R = i.mon, Device = i.dev, Primary = (i.flags & 1) != 0, Name = names.TryGetValue(i.dev, out var n) && n != "" ? n : i.dev.Replace(@"\\.\", "") });
                return true;
            };
            EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, cb, IntPtr.Zero); GC.KeepAlive(cb);
            return l.OrderByDescending(m => m.Primary).ThenBy(m => m.R.l).ToList();
        }

        static Dictionary<string, string> Friendly()
        {
            var d = new Dictionary<string, string>(); if (GetDisplayConfigBufferSizes(2, out int pn, out int mn) != 0 || pn == 0) return d;
            IntPtr p = Marshal.AllocHGlobal(pn * 72), m = Marshal.AllocHGlobal(Math.Max(1, mn) * 64), b = Marshal.AllocHGlobal(420);
            try
            {
                if (QueryDisplayConfig(2, ref pn, p, ref mn, m, IntPtr.Zero) != 0) return d;
                string Get(int type, int size, IntPtr src, int strOff)
                {
                    for (int i = 0; i < 420; i += 4) Marshal.WriteInt32(b, i, 0);
                    Marshal.WriteInt32(b, 0, type); Marshal.WriteInt32(b, 4, size); Marshal.WriteInt64(b, 8, Marshal.ReadInt64(src)); Marshal.WriteInt32(b, 16, Marshal.ReadInt32(src, 8));
                    return DisplayConfigGetDeviceInfo(b) == 0 ? Marshal.PtrToStringUni(b + strOff) : null;
                }
                for (int i = 0; i < pn; i++) { var e = p + i * 72; var g = Get(1, 84, e, 20); var n = Get(2, 420, e + 20, 36); if (g != null && n != null) d[g] = n; }
            }
            finally { Marshal.FreeHGlobal(p); Marshal.FreeHGlobal(m); Marshal.FreeHGlobal(b); }
            return d;
        }

        static T Ddc<T>(Mon m, Func<IntPtr, T> f, T none)
        {
            if (!GetNumberOfPhysicalMonitorsFromHMONITOR(m.H, out int n) || n == 0) return none;
            var a = Marshal.AllocHGlobal(n * 264);
            try
            {
                if (!GetPhysicalMonitorsFromHMONITOR(m.H, n, a)) return none;
                try { return f(Marshal.ReadIntPtr(a)); } finally { for (int i = 0; i < n; i++) DestroyPhysicalMonitor(Marshal.ReadIntPtr(a, i * 264)); }
            }
            finally { Marshal.FreeHGlobal(a); }
        }

        public static JObj List() => W.Run(() => new JObj
        {
            ["monitors"] = All().Select(m => Ddc(m, h =>
            {
                object V(byte c) => GetVCPFeatureAndVCPFeatureReply(h, c, out _, out uint cur, out uint max) && max > 0 ? new JObj { ["cur"] = (double)(cur & 0xffff), ["max"] = (double)max } : null;
                var o = Base(m); o["brightness"] = V(0x10); o["contrast"] = V(0x12);
                o["input"] = GetVCPFeatureAndVCPFeatureReply(h, 0x60, out _, out uint c2, out _) ? (object)(double)(c2 & 0xff) : null;
                o["ddc"] = o["brightness"] != null || o["contrast"] != null || o["input"] != null; return o;
            }, Base(m))).ToArray()
        });
        static JObj Base(Mon m) => new JObj { ["id"] = m.Device, ["name"] = m.Name, ["primary"] = m.Primary, ["x"] = m.R.l, ["y"] = m.R.t, ["w"] = m.R.r - m.R.l, ["h"] = m.R.b - m.R.t, ["ddc"] = false };

        public static Mon Get(string id) => All().FirstOrDefault(m => id == "" ? m.Primary : m.Device == id);
        static Mon Find(string id) => All().FirstOrDefault(m => id == "" ? m.Primary : m.Device == id) ?? throw new UserError("That monitor isn't connected");

        public static void SetVcp(string id, string what, double v) => W.Run(() =>
        {
            byte c = what == "brightness" ? (byte)0x10 : what == "contrast" ? (byte)0x12 : what == "input" ? (byte)0x60 : throw new UserError("Unknown monitor control");
            var m = Find(id);
            bool ok = Ddc(m, h =>
            {
                if (c == 0x60) return new[] { 15.0, 16, 17, 18, 27 }.Contains(v) && SetVCPFeature(h, c, (uint)v);
                if (!GetVCPFeatureAndVCPFeatureReply(h, c, out _, out _, out uint max) || max == 0) return false;
                return SetVCPFeature(h, c, (uint)Math.Round(Math.Max(0, Math.Min(1, v)) * max));
            }, false);
            if (!ok) throw new UserError(m.Name + " doesn't accept this. Check that DDC/CI is on in the monitor's own menu");
            return 0;
        });

        public static void Mode(string mode) => W.Run(() =>
        {
            uint f = mode == "internal" ? 1u : mode == "clone" ? 2u : mode == "extend" ? 4u : mode == "external" ? 8u : throw new UserError("Unknown display mode");
            int r = SetDisplayConfig(0, IntPtr.Zero, 0, IntPtr.Zero, 0x80 | f); if (r != 0) throw new UserError("Windows couldn't switch the display mode (needs a second display)"); return 0;
        });

        public static void Primary(string id) => W.Run(() =>
        {
            var t = Find(id); if (t.Primary) return 0;
            foreach (var m in All())
            {
                var dm = new DEVMODE { size = (short)Marshal.SizeOf<DEVMODE>() }; if (!EnumDisplaySettingsExW(m.Device, -1, ref dm, 0)) throw new UserError("Couldn't read the display settings");
                dm.x = m.R.l - t.R.l; dm.y = m.R.t - t.R.t; dm.fields = 0x20;
                if (ChangeDisplaySettingsExW(m.Device, ref dm, IntPtr.Zero, 0x10000001 | (m.Device == t.Device ? 0x10u : 0), IntPtr.Zero) != 0) throw new UserError("Windows refused to change the main display");
            }
            ApplySettings(IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, 0, IntPtr.Zero); return 0;
        });

        /// <summary>Saves a full-size PNG on the PC and returns a small preview.</summary>
        public static JObj Screenshot(string id) => W.Run(() =>
        {
            RECT r; if (id == "all") { var a = All(); r = new RECT { l = a.Min(m => m.R.l), t = a.Min(m => m.R.t), r = a.Max(m => m.R.r), b = a.Max(m => m.R.b) }; } else r = Find(id).R;
            var dir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "TouchLink"); Directory.CreateDirectory(dir);
            var f = Path.Combine(dir, "Screenshot " + DateTime.Now.ToString("yyyy-MM-dd HH-mm-ss-fff") + ".png"); File.WriteAllBytes(f, Gdi.Capture(r, int.MaxValue));
            return new JObj { ["file"] = Path.GetFileName(f), ["preview"] = "data:image/png;base64," + Convert.ToBase64String(Gdi.Capture(r, 640)) };
        });
    }
}
