using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;

namespace TouchLink
{
    /// <summary>
    /// Per-application volume through the Windows Core Audio session API (the same one the Windows volume mixer uses).
    /// Talks only to the Windows audio service and never opens the applications themselves.
    /// </summary>
    public static class Audio
    {
        [ComImport, Guid("BCDE0395-E52F-467C-8E3D-C4579291692E")] class DeviceEnumerator { }
        [ComImport, Guid("A95664D2-9614-4F35-A746-DE8DB63617E6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceEnumerator { [PreserveSig] int EnumAudioEndpoints(int flow, int state, out IMMDeviceCollection c); [PreserveSig] int GetDefaultAudioEndpoint(int flow, int role, out IMMDevice d); }
        [ComImport, Guid("0BD7A1BE-7A1A-44DB-8397-CC5392387B5E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDeviceCollection { [PreserveSig] int GetCount(out int n); [PreserveSig] int Item(int i, out IMMDevice d); }
        [ComImport, Guid("D666063F-1587-4E43-81F1-B948E807363F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IMMDevice { [PreserveSig] int Activate(ref Guid iid, int ctx, IntPtr p, [MarshalAs(UnmanagedType.IUnknown)] out object o); }
        [ComImport, Guid("5CDF2C82-841E-4546-9722-0CF74078229A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioEndpointVolume
        {
            [PreserveSig] int RegisterControlChangeNotify(IntPtr p); [PreserveSig] int UnregisterControlChangeNotify(IntPtr p); [PreserveSig] int GetChannelCount(out int n);
            [PreserveSig] int SetMasterVolumeLevel(float db, ref Guid ctx); [PreserveSig] int SetMasterVolumeLevelScalar(float v, ref Guid ctx);
            [PreserveSig] int GetMasterVolumeLevel(out float db); [PreserveSig] int GetMasterVolumeLevelScalar(out float v);
            [PreserveSig] int SetChannelVolumeLevel(int c, float db, ref Guid ctx); [PreserveSig] int SetChannelVolumeLevelScalar(int c, float v, ref Guid ctx);
            [PreserveSig] int GetChannelVolumeLevel(int c, out float db); [PreserveSig] int GetChannelVolumeLevelScalar(int c, out float v);
            [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid ctx); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m);
        }
        [ComImport, Guid("77AA99A0-1BD6-484F-8BC7-2C654C9A9B6F"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionManager2 { [PreserveSig] int GetAudioSessionControl(IntPtr g, int f, out IntPtr s); [PreserveSig] int GetSimpleAudioVolume(IntPtr g, int f, out IntPtr s); [PreserveSig] int GetSessionEnumerator(out IAudioSessionEnumerator e); }
        [ComImport, Guid("E2F5BB11-0570-40CA-ACDD-3AA01277DEE8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionEnumerator { [PreserveSig] int GetCount(out int n); [PreserveSig] int GetSession(int i, [MarshalAs(UnmanagedType.IUnknown)] out object s); }
        [ComImport, Guid("BFB7FF88-7239-4FC9-8FA2-07C950BE9C6D"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface IAudioSessionControl2
        {
            [PreserveSig] int GetState(out int s); [PreserveSig] int GetDisplayName([MarshalAs(UnmanagedType.LPWStr)] out string s); [PreserveSig] int SetDisplayName(IntPtr s, ref Guid c);
            [PreserveSig] int GetIconPath(out IntPtr s); [PreserveSig] int SetIconPath(IntPtr s, ref Guid c); [PreserveSig] int GetGroupingParam(out Guid g); [PreserveSig] int SetGroupingParam(ref Guid g, ref Guid c);
            [PreserveSig] int RegisterAudioSessionNotification(IntPtr p); [PreserveSig] int UnregisterAudioSessionNotification(IntPtr p);
            [PreserveSig] int GetSessionIdentifier(out IntPtr s); [PreserveSig] int GetSessionInstanceIdentifier(out IntPtr s); [PreserveSig] int GetProcessId(out uint pid); [PreserveSig] int IsSystemSoundsSession();
        }
        [ComImport, Guid("87CE5498-68D6-44E5-9215-6DA47EF883D8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        interface ISimpleAudioVolume { [PreserveSig] int SetMasterVolume(float v, ref Guid c); [PreserveSig] int GetMasterVolume(out float v); [PreserveSig] int SetMute([MarshalAs(UnmanagedType.Bool)] bool m, ref Guid c); [PreserveSig] int GetMute([MarshalAs(UnmanagedType.Bool)] out bool m); }

        static Guid ctx = new Guid("7b1c7a0e-5a0e-4c8e-9a53-1f0b6f5a7c11");
        const int Render = 0, Capture = 1, Active = 1;
        static readonly Worker W = new Worker("audio", false);

        static void Free(object o) { if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o); }

        static T WithEndpoint<T>(int flow, Func<IAudioEndpointVolume, T> f, T none)
        {
            var en = (IMMDeviceEnumerator)new DeviceEnumerator(); IMMDevice d = null; object o = null;
            try
            {
                if (en.GetDefaultAudioEndpoint(flow, flow == Render ? 1 : 2, out d) != 0 || d == null) return none;
                var iid = typeof(IAudioEndpointVolume).GUID;
                return d.Activate(ref iid, 23, IntPtr.Zero, out o) != 0 ? none : f((IAudioEndpointVolume)o);
            }
            finally { Free(o); Free(d); Free(en); }
        }

        static void EachSession(Action<IAudioSessionControl2, ISimpleAudioVolume> f)
        {
            var en = (IMMDeviceEnumerator)new DeviceEnumerator(); IMMDeviceCollection col = null;
            try
            {
                if (en.EnumAudioEndpoints(Render, Active, out col) != 0) return;
                col.GetCount(out int n);
                for (int i = 0; i < n; i++)
                {
                    IMMDevice d = null; object mo = null; IAudioSessionEnumerator se = null;
                    try
                    {
                        if (col.Item(i, out d) != 0) continue;
                        var iid = typeof(IAudioSessionManager2).GUID;
                        if (d.Activate(ref iid, 23, IntPtr.Zero, out mo) != 0 || ((IAudioSessionManager2)mo).GetSessionEnumerator(out se) != 0) continue;
                        se.GetCount(out int c);
                        for (int j = 0; j < c; j++)
                        {
                            if (se.GetSession(j, out var so) != 0) continue;
                            try { if (so is IAudioSessionControl2 s2 && so is ISimpleAudioVolume v) f(s2, v); } finally { Free(so); }
                        }
                    }
                    finally { Free(se); Free(mo); Free(d); }
                }
            }
            finally { Free(col); Free(en); }
        }

        static string Key(IAudioSessionControl2 s, Dictionary<uint, string> procs)
        {
            if (s.IsSystemSoundsSession() == 0) return "system";
            s.GetProcessId(out uint pid);
            return procs.TryGetValue(pid, out var n) ? n.ToLowerInvariant() : null;
        }

        public static JObj Snapshot() => W.Run(() =>
        {
            var o = new JObj { ["master"] = Endpoint(Render), ["mic"] = Endpoint(Capture) };
            var procs = Procs.Snapshot(); var by = new Dictionary<string, JObj>();
            EachSession((s, v) =>
            {
                s.GetState(out int st); if (st == 2) return; // expired
                var k = Key(s, procs); if (k == null) return;
                v.GetMasterVolume(out float vol); v.GetMute(out bool m);
                if (by.TryGetValue(k, out var e)) { if (st == 1) { e["active"] = true; e["vol"] = Math.Round((double)vol, 3); e["mute"] = m; } return; }
                by[k] = new JObj { ["id"] = k, ["name"] = k == "system" ? "System sounds" : Apps.NameForExe(k), ["vol"] = Math.Round((double)vol, 3), ["mute"] = m, ["active"] = st == 1 };
            });
            o["apps"] = by.Values.OrderBy(a => a.Str("id") == "system").ThenBy(a => a.Str("name"), StringComparer.OrdinalIgnoreCase).ToArray();
            return o;
        });

        static JObj Endpoint(int flow) => WithEndpoint(flow, e => { e.GetMasterVolumeLevelScalar(out float v); e.GetMute(out bool m); return new JObj { ["vol"] = Math.Round((double)v, 3), ["mute"] = m }; }, null);

        /// <param name="id">"master", "mic" or an application id from <see cref="Snapshot"/>.</param>
        public static void Set(string id, double? vol, bool? mute, bool toggle = false, double step = 0) => W.Run(() =>
        {
            float C(double x) => (float)Math.Max(0, Math.Min(1, x));
            bool hit = false;
            if (id == "master" || id == "mic")
                hit = WithEndpoint(id == "mic" ? Capture : Render, e =>
                {
                    if (vol != null) Marshal.ThrowExceptionForHR(e.SetMasterVolumeLevelScalar(C(vol.Value), ref ctx));
                    if (step != 0) { e.GetMasterVolumeLevelScalar(out float v); e.SetMasterVolumeLevelScalar(C(v + step), ref ctx); }
                    if (toggle) { e.GetMute(out bool m); mute = !m; }
                    if (mute != null) e.SetMute(mute.Value, ref ctx);
                    return true;
                }, false);
            else
            {
                var procs = Procs.Snapshot();
                EachSession((s, v) =>
                {
                    if (Key(s, procs) != id) return; hit = true;
                    if (vol != null) Marshal.ThrowExceptionForHR(v.SetMasterVolume(C(vol.Value), ref ctx));
                    if (step != 0) { v.GetMasterVolume(out float x); v.SetMasterVolume(C(x + step), ref ctx); }
                    if (toggle && mute == null) { v.GetMute(out bool m); mute = !m; }
                    if (mute != null) v.SetMute(mute.Value, ref ctx);
                });
            }
            if (!hit) throw new UserError(id == "mic" ? "No microphone found" : id == "master" ? "No audio output found" : "That app isn't playing audio right now");
            return 0;
        });
    }
}
