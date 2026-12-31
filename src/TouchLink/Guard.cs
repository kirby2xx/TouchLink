using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;

namespace TouchLink
{
    /// <summary>
    /// Game Guard. While an anti-cheat or a protected game is running, everything that could look like input automation or
    /// screen capture is refused: remote mouse, keyboard, shortcuts, macros and screenshots. There is deliberately no off switch.
    /// Detection only reads the process-name list and Windows service states; it never opens a game or anti-cheat process.
    /// </summary>
    public sealed class Guard
    {
        // Services that run only while a protected game (or the anti-cheat client) is open.
        static readonly Dictionary<string, string> Services = new Dictionary<string, string>
        {
            ["vgc"] = "Riot Vanguard", ["EasyAntiCheat"] = "Easy Anti-Cheat", ["EasyAntiCheat_EOS"] = "Easy Anti-Cheat", ["BEService"] = "BattlEye",
            ["FACEITService"] = "FACEIT Anti-Cheat", ["EAAntiCheatService"] = "EA Javelin Anti-Cheat", ["AntiCheatExpert Service"] = "AntiCheatExpert", ["ESEADriver2"] = "ESEA"
        };
        static readonly Dictionary<string, string> Exes = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["vgc.exe"] = "Riot Vanguard", ["VALORANT-Win64-Shipping.exe"] = "VALORANT", ["League of Legends.exe"] = "League of Legends",
            ["EasyAntiCheat.exe"] = "Easy Anti-Cheat", ["EasyAntiCheat_EOS.exe"] = "Easy Anti-Cheat", ["start_protected_game.exe"] = "Easy Anti-Cheat", ["EACLauncher.exe"] = "Easy Anti-Cheat",
            ["BEService.exe"] = "BattlEye", ["BEService_x64.exe"] = "BattlEye", ["BEService_fn.exe"] = "BattlEye", ["GTA5_BE.exe"] = "BattlEye",
            ["FortniteClient-Win64-Shipping.exe"] = "Fortnite", ["r5apex.exe"] = "Apex Legends", ["r5apex_dx12.exe"] = "Apex Legends", ["RustClient.exe"] = "Rust", ["TslGame.exe"] = "PUBG",
            ["RainbowSix.exe"] = "Rainbow Six Siege", ["RainbowSix_BE.exe"] = "Rainbow Six Siege", ["RainbowSix_DX11.exe"] = "Rainbow Six Siege", ["EscapeFromTarkov.exe"] = "Escape from Tarkov", ["DayZ_x64.exe"] = "DayZ", ["destiny2.exe"] = "Destiny 2",
            ["faceitservice.exe"] = "FACEIT Anti-Cheat", ["faceitclient.exe"] = "FACEIT Anti-Cheat",
            ["EAAntiCheat.GameService.exe"] = "EA Javelin Anti-Cheat", ["EAAntiCheat.GameServiceLauncher.exe"] = "EA Javelin Anti-Cheat", ["bf6.exe"] = "Battlefield 6",
            ["cs2.exe"] = "Counter-Strike 2 (VAC)", ["dota2.exe"] = "Dota 2 (VAC)", ["deadlock.exe"] = "Deadlock (VAC)", ["project8.exe"] = "Deadlock (VAC)", ["tf_win64.exe"] = "Team Fortress 2 (VAC)",
            ["cod.exe"] = "Call of Duty (Ricochet)", ["cod24-cod.exe"] = "Call of Duty (Ricochet)", ["cod25-cod.exe"] = "Call of Duty (Ricochet)", ["Overwatch.exe"] = "Overwatch 2",
            ["RobloxPlayerBeta.exe"] = "Roblox (Hyperion)", ["Marvel-Win64-Shipping.exe"] = "Marvel Rivals", ["DeltaForceClient-Win64-Shipping.exe"] = "Delta Force",
            ["SGuard64.exe"] = "AntiCheatExpert", ["SGuardSvc64.exe"] = "AntiCheatExpert", ["GenshinImpact.exe"] = "Genshin Impact", ["ZenlessZoneZero.exe"] = "Zenless Zone Zero", ["GameGuard.des"] = "nProtect GameGuard", ["GameMon64.des"] = "nProtect GameGuard",
            ["FiveM.exe"] = "FiveM", ["FiveM_GTAProcess.exe"] = "FiveM", ["PlayGTAV.exe"] = "GTA Online (BattlEye)", ["GTA5.exe"] = "GTA V", ["GTA5_Enhanced.exe"] = "GTA V", ["RDR2.exe"] = "Red Dead Redemption 2"
        };

