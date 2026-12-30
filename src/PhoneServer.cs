using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;

namespace RouterWatch
{
    /// What the phone page needs from the app. Every call may come from any thread.
    interface IPhoneHost
    {
        object PhoneState(bool pc);
        object PcAction(string action, Func<string, string> arg);
        string PhoneAction(string action, string mac, string name);
        HuaweiRouter RouterForPhone();
    }

    /// Serves the phone page (PagePort) and the router's own site, already signed in (RouterPort).
    /// This PC's own window comes in with a one-time ticket. Phones can only reach it when phone access is on, and need the PIN.
    class PhoneServer
    {
        public const int PagePort = 8765, RouterPort = 8766;
        readonly IPhoneHost host;
        public string Pin = "", LanAddress = ""; string pass = "\n";       // never matches a cookie until a PIN is set
        readonly string pcPass = RandomHex(32);
        readonly List<TcpListener> own = new List<TcpListener>(), lan = new List<TcpListener>();
        readonly Dictionary<string, int> wrong = new Dictionary<string, int>();
        readonly Dictionary<string, DateTime> locked = new Dictionary<string, DateTime>();
        readonly Dictionary<string, DateTime> tickets = new Dictionary<string, DateTime>();     // "pc" or "ph" + random, so a phone's ticket never opens the PC's controls
        readonly object gate = new object();
        bool lanOn;

        public PhoneServer(IPhoneHost host) { this.host = host; }

        /// The cookie proves the PIN was entered. A new PIN signs every phone out.
        public void SetPin(string pin, string key)
        {
            Pin = pin;
            using (var h = new HMACSHA256(Encoding.UTF8.GetBytes(key))) pass = Hex(h.ComputeHash(Encoding.UTF8.GetBytes("phone:" + pin)));
        }

        public static string Hex(byte[] b) { return BitConverter.ToString(b).Replace("-", "").ToLowerInvariant(); }
        public static string RandomHex(int bytes) { var b = new byte[bytes]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b); return Hex(b); }
        public static string NewPin()
        {
            var b = new byte[4]; using (var r = RandomNumberGenerator.Create()) r.GetBytes(b);
            return (BitConverter.ToUInt32(b, 0) % 1000000).ToString("D6");
        }

        public bool Start() { return Listen(own, IPAddress.Loopback); }
        public void Stop() { Close(own); Close(lan); }
        static void Close(List<TcpListener> list) { foreach (var l in list) l.Stop(); list.Clear(); }

        /// Phone access: also answers on this PC's home address, and nowhere else.
        public bool Lan(bool on)
        {
            Close(lan); LanAddress = ""; lanOn = on;
            if (!on) return true;
            string ip = Address(); IPAddress a;
            if (ip.Length == 0 || !IPAddress.TryParse(ip, out a) || !Listen(lan, a)) return false;
            LanAddress = ip + ":" + PagePort; return true;
        }
        public void CheckAddress() { if (lanOn && LanAddress != Address() + ":" + PagePort) Lan(true); }

        [System.Runtime.InteropServices.DllImport("kernel32.dll")] static extern bool SetHandleInformation(IntPtr h, int mask, int flags);
        /// Programs this app starts (the browser, an update) must not get hold of its ports.
        static void Private(Socket s) { if (Environment.OSVersion.Platform == PlatformID.Win32NT) SetHandleInformation(s.Handle, 1, 0); }
        string lastTrouble = "";

        bool Listen(List<TcpListener> list, IPAddress at)
        {
            try
            {
                foreach (int port in new[] { PagePort, RouterPort })
                {
                    var l = new TcpListener(at, port); list.Add(l); l.Start(); Private(l.Server); int p = port;
                    new Thread(() => Accept(l, p)) { IsBackground = true }.Start();
                }
                return true;
            }
            catch (SocketException ex) { if (ex.Message != lastTrouble) Store.Log("Page: " + (lastTrouble = ex.Message)); Close(list); return false; }
        }

        void Accept(TcpListener l, int port)
        {
            while (true)
            {
                TcpClient c;
                try { c = l.AcceptTcpClient(); } catch (Exception) { return; }
                ThreadPool.QueueUserWorkItem(_ =>
                {
                    try { using (c) { c.ReceiveTimeout = c.SendTimeout = 15000; Handle(c, port); } }
                    catch (IOException) { }
                    catch (SocketException) { }
                    catch (Exception ex) { Store.Log("Page: " + ex); }
                });
            }
        }

