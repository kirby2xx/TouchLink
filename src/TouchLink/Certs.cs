using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;

namespace TouchLink
{
    /// <summary>
    /// A private certificate authority unique to this PC. iPhones only allow secure WebSockets and installable web apps
    /// on trusted HTTPS, and that has to work offline. The authority is name-constrained to ".local" names and private
    /// IPv4 ranges, so it cannot be used to impersonate internet sites.
    /// </summary>
    public sealed class Certs
    {
        readonly string dir; readonly object gate = new object();
        X509Certificate2 ca; X509Certificate2 leaf; string leafNames = "";
        public Certs(string dir)
        {
            this.dir = dir;
#if TEST_WINE   // Wine has no usable certificate store; the TLS half is tested separately (see docs/TESTING.md)
            ca = new X509Certificate2();
#else
            EnsureCa();
#endif
        }

        public static string HostName => Dns.GetHostName().Split('.')[0].ToLowerInvariant();
        public static string LocalName => HostName + ".local";

        static NetworkInterface[] Interfaces() { try { return NetworkInterface.GetAllNetworkInterfaces(); } catch (NetworkInformationException e) { Log.Warn("network list: " + e.Message); return new NetworkInterface[0]; } }

        public static List<IPAddress> LanAddresses()
        {
            var r = new List<Tuple<int, IPAddress>>();
            foreach (var n in Interfaces())
            {
                if (n.OperationalStatus != OperationalStatus.Up || n.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                var p = n.GetIPProperties();
                bool gw; try { gw = p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !g.Address.Equals(IPAddress.Any)); } catch (Exception) { gw = false; }
                foreach (var a in p.UnicastAddresses)
                    if (a.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivate(a.Address)) r.Add(Tuple.Create(gw ? 0 : 1, a.Address));
            }
#if TEST_WINE || TEST_LINUX   // the test sandbox has no LAN
            r.Add(Tuple.Create(0, IPAddress.Parse("192.168.1.50")));
#endif
            return r.OrderBy(x => x.Item1).Select(x => x.Item2).Distinct().ToList();
        }

        public static bool IsPrivate(IPAddress a)
        {
            if (a.IsIPv4MappedToIPv6) a = a.MapToIPv4();
            if (IPAddress.IsLoopback(a)) return true;
            var b = a.GetAddressBytes();
            if (b.Length == 4) return b[0] == 10 || (b[0] == 172 && b[1] >= 16 && b[1] < 32) || (b[0] == 192 && b[1] == 168) || (b[0] == 169 && b[1] == 254);
            if (a.IsIPv6LinkLocal || (b[0] & 0xfe) == 0xfc) return true;
            // A global IPv6 address is accepted only if it is on the same /64 as this PC.
            foreach (var n in Interfaces())
                foreach (var u in n.GetIPProperties().UnicastAddresses)
                    if (u.Address.AddressFamily == AddressFamily.InterNetworkV6 && u.Address.GetAddressBytes().Take(8).SequenceEqual(b.Take(8))) return true;
            return false;
        }

        static RSA NewKey() => RSA.Create(2048);
        static byte[] Serial() { var b = new byte[16]; using (var g = RandomNumberGenerator.Create()) g.GetBytes(b); b[0] = (byte)((b[0] & 0x7f) | 1); return b; }

        void EnsureCa()
        {
            var f = Path.Combine(dir, "ca.bin");
            if (File.Exists(f))
            {
                try { ca = Load(Dpapi.Unprotect(File.ReadAllBytes(f))); if (ca.NotAfter > DateTime.Now.AddDays(400)) return; }
                catch (Exception e) { Log.Warn("Could not load certificate authority, making a new one: " + e.Message); }
            }
            using (var key = NewKey())
            {
                var req = new CertificateRequest($"CN=TouchLink ({HostName}), O=TouchLink local pairing", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                req.CertificateExtensions.Add(new X509BasicConstraintsExtension(true, true, 0, true));
                req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.KeyCertSign | X509KeyUsageFlags.CrlSign, true));
                req.CertificateExtensions.Add(new X509SubjectKeyIdentifierExtension(req.PublicKey, false));
                req.CertificateExtensions.Add(new X509Extension("2.5.29.30", NameConstraints(), false));
                using (var c = req.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddYears(10)))
                {
                    var pfx = c.Export(X509ContentType.Pfx);
                    File.WriteAllBytes(f, Dpapi.Protect(pfx)); ca = Load(pfx);
                }
            }
            Log.Info("Created local certificate authority " + Fingerprint);
        }

        static X509Certificate2 Load(byte[] pfx) => new X509Certificate2(pfx, (string)null, X509KeyStorageFlags.UserKeySet | X509KeyStorageFlags.Exportable);

        /// <summary>DER for NameConstraints: permitted = DNS "local" and the bare host name, private IPv4 ranges.</summary>
        static byte[] NameConstraints()
        {
            byte[] Tlv(byte t, params byte[][] c) { var d = c.SelectMany(x => x).ToArray(); var l = d.Length < 128 ? new[] { (byte)d.Length } : new byte[] { 0x81, (byte)d.Length }; return new[] { t }.Concat(l).Concat(d).ToArray(); }
            byte[] Dn(string s) => Tlv(0x30, Tlv(0x82, Encoding.ASCII.GetBytes(s)));
            byte[] Ip(params byte[] b) => Tlv(0x30, Tlv(0x87, b));
            return Tlv(0x30, Tlv(0xA0, Dn("local"), Ip(10, 0, 0, 0, 255, 0, 0, 0), Ip(172, 16, 0, 0, 255, 240, 0, 0), Ip(192, 168, 0, 0, 255, 255, 0, 0), Ip(169, 254, 0, 0, 255, 255, 0, 0)));
        }

        #if TEST_WINE
        public string Fingerprint => "test";
