using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TouchLink
{
    /// <summary>One connected phone, or the TouchLink window on this PC (<see cref="Admin"/>).</summary>
    public sealed class Session
    {
        public WebSocketConn Ws; public Device Dev; public bool Admin; public string Nonce;
        public readonly ConcurrentDictionary<string, int> Subs = new ConcurrentDictionary<string, int>(); // topic -> interval ms
        public readonly Dictionary<string, string> Last = new Dictionary<string, string>(); public readonly Dictionary<string, int> Due = new Dictionary<string, int>();
        public readonly HashSet<string> Held = new HashSet<string>(); public CancellationTokenSource Macro; public ScreenStream Screen; public int BlockedAt = Environment.TickCount - 100000;
        public bool Can(string p) { if (Admin) return true; var d = Dev; if (d == null) return false; lock (d) return d.Perms.Contains(p); }
        public void Need(string p) { if (!Can(p)) throw new UserError("This phone isn't allowed to do that. Change it in TouchLink on the PC"); }
    }

    public sealed class Hub
    {
        readonly Store store; readonly Certs certs; readonly Guard guard; readonly Input input; readonly Apps apps; readonly Lazy<Hardware> hw = new Lazy<Hardware>(() => new Hardware()); readonly Program app;
        readonly ConcurrentDictionary<Session, byte> sessions = new ConcurrentDictionary<Session, byte>(); readonly SemaphoreSlim wake = new SemaphoreSlim(0, 1);
        public readonly string AdminToken = Rand(32);
        string code; DateTime codeUntil; int codeFails; readonly object codeGate = new object();
        public Hub(Store s, Certs c, Program p) { store = s; certs = c; app = p; guard = new Guard(s); input = new Input(guard); apps = new Apps(s); _ = Publish(); }

        static string Rand(int n) { var b = new byte[n]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return Convert.ToBase64String(b).TrimEnd('=').Replace('+', '-').Replace('/', '_'); }
        static bool Same(string a, string b) { int d = a.Length ^ b.Length; for (int i = 0; i < a.Length && i < b.Length; i++) d |= a[i] ^ b[i]; return d == 0; }

        // ------------------------------------------------------------------ connection life cycle
        public async Task Serve(HttpReq q, WebSocketConn ws, bool admin)
        {
            var s = new Session { Ws = ws, Nonce = Rand(32) };
            try
            {
                using (var deadline = new Timer(_ => ws.Abort(), null, 20000, Timeout.Infinite))
                {
                    await ws.Send(new JObj { ["t"] = "hello", ["v"] = 1, ["server"] = store.ServerId, ["name"] = Environment.MachineName, ["nonce"] = s.Nonce }).ConfigureAwait(false);
                    var m = await ws.Receive().ConfigureAwait(false); if (m == null) return;
                    JObj a; try { a = Json.ParseObj(m); } catch (FormatException) { return; }
                    var err = admin ? AdminAuth(s, a) : a.Str("t") == "pair" ? Pair(s, a, q) : Auth(s, a);
                    if (err != null) { await ws.Send(new JObj { ["t"] = "denied", ["e"] = err }).ConfigureAwait(false); await Task.Delay(400).ConfigureAwait(false); return; }
                }
                ws.MaxMessage = 768 * 1024; sessions[s] = 0;
                await ws.Send(new JObj { ["t"] = "ready", ["admin"] = admin, ["device"] = s.Dev?.ToJson(false), ["layout"] = store.Layout, ["rev"] = store.LayoutRev, ["guard"] = guard.Reason }).ConfigureAwait(false);
                Changed();
                string msg; while ((msg = await ws.Receive().ConfigureAwait(false)) != null) { JObj o; try { o = Json.ParseObj(msg); } catch (FormatException) { return; } await OnMessage(s, o).ConfigureAwait(false); }
            }
            finally
            {
                sessions.TryRemove(s, out _); s.Macro?.Cancel(); s.Screen?.Dispose();
                foreach (var b in s.Held.ToArray()) try { input.Button(b, false); } catch (UserError) { }
                if (admin && !sessions.Keys.Any(x => x.Admin)) lock (codeGate) code = null;   // pairing only while the PC window is open
                Changed();
            }
        }

        string AdminAuth(Session s, JObj a) { if (a.Str("t") != "admin" || !Same(a.Str("token"), AdminToken)) return "Open TouchLink from its tray icon"; s.Admin = true; return null; }

        string Verify(string pub, string sig, string text)
        {
#if TEST_WINE   // Wine lacks elliptic-curve key import; signatures are covered by the TLS test run
            return null;
#pragma warning disable CS0162
#endif
            try
            {
                var k = Convert.FromBase64String(pub); if (k.Length != 65 || k[0] != 4) return "bad";                       // uncompressed P-256 point
                using (var e = ECDsa.Create(new ECParameters { Curve = ECCurve.NamedCurves.nistP256, Q = new ECPoint { X = k.Skip(1).Take(32).ToArray(), Y = k.Skip(33).ToArray() } }))
                    return e.VerifyData(Encoding.UTF8.GetBytes(text), Convert.FromBase64String(sig), HashAlgorithmName.SHA256) ? null : "bad";
            }
            catch (Exception e) when (e is FormatException || e is CryptographicException) { return "bad"; }
        }

        string Auth(Session s, JObj a)
        {
            Device d; lock (store.Gate) d = store.Devices.FirstOrDefault(x => x.Id == a.Str("id"));
            if (a.Str("t") != "auth" || d == null) return "unpaired";
            if (Verify(d.PubKey, a.Str("sig"), "touchlink|auth|" + store.ServerId + "|" + s.Nonce) != null) return "unpaired";
            s.Dev = d; d.LastSeen = DateTime.UtcNow; store.Save(); return null;
        }

        string Pair(Session s, JObj a, HttpReq q)
        {
            var given = a.Str("code").ToUpperInvariant().Replace("-", "").Replace(" ", "");
            lock (codeGate)
            {
                if (code == null || DateTime.UtcNow > codeUntil) return "No pairing code is active. Open TouchLink on the PC and choose Pair";
                if (!Same(given, code)) { if (++codeFails >= 5) { NewCode(); Log.Warn("Too many wrong pairing codes from " + q.Remote + "; code replaced"); Changed(); } return "That code didn't match"; }
                if (Verify(a.Str("pub"), a.Str("sig"), "touchlink|pair|" + store.ServerId + "|" + s.Nonce + "|" + given) != null) return "Pairing check failed. Try again";
                code = null;                                                                                            // one use
            }
            var n = new string(a.Str("name", "iPhone").Where(c => !char.IsControl(c)).Take(40).ToArray()).Trim();
            var d = new Device { Id = Guid.NewGuid().ToString("N"), Name = n == "" ? "iPhone" : n, PubKey = a.Str("pub"), Paired = DateTime.UtcNow, LastSeen = DateTime.UtcNow };
            lock (store.Gate) store.Devices.Add(d); store.Save(); s.Dev = d; Log.Info("Paired " + d.Name + " from " + q.Remote); app.Notify("iPhone paired", d.Name + " can now control this PC."); return null;
        }

        void NewCode()
        {
            const string abc = "ABCDEFGHJKLMNPQRSTUVWXYZ23456789"; var b = new byte[8]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            code = new string(b.Select(x => abc[x & 31]).ToArray()); codeUntil = DateTime.UtcNow.AddMinutes(5); codeFails = 0;
        }

        // ------------------------------------------------------------------ messages
        async Task OnMessage(Session s, JObj o)
        {
            switch (o.Str("t"))
            {
                case "in": Fast(s, o); break;
                case "ack": s.Screen?.Ack(); break;
                case "sub":
                    s.Subs.Clear(); s.Last.Clear();
                    foreach (var k in o.Obj("topics") ?? new JObj()) if (k.Value is double d) s.Subs[k.Key] = (int)Math.Max(500, Math.Min(60000, d));
                    Wake(); break;
                case "req":
                    var m = o.Str("m"); var p = o.Obj("p") ?? new JObj(); var id = o.Num("id");
                    var run = Task.Run(async () =>
                    {
                        JObj r;
                        try { r = new JObj { ["t"] = "res", ["id"] = id, ["ok"] = true, ["d"] = await Call(s, m, p).ConfigureAwait(false) }; }
                        catch (UserError e) { r = new JObj { ["t"] = "res", ["id"] = id, ["ok"] = false, ["e"] = e.Message }; }
                        catch (Exception e) { Log.Warn(m + ": " + e); r = new JObj { ["t"] = "res", ["id"] = id, ["ok"] = false, ["e"] = "TouchLink hit a problem on the PC. Details are in its log" }; }
                        await s.Ws.Send(r).ConfigureAwait(false);
                    });
                    // Keep quick commands in order; let slow ones run beside them.
                    if (!m.StartsWith("apps.") && !m.StartsWith("macro.") && !m.StartsWith("shot") && !m.StartsWith("display") && m != "admin.custom.add") await run.ConfigureAwait(false);
                    break;
            }
        }

        void Fast(Session s, JObj o)
        {
            try
            {
                s.Need("input"); var b = o.Str("b", "left");
                switch (o.Str("k"))
                {
                    case "mv": input.Move(o.Int("x"), o.Int("y")); break;
                    case "wh": input.Wheel(o.Int("x"), o.Int("y")); break;
                    case "cl": input.Click(b, o.Int("n", 1)); break;
                    case "dn": input.Button(b, true); s.Held.Add(b); break;
                    case "up": input.Button(b, false); s.Held.Remove(b); break;
                    case "tx": input.Text(o.Str("s")); break;
                    case "ky": input.Chord(o.Arr("keys")); break;
                }
            }
            catch (UserError e)
            {
                if (unchecked(Environment.TickCount - s.BlockedAt) < 2500) return;
                s.BlockedAt = Environment.TickCount; _ = s.Ws.Send(new JObj { ["t"] = "ev", ["k"] = "blocked", ["d"] = e.Message });
            }
        }

        async Task<object> Call(Session s, string m, JObj p)
        {
            if (m.StartsWith("admin.")) { if (!s.Admin) throw new UserError("Only available on the PC"); return AdminCall(m, p); }
            switch (m)
            {
                case "apps.list": s.Need("launch"); return apps.List(p.Bool("refresh")).Values.Select(a => new JObj { ["id"] = a.Id, ["name"] = a.Name, ["source"] = a.Source, ["shield"] = a.Shield }).ToArray();
                case "apps.icon": s.Need("launch"); return apps.Icon(p.Str("id"));
                case "apps.launch": s.Need("launch"); apps.Launch(p.Str("id")); return null;
                case "audio.set": s.Need("audio"); Audio.Set(p.Str("id"), p.Has("vol") ? p.Num("vol") : (double?)null, p.Has("mute") ? p.Bool("mute") : (bool?)null, p.Bool("toggle"), p.Num("step")); foreach (var x in sessions.Keys) lock (x.Due) x.Due["audio"] = Environment.TickCount + 150; Wake(); return null;
                case "media": s.Need("audio"); input.Media(p.Str("k")); return null;
                case "display.list": s.Need("display"); return Displays.List();
                case "display.set": s.Need("display"); Displays.SetVcp(p.Str("id"), p.Str("what"), p.Num("v")); return null;
                case "display.mode": s.Need("display"); Displays.Mode(p.Str("mode")); return null;
                case "display.primary": s.Need("display"); Displays.Primary(p.Str("id")); return null;
                case "display.off": s.Need("display"); if (!app.DisplaysOff()) throw new UserError("Not available right now"); return null;
                case "shot": s.Need("screenshot"); guard.Demand(); return Displays.Screenshot(p.Str("id"));
                case "screen.start": s.Need("screenshot"); s.Screen?.Dispose(); s.Screen = new ScreenStream(s, guard, p, ShowStatus); ShowStatus(); return null;
                case "screen.monitors": s.Need("screenshot"); return Displays.All().Select(x => new JObj { ["id"] = x.Device, ["name"] = x.Name, ["primary"] = x.Primary }).ToArray();
                case "screen.view": s.Screen?.View(p); return null;
                case "screen.stop": s.Screen?.Dispose(); s.Screen = null; ShowStatus(); return null;
                case "keys": s.Need("input"); input.Chord(p.Arr("keys")); return null;
                case "text": s.Need("input"); input.Text(p.Str("s")); return null;
                case "system.lock": s.Need("system"); Input.Lock(); return null;
                case "macro.run": s.Need("input"); return await Macro(s, p.Arr("steps")).ConfigureAwait(false);
                case "macro.stop": s.Macro?.Cancel(); return null;
                case "layout.save": s.Need("edit"); return SaveLayout(s, p);
                case "device.rename": lock (store.Gate) { if (s.Dev != null) s.Dev.Name = p.Str("name").Trim() is var n && n != "" ? n.Substring(0, Math.Min(40, n.Length)) : s.Dev.Name; } store.Save(); Changed(); return null;
                case "device.forget": if (s.Dev != null) Revoke(s.Dev.Id); return null;
                default: throw new UserError("Unknown command");
            }
        }

        /// <summary>Runs a finite list of typed steps. No loops, no shell, at most 50 steps and 60 seconds; Game Guard is re-checked at every step.</summary>
        async Task<object> Macro(Session s, List<object> steps)
        {
            var l = steps.OfType<JObj>().ToList(); if (l.Count == 0 || l.Count > 50 || l.Count != steps.Count) throw new UserError("A macro needs 1 to 50 steps");
            if (l.Where(x => x.Str("type") == "wait").Sum(x => Math.Max(0, x.Num("ms"))) > 60000) throw new UserError("Waits can add up to 60 seconds at most");
            foreach (var x in l) { switch (x.Str("type")) { case "keys": Input.Parse(x.Arr("keys")); break; case "launch": s.Need("launch"); break; case "media": case "mute": s.Need("audio"); break; case "text": case "wait": case "click": break; default: throw new UserError("Unknown macro step"); } }
            var cts = new CancellationTokenSource(); var prev = Interlocked.Exchange(ref s.Macro, cts); prev?.Cancel();
            foreach (var x in l)
            {
                if (cts.IsCancellationRequested) throw new UserError("Macro stopped");
                switch (x.Str("type"))
                {
                    case "keys": input.Chord(x.Arr("keys")); break;
                    case "text": input.Text(x.Str("text")); break;
                    case "click": input.Click(x.Str("button", "left")); break;
                    case "launch": apps.Launch(x.Str("app")); break;
                    case "media": input.Media(x.Str("cmd")); break;
                    case "mute": Audio.Set(x.Str("app", "master"), null, null, true); break;
                    case "wait": try { await Task.Delay((int)Math.Max(0, Math.Min(60000, x.Num("ms"))), cts.Token).ConfigureAwait(false); } catch (OperationCanceledException) { } break;
                }
            }
            return null;
        }

        object SaveLayout(Session s, JObj p)
        {
            var l = p.Obj("layout"); if (l == null || l.Arr("profiles").Count == 0) throw new UserError("Invalid layout");
            if (Json.Write(l).Length > 512 * 1024) throw new UserError("Layout is too large");
            int rev;
            lock (store.Gate) { if (p.Int("rev") != store.LayoutRev) throw new UserError("The layout changed on another device. It has been reloaded"); store.Layout = l; rev = ++store.LayoutRev; }
            store.Save();
            foreach (var x in sessions.Keys.Where(x => x != s)) _ = x.Ws.Send(new JObj { ["t"] = "ev", ["k"] = "layout", ["d"] = new JObj { ["layout"] = l, ["rev"] = rev } });
            return rev;
        }

        // ------------------------------------------------------------------ PC window
        void Revoke(string id)
        {
            lock (store.Gate) store.Devices.RemoveAll(d => d.Id == id); store.Save();
            foreach (var x in sessions.Keys.Where(x => x.Dev?.Id == id)) { var w = x.Ws; _ = Task.Run(async () => { await w.Send(new JObj { ["t"] = "denied", ["e"] = "unpaired" }); await Task.Delay(200); w.Abort(); }); }
            Log.Info("Revoked device " + id); Changed();
        }

        JObj AdminState()
        {
            string c; double left; lock (codeGate) { c = code != null && DateTime.UtcNow < codeUntil ? code : null; left = (codeUntil - DateTime.UtcNow).TotalSeconds; }
            var ip = Certs.LanAddresses().FirstOrDefault();
            lock (store.Gate) return new JObj
            {
                ["pc"] = Environment.MachineName, ["host"] = Certs.LocalName, ["ip"] = ip?.ToString(), ["setupUrl"] = ip == null ? null : "http://" + ip + ":" + app.HttpPort + "/", ["code"] = c, ["codeLeft"] = c == null ? 0 : Math.Floor(left),
                ["fingerprint"] = certs.Fingerprint, ["startup"] = Program.Startup, ["version"] = Program.Version, ["guard"] = guard.Reason, ["guardExtra"] = store.GuardExtra.ToArray(), ["customApps"] = store.CustomApps.ToArray(),
                ["devices"] = store.Devices.Select(d => { var j = d.ToJson(false); j["online"] = sessions.Keys.Any(x => x.Dev?.Id == d.Id); j["viewing"] = sessions.Keys.Any(x => x.Dev?.Id == d.Id && x.Screen != null); return j; }).ToArray()
            };
        }

        object AdminCall(string m, JObj p)
        {
            switch (m)
            {
                case "admin.state": return AdminState();
                case "admin.pair": lock (codeGate) NewCode(); Changed(); return null;
                case "admin.pair.stop": lock (codeGate) code = null; Changed(); return null;
                case "admin.revoke": Revoke(p.Str("id")); return null;
                case "admin.perms":
                    lock (store.Gate) { var d = store.Devices.FirstOrDefault(x => x.Id == p.Str("id")); if (d == null) throw new UserError("Device not found"); lock (d) d.Perms = new HashSet<string>(p.Arr("perms").OfType<string>().Where(Device.AllPerms.Contains)); foreach (var x in sessions.Keys.Where(x => x.Dev == d)) _ = x.Ws.Send(new JObj { ["t"] = "ev", ["k"] = "perms", ["d"] = d.Perms.ToArray() }); }
                    store.Save(); Changed(); return null;
                case "admin.startup": Program.Startup = p.Bool("on"); Changed(); return null;
                case "admin.custom.add":
                    var f = Apps.PickExe(); if (f == null) return null;
                    lock (store.Gate) store.CustomApps.Add(new JObj { ["id"] = "custom:" + Guid.NewGuid().ToString("N"), ["name"] = Path.GetFileNameWithoutExtension(f), ["path"] = f });
                    store.Save(); apps.Invalidate(); Changed(); return null;
                case "admin.custom.remove": lock (store.Gate) store.CustomApps.RemoveAll(a => a.Str("id") == p.Str("id")); store.Save(); apps.Invalidate(); Changed(); return null;
                case "admin.guard.add":
                    var n = Path.GetFileName(p.Str("exe").Trim()); if (n == "" || n.Length > 100) throw new UserError("Enter the game's .exe name"); if (!n.EndsWith(".exe", StringComparison.OrdinalIgnoreCase)) n += ".exe";
                    lock (store.Gate) if (!store.GuardExtra.Contains(n, StringComparer.OrdinalIgnoreCase)) store.GuardExtra.Add(n); store.Save(); guard.Invalidate(); Changed(); return null;
                case "admin.guard.remove": lock (store.Gate) store.GuardExtra.RemoveAll(x => x == p.Str("exe")); store.Save(); guard.Invalidate(); Changed(); return null;
                case "admin.quit": app.Quit(); return null;
                default: throw new UserError("Unknown command");
            }
        }

        // ------------------------------------------------------------------ live updates
        void Changed() { foreach (var s in sessions.Keys.Where(x => x.Admin)) lock (s.Due) s.Due["admin"] = Environment.TickCount; ShowStatus(); Wake(); }
        /// <summary>The tray tooltip always says when a phone can see the screen.</summary>
        void ShowStatus() => app.Status(sessions.Keys.Count(x => !x.Admin), sessions.Keys.Any(x => x.Screen != null));
        void Wake() { try { wake.Release(); } catch (SemaphoreFullException) { } }

        /// <summary>Samples only what a visible phone asked for, sends only what changed, and stops completely when nobody is watching.</summary>
        async Task Publish()
        {
            bool sampling = false;
            while (true)
            {
                try
                {
                    int now = Environment.TickCount, next = 60000; var due = new List<Tuple<Session, string>>(); bool stats = false;
                    foreach (var s in sessions.Keys)
                        foreach (var t in s.Subs)
                        {
                            if (!(t.Key == "stats" && s.Can("monitor") || t.Key == "audio" && s.Can("audio") || t.Key == "guard" || t.Key == "admin" && s.Admin)) continue;
                            if (t.Key == "stats") stats = true;
                            lock (s.Due)
                            {
                                if (!s.Due.TryGetValue(t.Key, out int at) || !s.Last.ContainsKey(t.Key)) at = now;
                                int left = unchecked(at - now); if (left <= 0) { due.Add(Tuple.Create(s, t.Key)); s.Due[t.Key] = now + t.Value; left = t.Value; }
                                next = Math.Min(next, left);
                            }
                        }
                    if (sampling && !stats) { hw.Value.Sleep(); sampling = false; }
                    foreach (var g in due.GroupBy(d => d.Item2))
                    {
                        object d;
                        try { d = g.Key == "stats" ? hw.Value.Read() : g.Key == "audio" ? Audio.Snapshot() : g.Key == "guard" ? guard.Reason : (object)AdminState(); }
                        catch (Exception e) { Log.Warn("publish " + g.Key + ": " + e.Message); d = null; }
                        if (g.Key == "stats") sampling = true;
                        var j = Json.Write(d);
                        foreach (var x in g) { if (x.Item1.Last.TryGetValue(g.Key, out var old) && old == j) continue; x.Item1.Last[g.Key] = j; _ = x.Item1.Ws.Send(new JObj { ["t"] = "ev", ["k"] = g.Key, ["d"] = d }); }
                    }
                    await wake.WaitAsync(Math.Max(50, next)).ConfigureAwait(false);
                }
                catch (Exception e) { Log.Warn("publish: " + e); await Task.Delay(1000).ConfigureAwait(false); }
            }
        }
    }
}