        public string NewTicket(bool pc = true)
        {
            string t = (pc ? "pc" : "ph") + RandomHex(16);
            lock (gate) { foreach (var old in tickets.Where(x => x.Value < DateTime.UtcNow).Select(x => x.Key).ToList()) tickets.Remove(old); tickets[t] = DateTime.UtcNow.AddMinutes(1); }
            return t;
        }
        bool UseTicket(Request r)
        {
            DateTime until; string t = r.Query.StartsWith("t=") ? r.Query.Substring(2) : "";
            lock (gate) { bool ok = tickets.TryGetValue(t, out until) && until > DateTime.UtcNow; tickets.Remove(t); return ok; }
        }

        // ------------------------------------------------------------ small HTTP

        class Request
        {
            public string Method, Target, Path, Query = "", Ip; public bool Own; public byte[] Body = new byte[0];
            public Dictionary<string, string> Head = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            public string H(string k) { string v; return Head.TryGetValue(k, out v) ? v : ""; }
        }

        static Request Read(Stream s, int maxBody)
        {
            var buf = new List<byte>(1024); int b, end = 0;
            while (end < 4)
            {
                if ((b = s.ReadByte()) < 0 || buf.Count > 32768) return null;
                buf.Add((byte)b);
                end = b == (end % 2 == 0 ? '\r' : '\n') ? end + 1 : b == '\r' ? 1 : 0;
            }
            string[] lines = Encoding.GetEncoding("ISO-8859-1").GetString(buf.ToArray()).Split(new[] { "\r\n" }, StringSplitOptions.RemoveEmptyEntries);
            string[] first = lines[0].Split(' ');
            if (first.Length < 3 || !first[1].StartsWith("/")) return null;
            var r = new Request { Method = first[0], Target = first[1] };
            int q = r.Target.IndexOf('?'); r.Path = q < 0 ? r.Target : r.Target.Substring(0, q); if (q >= 0) r.Query = r.Target.Substring(q + 1);
            foreach (string line in lines.Skip(1)) { int i = line.IndexOf(':'); if (i > 0) r.Head[line.Substring(0, i).Trim()] = line.Substring(i + 1).Trim(); }
            int len; if (int.TryParse(r.H("Content-Length"), out len) && len > 0)
            {
                if (len > maxBody) return null;
                r.Body = new byte[len]; int at = 0, n;
                while (at < len && (n = s.Read(r.Body, at, len - at)) > 0) at += n;
                if (at < len) return null;
            }
            return r;
        }

        const string Loose = "loose";      // router pages: some scripts there carry the wrong type, and strict browsers would refuse them
        static void Write(Stream s, int code, string type, byte[] body, params string[] extra)
        {
            var sb = new StringBuilder("HTTP/1.1 " + code + " " + (code == 200 ? "OK" : code == 302 ? "Found" : "Status") + "\r\n");
            if (type != null) sb.Append("Content-Type: " + type + "\r\n");
            sb.Append("Content-Length: " + body.Length + "\r\nConnection: close\r\n");
            if (!extra.Contains(Loose)) sb.Append("X-Content-Type-Options: nosniff\r\n");
            foreach (string e in extra.Where(x => x != Loose)) sb.Append(e.Replace("\r", "").Replace("\n", "") + "\r\n");
            byte[] head = Encoding.ASCII.GetBytes(sb + "\r\n");
            s.Write(head, 0, head.Length); s.Write(body, 0, body.Length); s.Flush();
        }
        static void Json(Stream s, int code, object o, params string[] extra)
        {
            Write(s, code, "application/json; charset=utf-8", Encoding.UTF8.GetBytes(new JavaScriptSerializer().Serialize(o)), extra.Concat(new[] { "Cache-Control: no-store" }).ToArray());
        }
        static Dictionary<string, object> Msg(string error) { return new Dictionary<string, object> { { "error", error } }; }

        // ------------------------------------------------------------ who may come in

        /// Only addresses this PC really has, so another website can't point its own name here.
        static bool HostAllowed(string h)
        {
            string name = h.Split(':')[0].ToLowerInvariant(), pc = Environment.MachineName.ToLowerInvariant();
            return HuaweiRouter.IsPrivateAddress(name) || name == pc || name == pc + ".local" || name == "localhost";
        }
        static bool Same(string a, string b)
        {
            if (a.Length != b.Length) return false;
            int d = 0; for (int i = 0; i < a.Length; i++) d |= a[i] ^ b[i]; return d == 0;
        }
        static bool Has(Request r, string value) { return r.H("Cookie").Split(';').Select(c => c.Trim()).Any(c => c.StartsWith("rw=") && Same(c.Substring(3), value)); }
        bool IsPc(Request r) { return r.Own && Has(r, pcPass); }
        bool SignedIn(Request r) { return IsPc(r) || Has(r, pass); }
        string PassCookie(bool pc) { return "Set-Cookie: rw=" + (pc ? pcPass : pass) + "; Path=/; Max-Age=31536000; HttpOnly; SameSite=Strict"; }

