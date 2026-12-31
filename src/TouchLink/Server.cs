using System;
using System.Collections.Generic;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace TouchLink
{
    public sealed class HttpReq { public string Method, Path; public Dictionary<string, string> Headers = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); public IPAddress Remote; public string H(string k) => Headers.TryGetValue(k, out var v) ? v : ""; }
    public sealed class HttpRes { public int Status = 200; public string Type = "text/plain; charset=utf-8"; public byte[] Body = new byte[0]; public Dictionary<string, string> Headers = new Dictionary<string, string>(); }

    /// <summary>Small HTTP/1.1 + WebSocket server over TCP or TLS. Avoids http.sys so no URL reservations or admin rights are needed.</summary>
    public sealed class WebServer
    {
        const int MaxConnections = 64;
        readonly TcpListener listener; readonly Func<X509Certificate2> cert; readonly Func<HttpReq, HttpRes> http; readonly Func<HttpReq, WebSocketConn, Task> ws;
        int active; volatile bool stopped;
        public WebServer(TcpListener l, Func<X509Certificate2> cert, Func<HttpReq, HttpRes> http, Func<HttpReq, WebSocketConn, Task> ws) { listener = l; this.cert = cert; this.http = http; this.ws = ws; }
        public void Start() { listener.Start(64); _ = Accept(); }
        public void Stop() { stopped = true; listener.Stop(); }

        async Task Accept()
        {
            while (!stopped)
            {
                TcpClient c;
                try { c = await listener.AcceptTcpClientAsync().ConfigureAwait(false); }
                catch (Exception) when (stopped) { return; }
                catch (SocketException e) { Log.Warn("accept: " + e.Message); await Task.Delay(200).ConfigureAwait(false); continue; }
                var ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address;
                if (Volatile.Read(ref active) >= MaxConnections || !Certs.IsPrivate(ip)) { c.Close(); continue; }
                Interlocked.Increment(ref active);
                _ = Task.Run(async () =>
                {
                    try { using (c) await Handle(c, ip).ConfigureAwait(false); }
                    catch (Exception e) when (e is IOException || e is SocketException || e is ObjectDisposedException || e is AuthenticationException || e is InvalidDataException || e is TimeoutException) { }
                    catch (Exception e) { Log.Warn("connection: " + e); }
                    finally { Interlocked.Decrement(ref active); }
                });
            }
        }

        async Task Handle(TcpClient c, IPAddress ip)
        {
            c.NoDelay = true;
            Stream s = c.GetStream();
            // A stalled handshake or header is dropped by closing the socket.
            using (var guard = new Timer(_ => { try { c.Close(); } catch (Exception) { } }, null, 15000, Timeout.Infinite))
            {
                if (cert != null)
                {
                    var ssl = new SslStream(s, false); s = ssl;
                    await ssl.AuthenticateAsServerAsync(cert(), false, SslProtocols.Tls12, false).ConfigureAwait(false);
                }
                var rd = new BufReader(s);
                while (true)
                {
                    guard.Change(15000, Timeout.Infinite);
                    var q = await ReadReq(rd).ConfigureAwait(false);
                    if (q == null) return;
                    q.Remote = ip;
                    if (q.H("Upgrade").Equals("websocket", StringComparison.OrdinalIgnoreCase))
                    {
                        if (ws == null || q.Path != "/ws" || q.H("Sec-WebSocket-Version") != "13" || !OriginOk(q)) { await Write(s, new HttpRes { Status = 403 }, false).ConfigureAwait(false); return; }
                        string acc; using (var sha = SHA1.Create()) acc = Convert.ToBase64String(sha.ComputeHash(Encoding.ASCII.GetBytes(q.H("Sec-WebSocket-Key") + "258EAFA5-E914-47DA-95CA-C5AB0DC85B11")));
                        var hs = Encoding.ASCII.GetBytes("HTTP/1.1 101 Switching Protocols\r\nUpgrade: websocket\r\nConnection: Upgrade\r\nSec-WebSocket-Accept: " + acc + "\r\n\r\n");
                        await s.WriteAsync(hs, 0, hs.Length).ConfigureAwait(false); await s.FlushAsync().ConfigureAwait(false);
                        guard.Change(Timeout.Infinite, Timeout.Infinite);
                        using (var conn = new WebSocketConn(rd, s, c)) await ws(q, conn).ConfigureAwait(false);
                        return;
                    }
                    HttpRes r = q.Method == "GET" || q.Method == "HEAD" ? http(q) : new HttpRes { Status = 405 };
                    bool keep = !q.H("Connection").Equals("close", StringComparison.OrdinalIgnoreCase) && r.Status < 400;
                    await Write(s, r, keep, q.Method == "HEAD").ConfigureAwait(false);
                    if (!keep) return;
                }
            }
        }

        // Only pages served by this very host may open the socket (blocks other websites and DNS rebinding).
        bool OriginOk(HttpReq q) => q.H("Origin").Equals((cert != null ? "https://" : "http://") + q.H("Host"), StringComparison.OrdinalIgnoreCase);

        static async Task<HttpReq> ReadReq(BufReader rd)
        {
            var line = await rd.Line(4096).ConfigureAwait(false);
            if (string.IsNullOrEmpty(line)) return null;
            var p = line.Split(' ');
            if (p.Length != 3 || !p[2].StartsWith("HTTP/1.")) throw new InvalidDataException();
            var q = new HttpReq { Method = p[0], Path = p[1].Split('?')[0] };
            for (int n = 0; ; n++)
            {
                if (n > 64) throw new InvalidDataException();
                line = await rd.Line(8192).ConfigureAwait(false);
                if (line == null) return null;
                if (line == "") break;
                int i = line.IndexOf(':'); if (i <= 0) throw new InvalidDataException();
                q.Headers[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim();
            }
            if ((q.H("Content-Length") != "" && q.H("Content-Length") != "0") || q.H("Transfer-Encoding") != "") throw new InvalidDataException(); // no request accepts a body
            return q;
        }

        static async Task Write(Stream s, HttpRes r, bool keep, bool head = false)
        {
            var sb = new StringBuilder("HTTP/1.1 ").Append(r.Status).Append(r.Status == 200 ? " OK" : " Error").Append("\r\nContent-Type: ").Append(r.Type).Append("\r\nContent-Length: ").Append(r.Body.Length)
                .Append("\r\nConnection: ").Append(keep ? "keep-alive" : "close").Append("\r\nX-Content-Type-Options: nosniff\r\nX-Frame-Options: DENY\r\nReferrer-Policy: no-referrer\r\n");
            foreach (var h in r.Headers) sb.Append(h.Key).Append(": ").Append(h.Value).Append("\r\n");
            var b = Encoding.ASCII.GetBytes(sb.Append("\r\n").ToString());
            await s.WriteAsync(b, 0, b.Length).ConfigureAwait(false);
            if (!head && r.Body.Length > 0) await s.WriteAsync(r.Body, 0, r.Body.Length).ConfigureAwait(false);
            await s.FlushAsync().ConfigureAwait(false);
        }
    }

    public sealed class BufReader
    {
        readonly Stream s; readonly byte[] buf = new byte[16384]; int pos, len;
        public BufReader(Stream s) { this.s = s; }
        async Task<bool> Fill() { pos = 0; len = await s.ReadAsync(buf, 0, buf.Length).ConfigureAwait(false); return len > 0; }
        public async Task<string> Line(int max)
        {
            var sb = new StringBuilder();
            while (true)
            {
                if (pos >= len && !await Fill().ConfigureAwait(false)) return null;
                char c = (char)buf[pos++];
                if (c == '\n') return sb.ToString().TrimEnd('\r');
                if (sb.Length >= max) throw new InvalidDataException();
                sb.Append(c);
            }
        }
        public async Task<bool> Exact(byte[] d, int n)
        {
            int o = 0;
            while (o < n)
            {
                if (pos >= len && !await Fill().ConfigureAwait(false)) return false;
                int t = Math.Min(n - o, len - pos); Buffer.BlockCopy(buf, pos, d, o, t); pos += t; o += t;
            }
            return true;
        }
    }

    public sealed class WebSocketConn : IDisposable
    {
        readonly BufReader rd; readonly Stream s; readonly TcpClient c; readonly SemaphoreSlim sendLock = new SemaphoreSlim(1, 1);
        readonly Timer ping; long lastRecv = Environment.TickCount; volatile bool closed;
        public int MaxMessage = 8192; // raised after authentication
        public WebSocketConn(BufReader rd, Stream s, TcpClient c)
        {
            this.rd = rd; this.s = s; this.c = c;
            ping = new Timer(_ => { if (unchecked(Environment.TickCount - (int)Interlocked.Read(ref lastRecv)) > 70000) Abort(); else _ = Frame(9, new byte[0]); }, null, 25000, 25000);
        }

        /// <summary>Next text message, or null when the connection has ended.</summary>
        public async Task<string> Receive()
        {
            var ms = new MemoryStream(); var h = new byte[8]; var mask = new byte[4];
            while (true)
            {
                if (!await rd.Exact(h, 2).ConfigureAwait(false)) return null;
                bool fin = (h[0] & 0x80) != 0; int op = h[0] & 15; bool masked = (h[1] & 0x80) != 0; long n = h[1] & 127;
                if (!masked || (h[0] & 0x70) != 0) return null;
                if (n == 126) { if (!await rd.Exact(h, 2).ConfigureAwait(false)) return null; n = h[0] << 8 | h[1]; }
                else if (n == 127) { if (!await rd.Exact(h, 8).ConfigureAwait(false)) return null; n = 0; for (int i = 0; i < 8; i++) n = n << 8 | h[i]; }
                if (n < 0 || n + ms.Length > MaxMessage) return null;
                if (!await rd.Exact(mask, 4).ConfigureAwait(false)) return null;
                var d = new byte[n]; if (!await rd.Exact(d, (int)n).ConfigureAwait(false)) return null;
                for (int i = 0; i < d.Length; i++) d[i] ^= mask[i & 3];
                Interlocked.Exchange(ref lastRecv, Environment.TickCount);
                if (op == 8) { await Frame(8, new byte[0]).ConfigureAwait(false); return null; }
                if (op == 9) { await Frame(10, d).ConfigureAwait(false); continue; }
                if (op == 10) continue;
                if (op != 1 && op != 0) return null;
                ms.Write(d, 0, d.Length);
                if (fin) return Encoding.UTF8.GetString(ms.ToArray());
            }
        }

        public Task Send(object json) => Frame(1, Encoding.UTF8.GetBytes(Json.Write(json)));

        public Task SendBinary(byte[] d) => Frame(2, d);

        async Task Frame(int op, byte[] d)
        {
            if (closed) return;
            var h = d.Length < 126 ? new[] { (byte)(0x80 | op), (byte)d.Length } : d.Length < 65536 ? new[] { (byte)(0x80 | op), (byte)126, (byte)(d.Length >> 8), (byte)d.Length }
                : new[] { (byte)(0x80 | op), (byte)127, (byte)0, (byte)0, (byte)0, (byte)0, (byte)(d.Length >> 24), (byte)(d.Length >> 16), (byte)(d.Length >> 8), (byte)d.Length };
            var all = new byte[h.Length + d.Length]; Buffer.BlockCopy(h, 0, all, 0, h.Length); Buffer.BlockCopy(d, 0, all, h.Length, d.Length);
            if (!await sendLock.WaitAsync(10000).ConfigureAwait(false)) { Abort(); return; }
            try
            {
                using (new Timer(_ => Abort(), null, 10000, Timeout.Infinite)) { await s.WriteAsync(all, 0, all.Length).ConfigureAwait(false); await s.FlushAsync().ConfigureAwait(false); }
            }
            catch (Exception) { Abort(); }
            finally { sendLock.Release(); }
        }
        public void Abort() { closed = true; try { c.Close(); } catch (Exception) { } }
        public void Dispose() { ping.Dispose(); Abort(); }
    }
}
