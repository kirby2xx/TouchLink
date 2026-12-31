using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using Microsoft.Win32;

namespace TouchLink
{
    public sealed class Program
    {
        public const string Version = "1.1.0"; const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
        public int HttpPort = 47800, HttpsPort = 47801, AdminPort = 47802;
        Hub hub; Tray tray; readonly ManualResetEvent quit = new ManualResetEvent(false); string www, dataDir; bool headless; Certs certs;

        [STAThread]
        static int Main(string[] args)
        {
            if (args.Contains("--quit")) { if (EventWaitHandle.TryOpenExisting(@"Local\TouchLink.Quit", out var q)) { q.Set(); Thread.Sleep(1500); } return 0; }
            var p = new Program { headless = args.Contains("--headless") }; int i = Array.IndexOf(args, "--data");
            p.dataDir = i >= 0 && i + 1 < args.Length ? args[i + 1] : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "TouchLink");
            using (var one = new Mutex(true, @"Local\TouchLink.Single", out bool first))
            {
                if (!first) { if (EventWaitHandle.TryOpenExisting(@"Local\TouchLink.Show", out var sh)) sh.Set(); return 0; }
                return p.Run(args.Contains("--background"));
            }
        }

        int Run(bool background)
        {
            Directory.CreateDirectory(dataDir); Log.File = Path.Combine(dataDir, "touchlink.log"); Log.Echo = headless; Log.Info("TouchLink " + Version + " starting");
            AppDomain.CurrentDomain.UnhandledException += (s, e) => Log.Warn("fatal: " + e.ExceptionObject);
            try
            {
                www = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot"); var store = new Store(dataDir); certs = new Certs(dataDir); hub = new Hub(store, certs, this);
#if TEST_WINE
                Func<System.Security.Cryptography.X509Certificates.X509Certificate2> tls = null;
#else
                Func<System.Security.Cryptography.X509Certificates.X509Certificate2> tls = certs.Server; certs.Server();
#endif
                new WebServer(Listen(HttpPort), null, Setup, null).Start();
                new WebServer(Listen(HttpsPort), tls, q => HostOk(q) ? Static(q, false) : new HttpRes { Status = 403 }, (q, w) => HostOk(q) ? hub.Serve(q, w, false) : System.Threading.Tasks.Task.CompletedTask).Start();
                new WebServer(new TcpListener(IPAddress.Loopback, AdminPort), null, q => q.H("Host") == "127.0.0.1:" + AdminPort ? Static(q, true) : new HttpRes { Status = 403 }, (q, w) => q.H("Host") == "127.0.0.1:" + AdminPort ? hub.Serve(q, w, true) : System.Threading.Tasks.Task.CompletedTask).Start();
            }
            catch (Exception e)
            {
                Log.Warn("start failed: " + e);
                if (!headless) MessageBoxW(IntPtr.Zero, e is SocketException ? "TouchLink needs network ports 47800-47802, but another program is using one of them." : "TouchLink couldn't start: " + e.Message, "TouchLink", 0x10);
                return 1;
            }
#if TEST_LINUX
            Console.WriteLine("ADMIN " + AdminUrl("")); quit.WaitOne(); return 0;
#pragma warning disable CS0162
#endif
            Log.Info("Ready on https://" + Certs.LocalName + ":" + HttpsPort); if (headless) Console.WriteLine("ADMIN " + AdminUrl(""));
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TouchLink.Show")) using (var stop = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\TouchLink.Quit"))
            {
                tray = new Tray(OnTray, () => Startup);
                new Thread(() => { while (true) { int k = WaitHandle.WaitAny(new WaitHandle[] { show, stop, quit }); if (k == 0) OnTray("open"); else { tray.Quit(); return; } } }) { IsBackground = true }.Start();
                if (!background && !headless) OpenWindow("");
                tray.Run();
            }
            Log.Info("Stopped"); return 0;
        }

        /// <summary>IPv6 + IPv4 where possible; plain IPv4 on PCs with IPv6 turned off.</summary>
        static TcpListener Listen(int port) { try { return TcpListener.Create(port); } catch (SocketException) { return new TcpListener(IPAddress.Any, port); } }

        void OnTray(string a) { if (a == "open") OpenWindow(""); else if (a == "pair") OpenWindow("&pair=1"); else if (a == "startup") Startup = !Startup; else if (a == "quit") Quit(); }
        public void Quit() => quit.Set();
        public void Notify(string t, string m) => tray?.Notify(t, m);
        public bool DisplaysOff() => tray != null && tray.DisplaysOff();
        public void Status(int n, bool viewing) => tray?.Tip(viewing ? "TouchLink - an iPhone is viewing this screen" : n == 0 ? "TouchLink - no iPhone connected" : "TouchLink - " + n + (n == 1 ? " iPhone connected" : " iPhones connected"));

        string AdminUrl(string extra) => "http://127.0.0.1:" + AdminPort + "/desktop#k=" + hub.AdminToken + extra;
        /// <summary>The PC window is a chrome-less Edge app window (Edge ships with Windows 11), or the default browser without it.</summary>
        void OpenWindow(string extra)
        {
            var url = AdminUrl(extra); var edge = Registry.GetValue(@"HKEY_LOCAL_MACHINE\SOFTWARE\Microsoft\Windows\CurrentVersion\App Paths\msedge.exe", null, null) as string;
            try
            {
                if (edge != null && File.Exists(edge)) Process.Start(new ProcessStartInfo(edge, "--app=\"" + url + "\" --window-size=1120,780 --no-first-run --no-default-browser-check --user-data-dir=\"" + Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TouchLink", "Window") + "\"") { UseShellExecute = false });
                else Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
            }
            catch (Exception e) { Log.Warn("open window: " + e.Message); }
        }

