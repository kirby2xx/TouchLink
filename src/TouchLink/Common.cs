using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Runtime.ExceptionServices;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;

namespace TouchLink
{
    /// <summary>An error whose message is meant to be shown on the phone.</summary>
    public sealed class UserError : Exception { public UserError(string m) : base(m) { } }

    /// <summary>One dedicated thread, so COM objects and slow hardware calls stay off the network threads.</summary>
    public sealed class Worker
    {
        readonly BlockingCollection<Action> q = new BlockingCollection<Action>(); readonly Thread t;
        public Worker(string name, bool sta)
        {
            t = new Thread(() => { foreach (var a in q.GetConsumingEnumerable()) a(); }) { IsBackground = true, Name = name };
            t.TrySetApartmentState(sta ? ApartmentState.STA : ApartmentState.MTA); t.Start();
        }
        public T Run<T>(Func<T> f)
        {
            if (Thread.CurrentThread == t) return f();
            var tcs = new TaskCompletionSource<T>(TaskCreationOptions.RunContinuationsAsynchronously);
            q.Add(() => { try { tcs.SetResult(f()); } catch (Exception e) { tcs.SetException(e); } });
            try { return tcs.Task.GetAwaiter().GetResult(); } catch (AggregateException e) { ExceptionDispatchInfo.Capture(e.InnerException).Throw(); throw; }
        }
    }

    public static class Procs
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        struct PE { public int size; public uint usage; public uint pid; public IntPtr heap; public uint module; public uint threads; public uint parent; public int pri; public uint flags; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string exe; }
        [DllImport("kernel32.dll", SetLastError = true)] static extern IntPtr CreateToolhelp32Snapshot(uint f, uint pid);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32FirstW(IntPtr h, ref PE e);
        [DllImport("kernel32.dll", CharSet = CharSet.Unicode)] static extern bool Process32NextW(IntPtr h, ref PE e);
        [DllImport("kernel32.dll")] static extern bool CloseHandle(IntPtr h);

        /// <summary>
        /// Names of running processes from a system snapshot. This is a kernel-provided list: no process is opened,
        /// so games and anti-cheat software never see a handle from TouchLink.
        /// </summary>
        public static Dictionary<uint, string> Snapshot()
        {
            var r = new Dictionary<uint, string>(); var h = CreateToolhelp32Snapshot(2, 0);
            if (h == new IntPtr(-1)) throw new InvalidOperationException("Process list unavailable");
            try { var e = new PE { size = Marshal.SizeOf<PE>() }; if (Process32FirstW(h, ref e)) do r[e.pid] = e.exe; while (Process32NextW(h, ref e)); }
            finally { CloseHandle(h); }
            return r;
        }
    }

    public static class Png
    {
        static readonly uint[] Crc = MakeCrc();
        static uint[] MakeCrc() { var t = new uint[256]; for (uint n = 0; n < 256; n++) { uint c = n; for (int k = 0; k < 8; k++) c = (c & 1) != 0 ? 0xEDB88320 ^ (c >> 1) : c >> 1; t[n] = c; } return t; }

        /// <summary>Encodes top-down BGRA pixels.</summary>
        public static byte[] Encode(byte[] bgra, int w, int h, bool alpha)
        {
            int bpp = alpha ? 4 : 3; var raw = new byte[h * (w * bpp + 1)]; int o = 0;
            for (int y = 0; y < h; y++)
            {
                raw[o++] = 1; int row = y * w * 4;                               // "Sub" filter: good for screenshots
                byte pr = 0, pg = 0, pb = 0, pa = 0;
                for (int x = 0; x < w; x++)
                {
                    int i = row + x * 4; byte b = bgra[i], g = bgra[i + 1], r = bgra[i + 2], a = bgra[i + 3];
                    raw[o++] = (byte)(r - pr); raw[o++] = (byte)(g - pg); raw[o++] = (byte)(b - pb); if (alpha) raw[o++] = (byte)(a - pa);
                    pr = r; pg = g; pb = b; pa = a;
                }
            }
            var z = new MemoryStream(); z.WriteByte(0x78); z.WriteByte(1);
            using (var d = new DeflateStream(z, CompressionLevel.Fastest, true)) d.Write(raw, 0, raw.Length);
            uint s1 = 1, s2 = 0; for (int i = 0; i < raw.Length;) { int e = Math.Min(i + 5000, raw.Length); for (; i < e; i++) { s1 += raw[i]; s2 += s1; } s1 %= 65521; s2 %= 65521; }
            Be(z, s2 << 16 | s1);
            var ms = new MemoryStream(); ms.Write(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 }, 0, 8);
            var hd = new MemoryStream(); Be(hd, (uint)w); Be(hd, (uint)h); hd.Write(new byte[] { 8, (byte)(alpha ? 6 : 2), 0, 0, 0 }, 0, 5);
            Chunk(ms, "IHDR", hd.ToArray()); Chunk(ms, "IDAT", z.ToArray()); Chunk(ms, "IEND", new byte[0]);
            return ms.ToArray();
        }
        static void Be(Stream s, uint v) { s.WriteByte((byte)(v >> 24)); s.WriteByte((byte)(v >> 16)); s.WriteByte((byte)(v >> 8)); s.WriteByte((byte)v); }
        static void Chunk(Stream s, string t, byte[] d)
        {
            Be(s, (uint)d.Length); uint c = 0xffffffff;
            foreach (char ch in t) { s.WriteByte((byte)ch); c = Crc[(c ^ ch) & 255] ^ (c >> 8); }
            foreach (byte b in d) c = Crc[(c ^ b) & 255] ^ (c >> 8);
            s.Write(d, 0, d.Length); Be(s, c ^ 0xffffffff);
        }
    }
}
