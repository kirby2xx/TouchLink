using System;
using System.Collections.Generic;
using System.IO.MemoryMappedFiles;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32;

namespace TouchLink
{
    /// <summary>
    /// Read-only monitoring without any kernel driver.
    ///  CPU/RAM: Windows APIs. GPU: AMD's own user-mode driver library (atiadlxx.dll), else Windows performance counters.
    ///  CPU temperature needs a kernel driver on Ryzen, and those are what anti-cheats block, so TouchLink never installs one:
    ///  it is shown only if HWiNFO is already running with shared memory enabled. Missing values are reported as missing.
    /// </summary>
    public sealed class Hardware
    {
        readonly Worker w = new Worker("hardware", false);
        readonly string cpuName; readonly double baseMhz; readonly List<Tuple<string, double>> regGpus = new List<Tuple<string, double>>();
        Adl adl; bool adlTried; Pdh pdh; long pIdle, pKern, pUser;

        public Hardware()
        {
            using (var k = Registry.LocalMachine.OpenSubKey(@"HARDWARE\DESCRIPTION\System\CentralProcessor\0"))
            {
                cpuName = ((k?.GetValue("ProcessorNameString") as string) ?? "CPU").Trim(); baseMhz = Convert.ToDouble(k?.GetValue("~MHz") ?? 0);
            }
            using (var c = Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}"))
                if (c != null) foreach (var n in c.GetSubKeyNames().Where(x => x.Length == 4))
                    try
                    {
                        using (var k = c.OpenSubKey(n))
                            if (k?.GetValue("DriverDesc") is string d)
                                regGpus.Add(Tuple.Create(d, k.GetValue("HardwareInformation.qwMemorySize") is object m ? Convert.ToDouble(m) : 0));
                    }
                    catch (Exception e) when (e is System.Security.SecurityException || e is UnauthorizedAccessException || e is InvalidCastException) { }
        }

        public JObj Read() => w.Run(() =>
        {
            if (!adlTried) { adlTried = true; try { adl = Adl.Open(); } catch (DllNotFoundException) { } catch (Exception e) { Log.Warn("AMD library: " + e.Message); } if (adl != null) Log.Info("AMD GPU sensors: " + adl.Name); }
            if (pdh == null) { pdh = new Pdh(); pdh.Collect(); GetSystemTimes(out pIdle, out pKern, out pUser); System.Threading.Thread.Sleep(300); } // rates need two samples
            pdh.Collect();

            double? load = null;
            if (GetSystemTimes(out long idle, out long kern, out long user))
            {
                double tot = (kern - pKern) + (user - pUser); if (pKern != 0 && tot > 0) load = Math.Max(0, Math.Min(100, 100 * (1 - (idle - pIdle) / tot)));
                pIdle = idle; pKern = kern; pUser = user;
            }
            var perf = pdh.Max(pdh.CpuPerf);
            var hw = HwInfoCpuTemp(); double? zone = null;
            var z = pdh.All(pdh.Thermal).Select(x => x.Item2 / 10 - 273.15).Where(t => t > 10 && t < 120).ToList(); if (z.Count > 0) zone = z.Max();

            var ms = new MEMSTAT { len = Marshal.SizeOf<MEMSTAT>() }; GlobalMemoryStatusEx(ref ms);
            var g = adl?.Read() ?? new JObj();
            var disc = regGpus.OrderByDescending(x => x.Item2).FirstOrDefault();
            if (!g.Has("name")) g["name"] = disc?.Item1;
            if (!g.Has("load"))
            {
                var eng = pdh.All(pdh.GpuEngine).Where(x => x.Item1.Contains("engtype_3D")).GroupBy(x => x.Item1.Substring(Math.Max(0, x.Item1.IndexOf("luid", StringComparison.Ordinal)))).Select(x => x.Sum(y => y.Item2)).ToList();
                g["load"] = eng.Count > 0 ? (object)Math.Min(100, Math.Round(eng.Max(), 1)) : null;
            }
            g["vram"] = pdh.Max(pdh.GpuMem); g["vramTotal"] = disc != null && disc.Item2 > 0 ? (object)disc.Item2 : null;

            return new JObj
            {
                ["cpu"] = new JObj { ["name"] = cpuName, ["load"] = R(load), ["clock"] = perf != null && baseMhz > 0 ? (object)Math.Round(perf.Value / 100 * baseMhz) : null, ["temp"] = R(hw), ["tempSource"] = hw != null ? "HWiNFO" : null, ["threads"] = Environment.ProcessorCount },
                ["gpu"] = g,
                ["ram"] = new JObj { ["used"] = (double)(ms.total - ms.avail), ["total"] = (double)ms.total },
                ["zone"] = R(zone)
            };
        });
        static object R(double? v) => v == null ? null : (object)Math.Round(v.Value, 1);