        string CheckPin(string ip, string tried)
        {
            lock (gate)
            {
                DateTime until;
                if (locked.TryGetValue(ip, out until) && DateTime.UtcNow < until) return "Too many tries. Wait 5 minutes, then try again.";
                if (Pin.Length == 6 && Same(tried, Pin)) { wrong.Remove(ip); return null; }
                int n; wrong.TryGetValue(ip, out n); wrong[ip] = ++n;
                if (n >= 5) { wrong.Remove(ip); locked[ip] = DateTime.UtcNow.AddMinutes(5); }
                return "That PIN doesn't match. Check it in Router Watch on the PC, under Use on phone.";
            }
        }

        // ------------------------------------------------------------ pages

        void Handle(TcpClient c, int port)
        {
            string ip = ((IPEndPoint)c.Client.RemoteEndPoint).Address.ToString();
            if (!HuaweiRouter.IsPrivateAddress(ip)) return;
            using (var s = c.GetStream())
            {
                Request r = Read(s, port == RouterPort ? 32 << 20 : 65536);
                if (r == null || !HostAllowed(r.H("Host"))) return;
                r.Ip = ip; r.Own = ip == "127.0.0.1" && ((IPEndPoint)c.Client.LocalEndPoint).Address.Equals(IPAddress.Loopback);
                if (port == RouterPort) RouterSite(s, r); else Page(s, r);
            }
        }