        readonly Store store; readonly object gate = new object();
        int checkedAt = Environment.TickCount - 100000; string reason;
        public Guard(Store s) { store = s; }

        /// <summary>Name of the protected game or anti-cheat that is running, or null.</summary>
        public string Reason
        {
            get
            {
                lock (gate)
                {
                    if (unchecked(Environment.TickCount - checkedAt) < 1000) return reason;
                    try { reason = Scan(); } catch (Exception e) { Log.Warn("guard: " + e.Message); reason = "a check that couldn't finish"; } // fail closed
                    checkedAt = Environment.TickCount; return reason;
                }
            }
        }
        public void Invalidate() { lock (gate) checkedAt = Environment.TickCount - 100000; }

        public void Demand() { var r = Reason; if (r != null) throw new UserError("Game Guard is on: " + r + " is running"); }

        string Scan()
        {
            string[] extra; lock (store.Gate) extra = store.GuardExtra.ToArray();
            foreach (var n in Procs.Snapshot().Values)
            {
                if (Exes.TryGetValue(n, out var r)) return r;
                if (extra.Contains(n, StringComparer.OrdinalIgnoreCase)) return n;
                if (n.EndsWith("_EAC.exe", StringComparison.OrdinalIgnoreCase) || n.EndsWith("_BE.exe", StringComparison.OrdinalIgnoreCase)) return n;
            }
            var scm = OpenSCManagerW(null, null, 1);
            if (scm == IntPtr.Zero) throw new InvalidOperationException("service manager unavailable");
            try
            {
                foreach (var s in Services)
                {
                    var h = OpenServiceW(scm, s.Key, 4); if (h == IntPtr.Zero) continue;
                    try { if (QueryServiceStatus(h, out var st) && st.state != 1) return s.Value; } finally { CloseServiceHandle(h); }
                }
            }
            finally { CloseServiceHandle(scm); }
            return null;
        }

        /// <summary>Looks for well-known anti-cheat files in an installed game's folder, to badge it in the launcher.</summary>
        public static string ForFolder(string dir)
        {
            try
            {
                if (string.IsNullOrEmpty(dir) || !Directory.Exists(dir)) return null;
                bool D(string n) => Directory.Exists(Path.Combine(dir, n)); bool F(string n) => File.Exists(Path.Combine(dir, n));
                if (D("EasyAntiCheat") || F("start_protected_game.exe")) return "Easy Anti-Cheat";
                if (D("BattlEye")) return "BattlEye";
                if (F("EAAntiCheat.GameServiceLauncher.exe") || D("__Installer\\EAAntiCheat")) return "EA Javelin";
                foreach (var s in Directory.GetDirectories(dir)) { if (Directory.Exists(Path.Combine(s, "EasyAntiCheat"))) return "Easy Anti-Cheat"; if (Directory.Exists(Path.Combine(s, "BattlEye"))) return "BattlEye"; }
            }
            catch (Exception e) when (e is IOException || e is UnauthorizedAccessException) { }
            return null;
        }

        [StructLayout(LayoutKind.Sequential)] struct SS { public int type, state, accepted, exit, svcExit, check, wait; }
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenSCManagerW(string m, string d, uint a);
        [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)] static extern IntPtr OpenServiceW(IntPtr m, string n, uint a);
        [DllImport("advapi32.dll")] static extern bool QueryServiceStatus(IntPtr h, out SS s);
        [DllImport("advapi32.dll")] static extern bool CloseServiceHandle(IntPtr h);
    }
}