        /// <summary>Stops all sampling and releases AMD/PDH handles when no phone is watching.</summary>
        public void Sleep() => w.Run(() => { adl?.Dispose(); adl = null; adlTried = false; pdh?.Dispose(); pdh = null; pKern = 0; return 0; });

        static double? HwInfoCpuTemp()
        {
            try
            {
                using (var m = MemoryMappedFile.OpenExisting(@"Global\HWiNFO_SENS_SM2", MemoryMappedFileRights.Read))
                using (var v = m.CreateViewAccessor(0, 0, MemoryMappedFileAccess.Read))
                {
                    if (v.ReadUInt32(0) != 0x53695748) return null;
                    if (Math.Abs(DateTimeOffset.UtcNow.ToUnixTimeSeconds() - v.ReadInt64(12)) > 60) return null; // stale
                    uint off = v.ReadUInt32(32), size = v.ReadUInt32(36), n = v.ReadUInt32(40); double? pkg = null; var b = new byte[128];
                    if (n > 5000 || size < 292) return null;
                    for (uint i = 0; i < n; i++)
                    {
                        long p = off + (long)i * size; if (p + size > v.Capacity) break;
                        if (v.ReadUInt32(p) != 1) continue;
                        v.ReadArray(p + 12, b, 0, 128); var l = Encoding.ASCII.GetString(b).Split('\0')[0]; var val = v.ReadDouble(p + 284);
                        if (l.Contains("Tctl/Tdie")) return val;
                        if (pkg == null && (l.StartsWith("CPU Package") || l.StartsWith("CPU Die") || l.StartsWith("CPU (T"))) pkg = val;
                    }
                    return pkg;
                }
            }
            catch (Exception e) when (e is System.IO.IOException || e is UnauthorizedAccessException) { return null; }
        }

        [StructLayout(LayoutKind.Sequential)] struct MEMSTAT { public int len; public uint load; public ulong total, avail, tp, ap, tv, av, ax; }
        [DllImport("kernel32.dll")] static extern bool GlobalMemoryStatusEx(ref MEMSTAT m);
        [DllImport("kernel32.dll")] static extern bool GetSystemTimes(out long i, out long k, out long u);
    }

