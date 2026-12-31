using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;

namespace TouchLink
{
    /// <summary>
    /// Live picture of one monitor for one phone. Uses the ordinary Windows desktop copy (GDI), nothing inside other programs.
    /// Game Guard and the phone's permission are checked before every frame. Unchanged frames aren't sent, and the phone
    /// acknowledges each one, so a slow network lowers the frame rate instead of building up delay.
    /// </summary>
    public sealed class ScreenStream : IDisposable
    {
        readonly Session s; readonly Guard guard; readonly Action onEnd; readonly object gate = new object(); volatile bool stop; int inFlight, ackAt;
        string monitor; double zoom = 1, aspect = 1; int px = 1000; bool force;
        IntPtr dc, dib, old, bits; int bw, bh; Jpeg jpeg; ulong lastHash; double cx = -1, cy = -1; string state = "?", lastCur;

        public ScreenStream(Session s, Guard g, JObj p, Action onEnd) { this.s = s; guard = g; this.onEnd = onEnd; View(p); new Thread(Loop) { IsBackground = true, Name = "screen" }.Start(); }
        public void View(JObj p) { lock (gate) { monitor = p.Str("id"); zoom = Math.Max(1, Math.Min(4, p.Num("zoom", 1))); aspect = Math.Max(.2, Math.Min(5, p.Num("aspect", 1))); px = Math.Max(320, Math.Min(1920, p.Int("px", 1000))); force = true; } }
        public void Ack() { if (Interlocked.Decrement(ref inFlight) < 0) Interlocked.Exchange(ref inFlight, 0); ackAt = Environment.TickCount; }
        public void Dispose() => stop = true;

        void Loop()
        {
            try
            {
                jpeg = new Jpeg(); Displays.Mon mon = null; int monAt = 0, frameAt = Environment.TickCount, still = 0; string monId = null;
                while (!stop)
                {
                    int t0 = Environment.TickCount; string id; double z, a; int w; bool f;
                    lock (gate) { id = monitor; z = zoom; a = aspect; w = px; f = force; }
                    string why = !s.Can("screenshot") ? "Seeing the screen is turned off for this phone" : guard.Reason is string r ? "Paused by Game Guard while " + r + " is running" : !DesktopVisible() ? "Your PC is locked or showing a security prompt" : null;
                    if (why == null && (mon == null || id != monId || unchecked(t0 - monAt) > 2000)) { mon = Displays.Get(id); monId = id; monAt = t0; if (mon == null) why = "That monitor isn't connected"; }
                    if (why != state) { state = why; Event("screen", why); lastCur = null; lock (gate) force = f = true; }
                    if (why != null) { mon = null; Thread.Sleep(300); continue; }

                    double mw = mon.R.r - mon.R.l, mh = mon.R.b - mon.R.t; var ci = new CI { cb = Marshal.SizeOf<CI>() }; bool have = GetCursorInfo(ref ci);
                    double ux = (ci.x - mon.R.l) / mw, uy = (ci.y - mon.R.t) / mh; bool on = have && (ci.flags & 1) != 0 && ux >= 0 && ux < 1 && uy >= 0 && uy < 1;
                    var cur = on ? ((int)(ux * 65535)) + "," + (int)(uy * 65535) : "";
                    if (cur != lastCur) { lastCur = cur; still = 0; Event("cursor", on ? new[] { Math.Round(ux, 5), Math.Round(uy, 5) } : null); }

                    if (f || unchecked(t0 - frameAt) >= 0)
                    {
                        if (Volatile.Read(ref inFlight) >= 2 && unchecked(t0 - ackAt) > 3000) Interlocked.Exchange(ref inFlight, 0);
                        if (Volatile.Read(ref inFlight) < 2)
                        {
                            bool sent = Frame(mon, z, a, w, f, on, ux, uy); if (f) lock (gate) force = false;
                            still = sent ? 0 : still + 1; frameAt = t0 + (still > 12 ? 160 : 70);
                        }
                    }
                    Thread.Sleep(Math.Max(5, 30 - unchecked(Environment.TickCount - t0)));
                }
            }
            catch (Exception e) { Log.Warn("screen: " + e); Event("screen", "The live view stopped because of a problem on the PC"); }
            finally { Release(); jpeg?.Dispose(); onEnd(); }
        }

        void Event(string k, object d) { if (!stop) s.Ws.Send(new JObj { ["t"] = "ev", ["k"] = k, ["d"] = d }).GetAwaiter().GetResult(); }