#if TEST_LINUX
        public static bool Startup { get; set; }
#else
        public static bool Startup
        {
            get { using (var k = Registry.CurrentUser.OpenSubKey(RunKey)) return k?.GetValue("TouchLink") != null; }
            set { using (var k = Registry.CurrentUser.CreateSubKey(RunKey)) if (value) k.SetValue("TouchLink", "\"" + Process.GetCurrentProcess().MainModule.FileName + "\" --background"); else k.DeleteValue("TouchLink", false); }
        }
#endif

        bool HostOk(HttpReq q) { var h = q.H("Host"); int c = h.LastIndexOf(':'); if (c > 0) h = h.Substring(0, c); return h.Equals(Certs.LocalName, StringComparison.OrdinalIgnoreCase) || (IPAddress.TryParse(h, out var ip) && Certs.IsPrivate(ip)); }

        static readonly Dictionary<string, string> Types = new Dictionary<string, string> { [".html"] = "text/html; charset=utf-8", [".js"] = "text/javascript; charset=utf-8", [".css"] = "text/css; charset=utf-8", [".png"] = "image/png", [".svg"] = "image/svg+xml", [".webmanifest"] = "application/manifest+json", [".json"] = "application/json" };

        HttpRes Static(HttpReq q, bool admin)
        {
            if (q.Path == "/ping") return Ping();
            var rel = q.Path == "/" || q.Path == "/desktop" ? "index.html" : Uri.UnescapeDataString(q.Path).TrimStart('/'); var root = Path.GetFullPath(www) + Path.DirectorySeparatorChar; string f;
            try { f = Path.GetFullPath(Path.Combine(root, rel)); } catch (Exception e) when (e is ArgumentException || e is NotSupportedException || e is PathTooLongException) { return new HttpRes { Status = 404 }; }
            if (!f.StartsWith(root, StringComparison.OrdinalIgnoreCase) || !File.Exists(f) || !Types.TryGetValue(Path.GetExtension(f).ToLowerInvariant(), out var ty)) return new HttpRes { Status = 404 };
            var r = new HttpRes { Type = ty, Body = File.ReadAllBytes(f) }; r.Headers["Cache-Control"] = rel.StartsWith("assets/") ? "public, max-age=31536000, immutable" : "no-cache";
            r.Headers["Content-Security-Policy"] = "default-src 'self'; connect-src 'self' " + (admin ? "ws://127.0.0.1:" + AdminPort : "wss:") + "; img-src 'self' data: blob:; media-src 'self' blob: mediastream:; style-src 'self' 'unsafe-inline'; object-src 'none'; base-uri 'none'; frame-ancestors 'none'";
            return r;
        }
        static HttpRes Ping() { var r = new HttpRes { Type = "application/json", Body = Encoding.ASCII.GetBytes("{\"touchlink\":1}") }; r.Headers["Access-Control-Allow-Origin"] = "*"; r.Headers["Cache-Control"] = "no-store"; return r; }

        /// <summary>Plain-HTTP port: serves only the first-time setup page and this PC's public certificate. No control features exist here.</summary>
        HttpRes Setup(HttpReq q)
        {
            if (q.Path == "/ping") return Ping();
            if (q.Path == "/touchlink.mobileconfig") { var r = new HttpRes { Type = "application/x-apple-aspen-config", Body = certs.MobileConfig() }; r.Headers["Cache-Control"] = "no-store"; return r; }
            if (q.Path != "/") return new HttpRes { Status = 404 };
            var f = Path.Combine(www, "setup.html"); if (!File.Exists(f)) return new HttpRes { Status = 404 };
            var t = File.ReadAllText(f).Replace("{{PC}}", WebUtility.HtmlEncode(Environment.MachineName)).Replace("{{HOST}}", Certs.LocalName).Replace("{{PORT}}", HttpsPort.ToString()).Replace("{{HTTP}}", HttpPort.ToString()).Replace("{{FP}}", certs.Fingerprint);
            var o = new HttpRes { Type = "text/html; charset=utf-8", Body = Encoding.UTF8.GetBytes(t) }; o.Headers["Cache-Control"] = "no-store"; return o;
        }

        [System.Runtime.InteropServices.DllImport("user32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)] static extern int MessageBoxW(IntPtr h, string t, string c, uint f);
    }
}