    sealed class Pdh : IDisposable
    {
        IntPtr q; public readonly IntPtr CpuPerf, Thermal, GpuEngine, GpuMem;
        public Pdh()
        {
            if (PdhOpenQueryW(null, IntPtr.Zero, out q) != 0) { q = IntPtr.Zero; return; }
            CpuPerf = Add(@"\Processor Information(_Total)\% Processor Performance"); Thermal = Add(@"\Thermal Zone Information(*)\High Precision Temperature");
            GpuEngine = Add(@"\GPU Engine(*)\Utilization Percentage"); GpuMem = Add(@"\GPU Adapter Memory(*)\Dedicated Usage");
        }
        IntPtr Add(string p) => PdhAddEnglishCounterW(q, p, IntPtr.Zero, out var c) == 0 ? c : IntPtr.Zero;
        public void Collect() { if (q != IntPtr.Zero) PdhCollectQueryData(q); }
        public double? Max(IntPtr c) { var a = All(c); return a.Count == 0 ? (double?)null : a.Max(x => x.Item2); }
        public List<Tuple<string, double>> All(IntPtr c)
        {
            var r = new List<Tuple<string, double>>(); if (c == IntPtr.Zero) return r;
            int size = 0; if (PdhGetFormattedCounterArrayW(c, 0x200 | 0x8000, ref size, out int n, IntPtr.Zero) != 0x800007D2) return r;
            var b = Marshal.AllocHGlobal(size);
            try
            {
                if (PdhGetFormattedCounterArrayW(c, 0x200 | 0x8000, ref size, out n, b) != 0) return r;
                for (int i = 0; i < n; i++) { var p = b + i * 24; int st = Marshal.ReadInt32(p, 8); if (st == 0 || st == 1) r.Add(Tuple.Create(Marshal.PtrToStringUni(Marshal.ReadIntPtr(p)) ?? "", BitConverter.Int64BitsToDouble(Marshal.ReadInt64(p, 16)))); }
            }
            finally { Marshal.FreeHGlobal(b); }
            return r;
        }
        public void Dispose() { if (q != IntPtr.Zero) PdhCloseQuery(q); q = IntPtr.Zero; }
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhOpenQueryW(string s, IntPtr u, out IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhAddEnglishCounterW(IntPtr q, string p, IntPtr u, out IntPtr c);
        [DllImport("pdh.dll")] static extern uint PdhCollectQueryData(IntPtr q);
        [DllImport("pdh.dll")] static extern uint PdhCloseQuery(IntPtr q);
        [DllImport("pdh.dll", CharSet = CharSet.Unicode)] static extern uint PdhGetFormattedCounterArrayW(IntPtr c, uint f, ref int size, out int n, IntPtr b);
    }

    /// <summary>AMD Display Library, loaded from System32 where the Radeon driver installs it. Layouts follow AMD's public adl_structures.h.</summary>
    sealed class Adl : IDisposable
    {
        const string Dll = "atiadlxx.dll"; const int Sensors = 256, Str = 256;
        [UnmanagedFunctionPointer(CallingConvention.StdCall)] delegate IntPtr Alloc(int n);
        static readonly Alloc Malloc = n => Marshal.AllocCoTaskMem(n);
        IntPtr ctx; int adapter; public string Name; uint dev; bool logging; IntPtr log; int size; IntPtr buf;

        public static Adl Open()
        {
            if (ADL2_Main_Control_Create(Malloc, 1, out var c) != 0) return null;
            var a = new Adl { ctx = c };
            if (ADL2_Adapter_NumberOfAdapters_Get(c, out int n) != 0 || n <= 0) { a.Dispose(); return null; }
            int sz = Marshal.SizeOf<AdapterInfo>(); var p = Marshal.AllocHGlobal(sz * n); var best = -1; AdapterInfo pick = default;
            try
            {
                for (int i = 0; i < n; i++) Marshal.WriteInt32(p, i * sz, sz);
                if (ADL2_Adapter_AdapterInfo_Get(c, p, sz * n) != 0) { a.Dispose(); return null; }
                for (int i = 0; i < n; i++)
                {
                    var inf = Marshal.PtrToStructure<AdapterInfo>(p + i * sz); if (inf.present == 0) continue;
                    // The 7800X3D has its own small "AMD Radeon(TM) Graphics" GPU; prefer the real card.
                    int score = inf.name.Contains(" RX ") || inf.name.Contains(" PRO ") || inf.name.Contains(" VII") ? 2 : 1;
                    if (score > best) { best = score; pick = inf; }
                }
            }
            finally { Marshal.FreeHGlobal(p); }
            if (best < 0) { a.Dispose(); return null; }
            a.adapter = pick.index; a.Name = pick.name.Trim(); a.size = 4 + Sensors * 8; a.buf = Marshal.AllocHGlobal(a.size); a.StartLog();
            return a;
        }

        void StartLog()
        {
            try
            {
                if (ADL2_Device_PMLog_Device_Create(ctx, adapter, out dev) != 0) return;
                var sup = new ushort[Sensors + 32]; if (ADL2_Adapter_PMLog_Support_Get(ctx, adapter, sup) != 0) return;
                var start = new ushort[Sensors + 32]; int i = 0; for (; i < Sensors - 1 && sup[i] != 0; i++) start[i] = sup[i];
                start[Sensors] = 1000; // sample rate, ms (uint32 directly after the 256 sensor ids)
                if (ADL2_Adapter_PMLog_Start(ctx, adapter, start, out log, dev) == 0) logging = true;
            }
            catch (EntryPointNotFoundException) { }
        }