        unsafe bool Frame(Displays.Mon m, double z, double a, int maxW, bool force, bool on, double ux, double uy)
        {
            int mw = m.R.r - m.R.l, mh = m.R.b - m.R.t; double w = 1, h = 1;                              // crop size as a fraction of the monitor
            if (z > 1.01) { double pw = mw / z, ph = pw / a; if (ph > mh) { ph = mh; pw = Math.Min(mw, ph * a); } w = pw / mw; h = ph / mh; }
            if (cx < 0) { cx = on ? ux : .5; cy = on ? uy : .5; }
            if (on) { cx = Follow(cx, ux, w); cy = Follow(cy, uy, h); }                                       // the zoomed view follows the pointer
            cx = Math.Max(w / 2, Math.Min(1 - w / 2, cx)); cy = Math.Max(h / 2, Math.Min(1 - h / 2, cy));
            int sx = (int)((cx - w / 2) * mw), sy = (int)((cy - h / 2) * mh), sw = Math.Max(1, (int)(w * mw)), sh = Math.Max(1, (int)(h * mh)), dw = Math.Min(sw, maxW), dh = Math.Max(1, (int)((long)sh * dw / sw));
            if (dw != bw || dh != bh) Allocate(dw, dh);
            var src = GetDC(IntPtr.Zero);
            try { SetStretchBltMode(dc, 4); if (!StretchBlt(dc, 0, 0, dw, dh, src, m.R.l + sx, m.R.t + sy, sw, sh, 0x00CC0020)) return false; GdiFlush(); }
            finally { ReleaseDC(IntPtr.Zero, src); }
            ulong hash = 14695981039346656037UL ^ (ulong)sx ^ ((ulong)sy << 20); var q = (ulong*)bits; long n = (long)dw * dh / 2; for (long i = 0; i < n; i++) hash = (hash ^ q[i]) * 1099511628211UL;
            if (hash == lastHash && !force) return false; lastHash = hash;
            var j = jpeg.Encode(bits, dw, dh); var b = new byte[8 + j.Length];
            U16(b, 0, (double)sx / mw); U16(b, 2, (double)sy / mh); U16(b, 4, (double)sw / mw); U16(b, 6, (double)sh / mh); Buffer.BlockCopy(j, 0, b, 8, j.Length);
            Interlocked.Increment(ref inFlight); if (Volatile.Read(ref inFlight) == 1) ackAt = Environment.TickCount;
            s.Ws.SendBinary(b).GetAwaiter().GetResult(); return true;
        }
        static double Follow(double c, double p, double size) { double d = size * .25; return p > c + d ? p - d : p < c - d ? p + d : c; }
        static void U16(byte[] b, int o, double v) { int x = (int)Math.Round(Math.Max(0, Math.Min(1, v)) * 65535); b[o] = (byte)x; b[o + 1] = (byte)(x >> 8); }

        void Allocate(int w, int h)
        {
            Release(); var s0 = GetDC(IntPtr.Zero); dc = CreateCompatibleDC(s0); var bi = new BIH { size = 40, w = w, h = -h, planes = 1, bpp = 32 };
            dib = CreateDIBSection(s0, ref bi, 0, out bits, IntPtr.Zero, 0); ReleaseDC(IntPtr.Zero, s0); if (dib == IntPtr.Zero) throw new InvalidOperationException("No memory for the screen image");
            old = SelectObject(dc, dib); bw = w; bh = h; lastHash = 0;
        }
        void Release() { if (dc == IntPtr.Zero) return; SelectObject(dc, old); Gdi.DeleteObject(dib); DeleteDC(dc); dc = IntPtr.Zero; bw = 0; }

        static bool DesktopVisible() { var d = OpenInputDesktop(0, false, 1); if (d == IntPtr.Zero) return false; var b = new char[64]; bool ok = GetUserObjectInformationW(d, 2, b, 128, out _); CloseDesktop(d); return !ok || new string(b).Split('\0')[0].Equals("Default", StringComparison.OrdinalIgnoreCase); }

