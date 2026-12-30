using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace RouterWatch
{
    /// What a device says about itself. Everything here was announced by the device or the router; nothing is made up.
    class Clue { public string Name = "", Model = "", Maker = "", System = ""; }

    /// Works out a phone's maker from the words in its name or model.
    static class Guess
    {
        static readonly string[][] Words =
        {
            new[] { "Apple", @"iphone|ipad|ipod|macbook|imac|mac-?mini|apple|airpods|homepod|watch\d,\d" },
            new[] { "Samsung", @"samsung|galaxy|\bsm-[a-z]\d{3}|\bgt-[a-z]\d{4}" },
            new[] { "Tecno", @"tecno|\bcamon\b|\bspark[ -]?(go|\d)|\bphantom[ -]?[xv]\b|\bpova\b" },
            new[] { "Infinix", @"infinix" }, new[] { "itel", @"\bitel\b" },
            new[] { "Xiaomi", @"xiaomi|redmi|\bpoco\b|\bmi[ -]?(\d|note|max|mix|a\d|box|tv)" },
            new[] { "Huawei", @"huawei|\bmatepad|\bmate[ -]?\d|\bnova[ -]?\d|\bp(30|40|50|60)[ -]?(pro|lite)" }, new[] { "Honor", @"\bhonor\b" },
            new[] { "Google", @"\bpixel\b|chromecast|google|\bnest\b" }, new[] { "OnePlus", @"one ?plus" },
            new[] { "Oppo", @"\boppo\b|\bcph\d{4}" }, new[] { "Realme", @"realme|\brmx\d{4}" }, new[] { "Vivo", @"\bvivo\b" },
            new[] { "Nokia", @"nokia" }, new[] { "Motorola", @"motorola|\bmoto\b" }, new[] { "Sony", @"\bsony\b|xperia|bravia|playstation|\bps[45]\b" },
            new[] { "Amazon", @"amazon|fire ?tv|\baft[a-z]{1,6}\d*\b|\bkindle\b|\becho\b|alexa" }, new[] { "LG", @"\blg\b|webos" },
            new[] { "Hisense", @"hisense" }, new[] { "TCL", @"\btcl\b" }, new[] { "Roku", @"\broku\b" }, new[] { "Microsoft", @"\bxbox\b|\bsurface\b" },
            new[] { "Nintendo", @"nintendo" }, new[] { "HP", @"\bhp\b|hewlett" }, new[] { "Canon", @"\bcanon\b" }, new[] { "Epson", @"\bepson\b" }
        };
        public static string Maker(params string[] texts)
        {
            foreach (string t in texts.Where(x => !string.IsNullOrEmpty(x)))
                foreach (var w in Words) if (Regex.IsMatch(t.Replace('_', ' '), w[1], RegexOptions.IgnoreCase) || Regex.IsMatch(Pretty(t), w[1], RegexOptions.IgnoreCase)) return w[0];
            return "";
        }
        /// The kind of software a device names when it asks the router for an address, such as "android-dhcp-14".
        public static string System(string t)
        {
            t = t ?? ""; var m = Regex.Match(t, @"android-dhcp-(\d+)", RegexOptions.IgnoreCase);
            if (m.Success) return "Android " + m.Groups[1].Value;
            return Regex.IsMatch(t, "android|dhcpcd.*android", RegexOptions.IgnoreCase) ? "Android" : Regex.IsMatch(t, @"^MSFT", RegexOptions.IgnoreCase) ? "Windows" : "";
        }
        /// Names that say nothing, such as "android-3f9a81c2", "localhost" or a bare address.
        public static bool Empty(string n)
        {
            n = (n ?? "").Trim();
            return n.Length < 2 || Regex.IsMatch(n, @"^(localhost|unknown|none|null|android|host|--|\*)$|^(android|amazon|host|dhcp|ip)[-_][0-9a-f.-]{6,}$|^[0-9a-f]{8,}$|^([0-9a-f]{2}[-:]){5}[0-9a-f]{2}$|^\d+([.-]\d+){3}$|^[0-9a-f]{8}-[0-9a-f-]{20,}$", RegexOptions.IgnoreCase);
        }
        static readonly Dictionary<string, string> Apple = new Dictionary<string, string> { { "iphone", "iPhone" }, { "ipad", "iPad" }, { "macbookpro", "MacBook Pro" }, { "macbookair", "MacBook Air" }, { "macbook", "MacBook" }, { "macmini", "Mac mini" }, { "imac", "iMac" }, { "mac", "Mac" }, { "appletv", "Apple TV" }, { "audioaccessory", "HomePod" }, { "watch", "Apple Watch" } };
        /// "iPhone15,3" means nothing to people; "iPhone" does.
        public static string Model(string m)
        {
            m = Clean(m); var a = Regex.Match(m, @"^([A-Za-z]+)\d+,\d+$"); string v;
            return a.Success && Apple.TryGetValue(a.Groups[1].Value.ToLowerInvariant(), out v) ? v : m;
        }
        public static string Clean(string s)
        {
            s = Regex.Replace(s ?? "", @"[\p{C}]+", " ").Trim(); return s.Length > 48 ? s.Substring(0, 48).Trim() : s;
        }
        /// "Kofis-iPhone" reads better as "Kofis iPhone".
        public static string Pretty(string n)
        {
            if (n.IndexOf(' ') < 0) n = n.Replace('-', ' ').Replace('_', ' ').Trim();
            return n.Length > 1 && n[0] >= 'a' && n[0] <= 'z' && n == n.ToLowerInvariant() ? char.ToUpperInvariant(n[0]) + n.Substring(1) : n;     // leaves "iPhone" alone
        }
    }

    /// Asks devices on the home network to introduce themselves, the way casting, printing and file sharing do:
    /// mDNS (Apple, Android TV, printers), SSDP (TVs, consoles) and NetBIOS (Windows). Sends only standard "who are you" questions.
    static class Names
    {
        static readonly string[] Services = { "_companion-link", "_airplay", "_raop", "_rdlink", "_apple-mobdev2", "_device-info", "_googlecast", "_androidtvremote2", "_amzn-wplay", "_spotify-connect", "_hap", "_ipp", "_printer", "_smb", "_workstation" };

        public static Dictionary<string, Clue> Find(string selfIp, List<string> ips)
        {
            var got = new Dictionary<string, Clue>(); foreach (string ip in ips) got[ip] = new Clue();
            var work = new Action[] { () => Mdns(selfIp, got), () => Ssdp(selfIp, got), () => NetBios(selfIp, got) };
            Task.WaitAll(work.Select(w => Task.Run(() => { try { w(); } catch (Exception ex) { Store.Log("Names: " + ex.Message); } })).ToArray(), 12000);
            return got;
        }
        static void Set(ref string field, string value) { value = Guess.Clean(value); if (field.Length == 0 && value.Length > 0) field = value; }

        /// Collects answers for a few seconds. Only answers from the devices being asked about are looked at.
        static void Listen(Socket s, Dictionary<string, Clue> got, int ms, Action<byte[], int, Clue, string> use)
        {
            var end = DateTime.UtcNow.AddMilliseconds(ms); var buf = new byte[9000]; int count = 0;
            while (DateTime.UtcNow < end && count++ < 2000)
            {
                if (!s.Poll(100000, SelectMode.SelectRead)) continue;
                EndPoint from = new IPEndPoint(IPAddress.Any, 0); int n;
                try { n = s.ReceiveFrom(buf, ref from); } catch (SocketException) { continue; }      // "port closed" from a device that doesn't take part
                string ip = ((IPEndPoint)from).Address.ToString(); Clue c;
                if (got.TryGetValue(ip, out c)) try { lock (c) use(buf, n, c, ip); } catch (Exception) { }   // a garbled answer is skipped
            }
        }
        static Socket Udp(string selfIp)
        {
            var s = new Socket(AddressFamily.InterNetwork, SocketType.Dgram, ProtocolType.Udp); s.Bind(new IPEndPoint(IPAddress.Parse(selfIp), 0));
            s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastInterface, IPAddress.Parse(selfIp).GetAddressBytes());
            s.SetSocketOption(SocketOptionLevel.IP, SocketOptionName.MulticastTimeToLive, 2); return s;
        }
        static void Send(Socket s, byte[] data, string ip, int port) { try { s.SendTo(data, new IPEndPoint(IPAddress.Parse(ip), port)); } catch (SocketException) { } }

        // ------------------------------------------------------------ mDNS

        static byte[] Ask(IEnumerable<string> names)
        {
            var list = names.ToList(); var m = new MemoryStream(); m.Write(new byte[] { 0, 1, 0, 0, 0, (byte)list.Count, 0, 0, 0, 0, 0, 0 }, 0, 12);
            foreach (string n in list)
            {
                foreach (string part in n.Split('.')) { var b = Encoding.UTF8.GetBytes(part); m.WriteByte((byte)b.Length); m.Write(b, 0, b.Length); }
                m.Write(new byte[] { 0, 0, 12, 0x80, 1 }, 0, 5);                 // PTR, answer to me directly
            }
            return m.ToArray();
        }
        static void Mdns(string selfIp, Dictionary<string, Clue> got)
        {
            using (var s = Udp(selfIp))
            {
                var services = Ask(Services.Select(x => x + "._tcp.local"));
                for (int round = 0; round < 2; round++)
                {
                    Send(s, services, "224.0.0.251", 5353);
                    foreach (string ip in got.Keys)
                    {
                        var q = Ask(new[] { string.Join(".", ip.Split('.').Reverse()) + ".in-addr.arpa" });
                        Send(s, q, "224.0.0.251", 5353); Send(s, q, ip, 5353); Send(s, services, ip, 5353);
                    }
                    Listen(s, got, 1700, ReadMdns);
                }
            }
        }
        static string Name(byte[] b, int len, ref int at)
        {
            var parts = new List<string>(); int p = at, jumps = 0; bool jumped = false;
            while (true)
            {
                if (p >= len) throw new InvalidDataException();
                int n = b[p];
                if (n == 0) { p++; break; }
                if ((n & 0xC0) == 0xC0) { if (++jumps > 20 || p + 1 >= len) throw new InvalidDataException(); int to = (n & 0x3F) << 8 | b[p + 1]; if (!jumped) at = p + 2; jumped = true; p = to; continue; }
                if (n > 63 || p + 1 + n > len || parts.Count > 40) throw new InvalidDataException();
                parts.Add(Encoding.UTF8.GetString(b, p + 1, n)); p += 1 + n;
            }
            if (!jumped) at = p;
            return string.Join("\u0001", parts);           // labels can contain dots, so keep them apart
        }
        public static void ReadMdns(byte[] b, int len, Clue c, string ip)
        {
            if (len < 12 || (b[2] & 0x80) == 0) return;
            Func<int, int> u16 = i => { if (i + 1 >= len) throw new InvalidDataException(); return b[i] << 8 | b[i + 1]; };
            int at = 12, qs = u16(4), rs = u16(6) + u16(8) + u16(10);
            for (int i = 0; i < qs; i++) { Name(b, len, ref at); at += 4; }
            string back = string.Join("\u0001", ip.Split('.').Reverse());
            for (int i = 0; i < rs && at < len; i++)
            {
                string owner = Name(b, len, ref at); int type = u16(at), size = u16(at + 8); at += 10; int end = at + size; if (end > len) return;
                var o = owner.Split('\u0001');
                if (type == 12)
                {
                    int p = at; var t = Name(b, len, ref p).Split('\u0001');
                    if (owner.StartsWith(back + "\u0001")) Host(c, t[0]);
                    else if (t.Length > 2 && t[1].StartsWith("_")) Instance(c, t[0], t[1]);
                }
                else if (type == 33) { int p = at + 6; Host(c, Name(b, len, ref p).Split('\u0001')[0]); if (o.Length > 2) Instance(c, o[0], o[1]); }
                else if (type == 1 && size == 4 && new IPAddress(b.Skip(at).Take(4).ToArray()).ToString() == ip) Host(c, o[0]);
                else if (type == 16)
                {
                    string service = o.Length > 1 ? o[1] : "";
                    for (int p = at; p < end;)
                    {
                        int n = b[p++]; if (p + n > end) break; string kv = Encoding.UTF8.GetString(b, p, n); p += n;
                        int eq = kv.IndexOf('='); if (eq < 1) continue; string k = kv.Substring(0, eq).ToLowerInvariant(), v = kv.Substring(eq + 1);
                        if (v.Length < 2) continue;
                        if (k == "fn" && service == "_googlecast" || k == "n" && service == "_amzn-wplay") c.Name = Guess.Clean(v);     // the name the owner gave it
                        else if (k == "md" && service != "_raop" || k == "model" || k == "am" || k == "ty" || k == "rpmd") Set(ref c.Model, Guess.Model(v));
                        else if (k == "manufacturer" || k == "usb_mfg") Set(ref c.Maker, v);
                    }
                }
                at = end;
            }
        }
        static void Host(Clue c, string n) { if (!Guess.Empty(n) && !n.StartsWith("_")) Set(ref c.Name, n); }
        static void Instance(Clue c, string n, string service)
        {
            if (service == "_raop") n = n.Substring(n.IndexOf('@') + 1);
            if (service == "_workstation") n = Regex.Replace(n, @"\s*\[.*\]$", "");
            if (service == "_googlecast" || service == "_amzn-wplay" || service == "_spotify-connect" || service == "_apple-mobdev2" || Guess.Empty(n)) return;   // often an id, not a name
            Set(ref c.Name, n);
        }

        // ------------------------------------------------------------ SSDP: TVs, consoles, media boxes

        static void Ssdp(string selfIp, Dictionary<string, Clue> got)
        {
            var where = new Dictionary<string, string>();
            using (var s = Udp(selfIp))
            {
                var ask = Encoding.ASCII.GetBytes("M-SEARCH * HTTP/1.1\r\nHOST: 239.255.255.250:1900\r\nMAN: \"ssdp:discover\"\r\nMX: 2\r\nST: ssdp:all\r\n\r\n");
                Send(s, ask, "239.255.255.250", 1900); Send(s, ask, "239.255.255.250", 1900);
                Listen(s, got, 3000, (b, n, c, ip) =>
                {
                    var m = Regex.Match(Encoding.UTF8.GetString(b, 0, n), @"^LOCATION:\s*(\S+)", RegexOptions.IgnoreCase | RegexOptions.Multiline); Uri u;
                    // Only its own page: an answer can't send the app to another address.
                    if (m.Success && !where.ContainsKey(ip) && Uri.TryCreate(m.Groups[1].Value, UriKind.Absolute, out u) && u.Scheme == "http" && u.Host == ip) where[ip] = u.AbsoluteUri;
                });
            }
            Task.WaitAll(where.Select(kv => Task.Run(() =>
            {
                try
                {
                    var q = (HttpWebRequest)WebRequest.Create(kv.Value); q.Proxy = null; q.Timeout = q.ReadWriteTimeout = 2500; q.AllowAutoRedirect = false;
                    using (var r = q.GetResponse()) using (var st = r.GetResponseStream())
                    {
                        var buf = new byte[65536]; int n = 0, k; while (n < buf.Length && (k = st.Read(buf, n, buf.Length - n)) > 0) n += k;
                        Describe(Encoding.UTF8.GetString(buf, 0, n), got[kv.Key]);
                    }
                }
                catch (Exception) { }
            })).ToArray(), 6000);
        }
        public static void Describe(string xml, Clue c)
        {
            Func<string, string> tag = t => { var m = Regex.Match(xml, "<" + t + @">\s*([^<]{1,200}?)\s*</" + t + ">", RegexOptions.IgnoreCase); return m.Success ? WebUtility.HtmlDecode(m.Groups[1].Value) : ""; };
            lock (c) { string n = tag("friendlyName"); if (!Guess.Empty(n)) Set(ref c.Name, n); Set(ref c.Model, tag("modelName")); Set(ref c.Maker, tag("manufacturer")); }
        }

        // ------------------------------------------------------------ NetBIOS: Windows PCs

        static void NetBios(string selfIp, Dictionary<string, Clue> got)
        {
            using (var s = Udp(selfIp))
            {
                var q = new byte[50]; q[1] = 1; q[5] = 1; q[12] = 32; q[13] = (byte)'C'; q[14] = (byte)'K'; for (int i = 15; i < 45; i++) q[i] = (byte)'A'; q[47] = 0x21; q[49] = 1;
                foreach (string ip in got.Keys) Send(s, q, ip, 137);
                Listen(s, got, 2500, (b, n, c, ip) =>
                {
                    for (int i = 0, at = 57; n > 57 && i < b[56] && at + 18 <= n; i++, at += 18)
                        if (b[at + 15] == 0 && (b[at + 16] & 0x80) == 0) { Host(c, Encoding.ASCII.GetString(b, at, 15).Trim()); Set(ref c.System, "Windows"); return; }
                });
            }
        }
    }
}