        public JObj Read()
        {
            var v = new Dictionary<int, int>();
            for (int i = 0; i < size; i += 4) Marshal.WriteInt32(buf, i, 0);
            Marshal.WriteInt32(buf, size);
            try
            {
                if (ADL2_New_QueryPMLogData_Get(ctx, adapter, buf) == 0)
                    for (int i = 1; i < 80; i++) if (Marshal.ReadInt32(buf, 4 + i * 8) != 0) v[i] = Marshal.ReadInt32(buf, 8 + i * 8);
            }
            catch (EntryPointNotFoundException) { }
            // Newer cards publish through the logging block: {u32 version, u32 rate, u64 updated, u32[256][2] id/value}
            if (logging && log != IntPtr.Zero && VirtualQuery(log, out var mi, (IntPtr)Marshal.SizeOf<MBI>()) != IntPtr.Zero && mi.state == 0x1000 && (mi.protect & 0x101) == 0)
                for (int i = 0; i < Sensors; i++) { int id = Marshal.ReadInt32(log, 16 + i * 8); if (id <= 0 || id >= Sensors) break; v[id] = Marshal.ReadInt32(log, 20 + i * 8); }
            object G(params int[] ids) { foreach (var i in ids) if (v.TryGetValue(i, out int x)) return (double)x; return null; }
            object Pos(params int[] ids) { var o = G(ids); return o is double d && d > 0 ? o : null; }
            return new JObj { ["name"] = Name, ["load"] = G(19), ["temp"] = Pos(8, 28), ["hot"] = Pos(27), ["memTemp"] = Pos(9), ["clock"] = G(1), ["memClock"] = G(2), ["power"] = Pos(73, 23), ["fan"] = G(14), ["source"] = v.Count > 0 ? "AMD driver" : null };
        }

        public void Dispose()
        {
            try { if (logging) ADL2_Adapter_PMLog_Stop(ctx, adapter, dev); if (dev != 0) ADL2_Device_PMLog_Device_Destroy(ctx, dev); } catch (EntryPointNotFoundException) { }
            logging = false; log = IntPtr.Zero; if (buf != IntPtr.Zero) Marshal.FreeHGlobal(buf); buf = IntPtr.Zero;
            if (ctx != IntPtr.Zero) ADL2_Main_Control_Destroy(ctx); ctx = IntPtr.Zero;
        }

        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
        struct AdapterInfo
        {
            public int size, index; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = Str)] public string udid; public int bus, device, function, vendor;
            [MarshalAs(UnmanagedType.ByValTStr, SizeConst = Str)] public string name; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = Str)] public string display;
            public int present, exist; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = Str)] public string drv; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = Str)] public string drvExt; [MarshalAs(UnmanagedType.ByValTStr, SizeConst = Str)] public string pnp; public int osIndex;
        }
        [StructLayout(LayoutKind.Sequential)] struct MBI { public IntPtr b, ab; public uint ap; public uint part; public IntPtr size; public uint state, protect, type; }
        [DllImport("kernel32.dll")] static extern IntPtr VirtualQuery(IntPtr a, out MBI m, IntPtr n);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Main_Control_Create(Alloc cb, int connected, out IntPtr c);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Main_Control_Destroy(IntPtr c);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Adapter_NumberOfAdapters_Get(IntPtr c, out int n);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Adapter_AdapterInfo_Get(IntPtr c, IntPtr p, int size);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_New_QueryPMLogData_Get(IntPtr c, int a, IntPtr d);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Device_PMLog_Device_Create(IntPtr c, int a, out uint d);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Device_PMLog_Device_Destroy(IntPtr c, uint d);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Adapter_PMLog_Support_Get(IntPtr c, int a, [In, Out] ushort[] s);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Adapter_PMLog_Start(IntPtr c, int a, [In] ushort[] s, out IntPtr log, uint d);
        [DllImport(Dll, CallingConvention = CallingConvention.Cdecl), DefaultDllImportSearchPaths(DllImportSearchPath.System32)] static extern int ADL2_Adapter_PMLog_Stop(IntPtr c, int a, uint d);
    }
}