        [StructLayout(LayoutKind.Sequential)] struct CI { public int cb, flags; public IntPtr h; public int x, y; }
        [StructLayout(LayoutKind.Sequential)] struct BIH { public int size, w, h; public short planes, bpp; public int comp, img, xp, yp, used, imp; }
        [DllImport("user32.dll")] static extern bool GetCursorInfo(ref CI c);
        [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint f, bool i, uint a);
        [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr d);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformationW(IntPtr h, int i, [Out] char[] b, int n, out int need);
        [DllImport("user32.dll")] static extern IntPtr GetDC(IntPtr h);
        [DllImport("user32.dll")] static extern int ReleaseDC(IntPtr h, IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateCompatibleDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern bool DeleteDC(IntPtr dc);
        [DllImport("gdi32.dll")] static extern IntPtr CreateDIBSection(IntPtr dc, ref BIH b, uint u, out IntPtr bits, IntPtr s, uint o);
        [DllImport("gdi32.dll")] static extern IntPtr SelectObject(IntPtr dc, IntPtr o);
        [DllImport("gdi32.dll")] static extern int SetStretchBltMode(IntPtr dc, int m);
        [DllImport("gdi32.dll")] static extern bool GdiFlush();
        [DllImport("gdi32.dll")] static extern bool StretchBlt(IntPtr d, int x, int y, int w, int h, IntPtr s, int sx, int sy, int sw, int sh, uint op);
    }

    /// <summary>JPEG encoding with GDI+, which is part of Windows.</summary>
    sealed class Jpeg : IDisposable
    {
        IntPtr token; readonly IntPtr par, quality; Guid clsid = new Guid("557CF401-1A04-11D3-9A73-0000F81EF32E");
        public Jpeg(int q = 62)
        {
            var i = new SI { ver = 1 }; Check(GdiplusStartup(out token, ref i, IntPtr.Zero)); quality = Marshal.AllocHGlobal(4); Marshal.WriteInt32(quality, q);
            par = Marshal.AllocHGlobal(40); Marshal.WriteInt64(par, 1); Marshal.Copy(new Guid("1D5BE4B5-FA4A-452D-9CDD-5DB35105E7EB").ToByteArray(), 0, par + 8, 16); Marshal.WriteInt32(par, 24, 1); Marshal.WriteInt32(par, 28, 4); Marshal.WriteIntPtr(par, 32, quality);
        }
        public byte[] Encode(IntPtr bits, int w, int h)
        {
            Check(GdipCreateBitmapFromScan0(w, h, w * 4, 0x22009, bits, out var bm)); IStreamLite st = null;
            try
            {
                Marshal.ThrowExceptionForHR(CreateStreamOnHGlobal(IntPtr.Zero, true, out st)); Check(GdipSaveImageToStream(bm, st, ref clsid, par));
                Marshal.ThrowExceptionForHR(st.Seek(0, 2, out long len)); Marshal.ThrowExceptionForHR(st.Seek(0, 0, out _)); var b = new byte[len]; Marshal.ThrowExceptionForHR(st.Read(b, b.Length, out int got)); if (got != b.Length) throw new InvalidOperationException("JPEG read failed"); return b;
            }
            finally { GdipDisposeImage(bm); if (st != null) Marshal.ReleaseComObject(st); }
        }
        static void Check(int s) { if (s != 0) throw new InvalidOperationException("GDI+ error " + s); }
        public void Dispose() { Marshal.FreeHGlobal(par); Marshal.FreeHGlobal(quality); GdiplusShutdown(token); }

        [ComImport, Guid("0000000C-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IStreamLite { [PreserveSig] int Read([Out, MarshalAs(UnmanagedType.LPArray, SizeParamIndex = 1)] byte[] b, int n, out int got); [PreserveSig] int Write(IntPtr b, int n, IntPtr w); [PreserveSig] int Seek(long o, int from, out long pos); }
        [StructLayout(LayoutKind.Sequential)] struct SI { public uint ver; public IntPtr dbg; public int a, b; }
        [DllImport("gdiplus.dll")] static extern int GdiplusStartup(out IntPtr t, ref SI i, IntPtr o);
        [DllImport("gdiplus.dll")] static extern void GdiplusShutdown(IntPtr t);
        [DllImport("gdiplus.dll")] static extern int GdipCreateBitmapFromScan0(int w, int h, int stride, int fmt, IntPtr bits, out IntPtr b);
        [DllImport("gdiplus.dll")] static extern int GdipSaveImageToStream(IntPtr b, IStreamLite s, ref Guid c, IntPtr p);
        [DllImport("gdiplus.dll")] static extern int GdipDisposeImage(IntPtr b);
        [DllImport("ole32.dll")] static extern int CreateStreamOnHGlobal(IntPtr h, bool d, out IStreamLite s);
    }
}