#else
        public string Fingerprint { get { using (var s = SHA256.Create()) return string.Join(" ", s.ComputeHash(ca.RawData).Select(b => b.ToString("X2"))); } }
        #endif
        public byte[] CaDer => ca.RawData;

        /// <summary>Server certificate for the PC's current names and addresses; reissued when they change.</summary>
        public X509Certificate2 Server()
        {
            lock (gate)
            {
                var ips = LanAddresses(); var names = LocalName + "|" + string.Join("|", ips.Select(i => i.ToString()).OrderBy(x => x, StringComparer.Ordinal));
                if (leaf != null && names == leafNames && leaf.NotAfter > DateTime.Now.AddDays(30)) return leaf;
                using (var key = NewKey())
                {
                    var req = new CertificateRequest("CN=" + LocalName, key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
                    var san = new SubjectAlternativeNameBuilder(); san.AddDnsName(LocalName); foreach (var i in ips) san.AddIpAddress(i);
                    req.CertificateExtensions.Add(san.Build());
                    req.CertificateExtensions.Add(new X509BasicConstraintsExtension(false, false, 0, true));
                    req.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, true));
                    req.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new Oid("1.3.6.1.5.5.7.3.1") }, false));
                    using (var c = req.Create(ca, DateTimeOffset.UtcNow.AddHours(-12), DateTimeOffset.UtcNow.AddDays(390), Serial()))
                    using (var k = c.CopyWithPrivateKey(key)) leaf = Load(k.Export(X509ContentType.Pfx));
                }
                leafNames = names; Log.Info("Issued server certificate for " + names); return leaf;
            }
        }

        public byte[] MobileConfig()
        {
            string b64 = Convert.ToBase64String(ca.RawData, Base64FormattingOptions.InsertLineBreaks);
            string Uid(string s) { using (var m = SHA256.Create()) return new Guid(m.ComputeHash(ca.RawData.Concat(Encoding.ASCII.GetBytes(s)).ToArray()).Take(16).ToArray()).ToString().ToUpperInvariant(); }
            var host = System.Security.SecurityElement.Escape(HostName);
            return Encoding.UTF8.GetBytes($@"<?xml version=""1.0"" encoding=""UTF-8""?>
<!DOCTYPE plist PUBLIC ""-//Apple//DTD PLIST 1.0//EN"" ""http://www.apple.com/DTDs/PropertyList-1.0.dtd"">
<plist version=""1.0""><dict>
<key>PayloadContent</key><array><dict>
<key>PayloadCertificateFileName</key><string>touchlink.cer</string>
<key>PayloadContent</key><data>{b64}</data>
<key>PayloadDescription</key><string>Lets this iPhone verify your PC. Limited to local network addresses.</string>
<key>PayloadDisplayName</key><string>TouchLink ({host})</string>
<key>PayloadIdentifier</key><string>app.touchlink.{host}.ca</string>
<key>PayloadType</key><string>com.apple.security.root</string>
<key>PayloadUUID</key><string>{Uid("ca")}</string><key>PayloadVersion</key><integer>1</integer>
</dict></array>
<key>PayloadDescription</key><string>Secure connection to {host} over your own Wi-Fi.</string>
<key>PayloadDisplayName</key><string>TouchLink for {host}</string>
<key>PayloadIdentifier</key><string>app.touchlink.{host}</string>
<key>PayloadRemovalDisallowed</key><false/>
<key>PayloadType</key><string>Configuration</string>
<key>PayloadUUID</key><string>{Uid("profile")}</string><key>PayloadVersion</key><integer>1</integer>
</dict></plist>");
        }
    }
}