        static byte[] Asset(string name)
        {
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream(name))
            using (var m = new MemoryStream()) { s.CopyTo(m); return m.ToArray(); }
        }

        void Page(Stream s, Request r)
        {
            if (r.Method == "GET")
            {
                switch (r.Path)
                {
                    case "/":
                        Write(s, 200, "text/html; charset=utf-8", Asset("ui.html"), "Cache-Control: no-cache", "X-Frame-Options: DENY",
                            "Content-Security-Policy: default-src 'self'; style-src 'unsafe-inline'; script-src 'unsafe-inline'; img-src 'self' data:"); return;
                    case "/icon.png": case "/apple-touch-icon.png": Write(s, 200, "image/png", Asset("icon.png"), "Cache-Control: max-age=86400"); return;
                    case "/manifest.json":
                        Json(s, 200, new Dictionary<string, object> { { "name", "Router Watch" }, { "short_name", "Router Watch" }, { "start_url", "/" }, { "display", "standalone" },
                            { "icons", new[] { new Dictionary<string, object> { { "src", "/icon.png" }, { "sizes", "256x256" }, { "type", "image/png" } } } } }); return;
                    case "/pc":
                        if (r.Own && r.Query.StartsWith("t=pc") && UseTicket(r)) Write(s, 302, null, new byte[0], "Location: /", PassCookie(true), "Cache-Control: no-store");
                        else Notice(s, 403, "Open Router Watch from its icon near the clock.");
                        return;
                    case "/api/state":
                        if (SignedIn(r)) Json(s, 200, host.PhoneState(IsPc(r))); else Json(s, 401, Msg("PIN needed")); return;
                }
                Write(s, 404, "text/plain", Encoding.UTF8.GetBytes("Not found")); return;
            }
            // Other websites can't add this header, so they can't press buttons here on the phone's behalf.
            if (r.Method != "POST" || r.H("X-Router-Watch") != "1") { Json(s, 403, Msg("Not allowed")); return; }
            Dictionary<string, object> a;
            try { a = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(Encoding.UTF8.GetString(r.Body)) ?? new Dictionary<string, object>(); }
            catch (Exception) { Json(s, 400, Msg("Try again.")); return; }
            Func<string, string> arg = k => { object v; return a.TryGetValue(k, out v) && v != null ? v.ToString().Trim() : ""; };
            if (r.Path == "/api/pin")
            {
                string bad = CheckPin(r.Ip, arg("pin"));
                if (bad == null) Json(s, 200, new { ok = true }, "Set-Cookie: rw=" + pass + "; Path=/; Max-Age=31536000; HttpOnly; SameSite=Strict"); else Json(s, 403, Msg(bad));
                return;
            }
            if (!SignedIn(r)) { Json(s, 401, Msg("PIN needed")); return; }
            if (r.Path == "/api/ticket") { Json(s, 200, new { port = RouterPort, ticket = NewTicket(IsPc(r)) }); return; }
            if (r.Path == "/api/pc") { if (IsPc(r)) Json(s, 200, host.PcAction(arg("action"), arg)); else Json(s, 403, Msg("This can only be changed on the PC.")); return; }
            if (r.Path == "/api/do")
            {
                string problem = host.PhoneAction(arg("action"), arg("mac"), arg("name"));
                if (problem == null) Json(s, 200, new { ok = true }); else Json(s, 409, Msg(problem));
                return;
            }
            Json(s, 404, Msg("Not found"));
        }

        void Notice(Stream s, int code, string text)
        {
            Write(s, code, "text/html; charset=utf-8", Encoding.UTF8.GetBytes("<!doctype html><meta name=viewport content='width=device-width'><title>Router settings</title>" +
                "<body style='font:16px/1.5 -apple-system,Segoe UI,Roboto,sans-serif;padding:24px;max-width:60ch'><p>" + WebUtility.HtmlEncode(text) + "</p>"), "Cache-Control: no-store");
        }

        /// The router's own website, passed through as it is. Whatever is changed there is the person's own tap.
        void RouterSite(Stream s, Request r)
        {
            if (r.Path == "/router-watch-open")
            {
                if (UseTicket(r)) Write(s, 302, null, new byte[0], "Location: /index.asp", PassCookie(r.Own && r.Query.StartsWith("t=pc")), "Cache-Control: no-store");
                else Notice(s, 403, "This link has expired. Go back to Router Watch and press Open router again.");
                return;
            }
            if (!SignedIn(r)) { Notice(s, 401, "Open Router Watch on this phone first, then press Open router."); return; }
            string origin = r.H("Origin");
            if (r.Method != "GET" && origin.Length > 0 && origin != "null" && origin != "http://" + r.H("Host")) { Notice(s, 403, "Not allowed."); return; }
            var router = host.RouterForPhone();
            if (router == null) { Notice(s, 503, "Connect the router in Router Watch on the PC first."); return; }
            try
            {
                var a = router.PassThrough(r.Method, r.Target, r.H("Host"), r.H("Referer"), r.H("Content-Type"), r.H("X-Requested-With"), r.Body);
                var extra = new List<string> { Loose };
                if (r.Path == "/index.asp") extra.Add("Set-Cookie: Cookie=" + router.PlainCookie + "; Path=/; SameSite=Strict");
                if (a.Location.Length > 0) extra.Add("Location: " + a.Location);
                if (a.CacheControl.Length > 0) extra.Add("Cache-Control: " + a.CacheControl);
                Write(s, a.Status, a.ContentType.Length > 0 ? a.ContentType : TypeOf(r.Path), a.Body, extra.ToArray());
            }
            catch (RouterException ex) { Notice(s, 502, ex.Message); }
            catch (WebException) { Notice(s, 502, "The router didn't answer. Wait a moment, then reload this page."); }
        }

        /// Some router pages arrive without a type; browsers would then show them as plain text.
        static string TypeOf(string path)
        {
            switch (Path.GetExtension(path).ToLowerInvariant())
            {
                case ".js": return "application/javascript"; case ".css": return "text/css"; case ".png": return "image/png"; case ".gif": return "image/gif";
                case ".jpg": case ".jpeg": return "image/jpeg"; case ".svg": return "image/svg+xml"; case ".ico": return "image/x-icon"; case ".json": return "application/json";
                default: return "text/html; charset=utf-8";
            }
        }

        /// This PC's address on the home network.
        public static string Address()
        {
#if TEST
            string test = Environment.GetEnvironmentVariable("ROUTERWATCH_TEST_ADDRESS"); if (!string.IsNullOrEmpty(test)) return test;
#endif
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces().Where(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType != NetworkInterfaceType.Loopback))
                try
                {
                    var p = n.GetIPProperties();
                    if (!p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && HuaweiRouter.IsPrivateAddress(g.Address.ToString()))) continue;
                    var ip = p.UnicastAddresses.Select(x => x.Address).FirstOrDefault(x => x.AddressFamily == AddressFamily.InterNetwork);
                    if (ip != null) return ip.ToString();
                }
                catch (NetworkInformationException) { }
            return "";
        }
    }
}
