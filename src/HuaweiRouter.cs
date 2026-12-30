using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;

namespace RouterWatch
{
    /// Parses the JavaScript snippets the Huawei web UI returns instead of JSON,
    /// e.g.  new USERDevice("...","192\x2e168...", ...)
    static class HuaweiJs
    {
        public static string Unescape(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var bytes = new List<byte>();
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c == '\\' && i + 1 < s.Length)
                {
                    char e = s[++i];
                    int v;
                    if (e == 'x' && i + 2 < s.Length &&
                        int.TryParse(s.Substring(i + 1, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v))
                    {
                        bytes.Add((byte)v); i += 2; continue;
                    }
                    if (e == 'n') c = '\n'; else if (e == 't') c = '\t'; else if (e == 'r') c = '\r'; else c = e;
                }
                bytes.AddRange(Encoding.UTF8.GetBytes(c.ToString()));
            }
            return Encoding.UTF8.GetString(bytes.ToArray());
        }

        static string[] Params(string name, string text)
        {
            var m = Regex.Match(text, @"function\s+" + Regex.Escape(name) + @"\s*\(([^)]*)\)");
            if (!m.Success) return null;
            return m.Groups[1].Value.Split(',').Select(p => p.Trim()).Where(p => p.Length > 0).ToArray();
        }

        static List<List<string>> Instances(string name, string text)
        {
            var result = new List<List<string>>();
            string marker = "new " + name + "(";
            int at = 0;
            while ((at = text.IndexOf(marker, at, StringComparison.Ordinal)) >= 0)
            {
                int i = at + marker.Length;
                var args = new List<string>();
                bool closed = false;
                while (i < text.Length)
                {
                    while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                    if (i >= text.Length) break;
                    char c = text[i];
                    if (c == ')') { closed = true; i++; break; }
                    if (c == '"' || c == '\'')
                    {
                        int j = i + 1;
                        while (j < text.Length && text[j] != c) j += text[j] == '\\' ? 2 : 1;
                        j = Math.Min(j, text.Length);
                        args.Add(Unescape(text.Substring(i + 1, j - i - 1)));
                        i = j + 1;
                    }
                    else
                    {
                        int j = i;
                        while (j < text.Length && text[j] != ',' && text[j] != ')') j++;
                        args.Add(text.Substring(i, j - i).Trim());
                        i = j;
                    }
                    while (i < text.Length && char.IsWhiteSpace(text[i])) i++;
                    if (i < text.Length && text[i] == ',') i++;
                }
                if (closed) result.Add(args);
                at = Math.Min(Math.Max(i, at + 1), text.Length);
            }
            return result;
        }

        public static List<Dictionary<string, string>> Records(string name, string text, string[] fallback)
        {
            string[] ps = Params(name, text) ?? fallback;
            var list = new List<Dictionary<string, string>>();
            foreach (var args in Instances(name, text))
            {
                var d = new Dictionary<string, string>();
                for (int i = 0; i < args.Count && i < ps.Length; i++) d[ps[i]] = args[i];
                list.Add(d);
            }
            return list;
        }

        public static string Var(string name, string text)
        {
            var m = Regex.Match(text, @"var\s+" + Regex.Escape(name) + @"\s*=\s*(['""])((?:\\.|(?!\1).)*)\1");
            return m.Success ? Unescape(m.Groups[2].Value) : "";
        }

        public static string Get(this Dictionary<string, string> d, string key)
        {
            string v;
            return d.TryGetValue(key, out v) ? v : "";
        }
    }

    enum RouterError { Unreachable, WrongPassword, Busy, NotSupported, PageUnavailable }

    class RouterException : Exception
    {
        public readonly RouterError Kind;
        public RouterException(RouterError kind, string message) : base(message) { Kind = kind; }
    }

    class RouterDevice
    {
        public string Mac = "", Ip = "", Name = "", Port = "", System = "";
        public bool Online;
    }

    class RouterStatus
    {
        public string Model = "", Firmware = "";
        public bool WanKnown, WanConnected;
        public string WanIp = "";
        public long WanUptime;
        public double? RxPower;
        public string WifiNames = "";
        public bool? Wifi24, Wifi5;
        public int? Cpu, Memory;
        public List<RouterDevice> Devices;
    }

    /// Reads status from a Huawei OptiXstar fibre router (HG8145X6-10 family).
    ///
    /// READ-ONLY BY DESIGN: every request goes through Send(), which refuses any address
    /// that is not in the list below. The list holds sign-in, sign-out, status pages and the
    /// restart command. There is no address in it that can change a router setting.
    class HuaweiRouter
    {
        const string PToken = "/asp/GetRandCount.asp";
        const string PLogin = "/login.cgi";
        const string PLogout = "/logout.cgi?RequestFile=html/logout.html";
        const string PIndex = "/index.asp";
        const string PPageToken = "/html/ssmp/common/GetRandToken.asp";
        const string PDevices = "/html/bbsp/common/GetLanUserDevInfo.asp";
        const string PDhcp = "/html/bbsp/common/GetLanUserDhcpInfo.asp";
        const string PWan = "/html/bbsp/common/getwanlist.asp";
        const string PPppStats = "/html/bbsp/common/get_wan_list_pppwanstat.asp";
        const string PIpStats = "/html/bbsp/common/get_wan_list_ipwanstat.asp";
        const string POptic = "/html/amp/opticinfo/opticinfo.asp";
        const string PDiagnose = "/html/amp/common/getSmartDiagnoseResult.asp";
        const string PWifi = "/html/amp/common/wlan_list.asp";
        const string PInfo = "/html/ssmp/deviceinfo/deviceinfo.asp";
        const string PRestart = "/CustomApp/set.cgi?x=InternetGatewayDevice.X_HW_DEBUG.SMP.DM.ResetBoard&RequestFile=../CustomApp/mainpage.asp";

        static readonly HashSet<string> Allowed = new HashSet<string>
        {
            PToken, PLogin, PLogout, PIndex, PPageToken, PDevices, PDhcp, PWan, PPppStats, PIpStats,
            POptic, PDiagnose, PWifi, PInfo, PRestart
        };

        readonly object gate = new object();
        readonly string host, user, password;
        /// Every cookie the router has set, sent back like a browser does. Newer firmware keeps the session in
        /// "CookieHttp" (hidden from scripts) next to the older "Cookie", and refuses every page if one is missing.
        readonly Dictionary<string, string> jar = new Dictionary<string, string>();
        string cookie;             // the jar as one header line; null means signed out

        void Keep(string set)
        {
            foreach (string one in Regex.Split(set, @",\s*(?=[^;,=\s]+=)"))
            {
                var m = Regex.Match(one, @"^\s*([^=;\s]+)=([^;]*)"); if (!m.Success) continue;
                string v = m.Groups[2].Value.Trim();
                if (v.Length == 0 || Regex.IsMatch(one, @";\s*max-age=0\b", RegexOptions.IgnoreCase)) jar.Remove(m.Groups[1].Value); else jar[m.Groups[1].Value] = v;
            }
            cookie = string.Join("; ", jar.Select(x => x.Key + "=" + x.Value));
        }
        void FreshCookies() { jar.Clear(); Keep("Cookie=body:Language:english:id=-1"); }     // what the sign-in page itself sets

        bool signedIn;
        bool passwordRejected;
        DateTime sessionProof = DateTime.MinValue;
        readonly Dictionary<string, DateTime> missing = new Dictionary<string, DateTime>();

        public string Model = "";

        public HuaweiRouter(string host, string user, string password)
        {
            if (!IsPrivateAddress(host))
                throw new ArgumentException("The router address must be a home network address such as 192.168.100.1.");
            this.host = host.Trim(); this.user = user; this.password = password;
        }

        /// The password is only ever sent to an address inside the home network.
        public static bool IsPrivateAddress(string h)
        {
            string ipPart = (h ?? "").Trim().Split(':')[0];
            IPAddress ip;
            if (ipPart.Split('.').Length != 4 || !IPAddress.TryParse(ipPart, out ip)) return false;
            var b = ip.GetAddressBytes();
            return b[0] == 10 || b[0] == 127 || (b[0] == 192 && b[1] == 168) || (b[0] == 172 && b[1] >= 16 && b[1] <= 31);
        }

        // ------------------------------------------------------------ requests

        string Send(string method, string path, Dictionary<string, string> form, bool ajax, out int status)
        {
            if (!Allowed.Contains(path)) throw new InvalidOperationException("Blocked: this app only reads from the router.");
            var req = (HttpWebRequest)WebRequest.Create("http://" + host + path);
            req.Method = method;
            req.Proxy = null;
            req.KeepAlive = true;                      // the sign-in token belongs to one connection
            req.ServicePoint.ConnectionLimit = 1;
            req.ServicePoint.Expect100Continue = false;
            req.Timeout = 8000; req.ReadWriteTimeout = 8000;
            req.AllowAutoRedirect = false;
            req.Referer = "http://" + host + "/";
            req.Headers["Origin"] = "http://" + host;
            req.Headers["Cookie"] = cookie ?? "Cookie=body:Language:english:id=-1";
            LikeBrowser(req);
            if (ajax) req.Headers["X-Requested-With"] = "XMLHttpRequest";
            if (method == "POST")
            {
                string body = form == null ? "" : string.Join("&", form.Select(
                    kv => Uri.EscapeDataString(kv.Key) + "=" + Uri.EscapeDataString(kv.Value)));
                byte[] data = Encoding.UTF8.GetBytes(body);
                req.ContentType = "application/x-www-form-urlencoded; charset=UTF-8";
                req.ContentLength = data.Length;
                using (var s = req.GetRequestStream()) s.Write(data, 0, data.Length);
            }
            HttpWebResponse resp;
            try { resp = (HttpWebResponse)req.GetResponse(); }
            catch (WebException ex)
            {
                resp = ex.Response as HttpWebResponse;
                if (resp == null) throw;
            }
            using (resp)
            {
                status = (int)resp.StatusCode;
                string set = resp.Headers["Set-Cookie"];
                if (!string.IsNullOrEmpty(set))
                {
                    Keep(set);
                }
                using (var r = new StreamReader(resp.GetResponseStream(), Encoding.UTF8))
                {
                    string text = r.ReadToEnd().Trim('\uFEFF', ' ', '\r', '\n', '\t');
                    Trace(method + " " + path.Split('?')[0] + ": " + status + ", " + text.Length + " letters, " + Kind(text) + (string.IsNullOrEmpty(set) ? "" : ", cookies kept: " + string.Join(" ", jar.Keys) + (set.Contains("sid=") ? " (session)" : "")));
                    return text;
                }
            }
        }

        static readonly Encoding Latin = Encoding.GetEncoding(28591);     // every byte survives the round trip
        public const string Agent = "Mozilla/5.0 (Windows NT 10.0; Win64; x64) AppleWebKit/537.36 (KHTML, like Gecko) Chrome/140.0 Safari/537.36";
        static void LikeBrowser(HttpWebRequest req)
        {
            req.UserAgent = Agent;
            req.Accept = "*/*"; req.Headers["Accept-Language"] = "en-US,en;q=0.9";
        }

        /// One line per step for the log: address, code, size and kind of answer. Never a password, token, cookie or page text.
        public Action<string> Trace = delegate { };
        static string Kind(string t) { return t.Length == 0 ? "empty" : LooksLikeLogin(t) ? "sign-in page" : t.Contains("<") ? "page" : t.StartsWith("var ") || t.StartsWith("function") ? "data" : "short text"; }

        static bool LooksLikeLogin(string t)
        {
            string l = t.ToLowerInvariant();
            return l.Contains("login.cgi") || l.Contains("login.html") || l.Contains("txt_username") || l.Contains("loginform");
        }

        /// For the main page: it may link to the sign-in page while signed in, so only the form itself counts.
        static bool HasForm(string t) { return t.IndexOf("txt_username", StringComparison.OrdinalIgnoreCase) >= 0; }

        void SignIn()
        {
            if (signedIn) return;
            // Huawei routers lock sign-in after a few wrong tries, so a rejected password is never sent twice.
            if (passwordRejected) throw new RouterException(RouterError.WrongPassword, "The router did not accept that username or password.");
            int st;
            FreshCookies();
            string token = Send("POST", PToken, null, true, out st);
            if (st == 404) throw new RouterException(RouterError.NotSupported, "This router uses a sign-in page the app does not know.");
            if (st != 200 || token.Length == 0 || token.Contains("<"))
                throw new RouterException(RouterError.Busy, "The router wouldn't start a sign-in (code " + st + "). Wait a minute, then try again.");
            string reply = Send("POST", PLogin, new Dictionary<string, string>
            {
                { "UserName", user },
                { "PassWord", Convert.ToBase64String(Encoding.UTF8.GetBytes(password)) },
                { "Language", "english" },
                { "x.X_HW_Token", token }
            }, false, out st);
            if (LooksLikeLogin(reply) || !reply.Contains("index.asp"))
            {
                passwordRejected = true;
                throw new RouterException(RouterError.WrongPassword,
                    "The router did not accept the sign-in. Check the username and password. If you have tried a few times, wait 5 minutes first because the router locks itself.");
            }
            signedIn = true;
            sessionProof = DateTime.UtcNow;
            string index = Send("GET", PIndex, null, false, out st);
            if (st == 200 && !HasForm(index)) { string m = HuaweiJs.Var("ProductName", index); if (m.Length > 0) Model = m; }
        }

        /// Reads one status page, signing in again once if the session has run out.
        string Read(string method, string path, bool withToken)
        {
            DateTime until;
            if (missing.TryGetValue(path, out until) && DateTime.UtcNow < until)
                throw new RouterException(RouterError.PageUnavailable, path);
            for (int attempt = 0; ; attempt++)
            {
                SignIn();
                int st;
                Dictionary<string, string> form = null;
                if (withToken) form = new Dictionary<string, string> { { "x.X_HW_Token", PageToken() } };
                string text = Send(method, path, form, true, out st);
                if (st == 200 && !LooksLikeLogin(text)) { sessionProof = DateTime.UtcNow; return text; }
                // A page refused inside a session that just worked is missing on this firmware, not an expired session.
                bool sessionFresh = (DateTime.UtcNow - sessionProof).TotalSeconds < 10;
                if (attempt > 0 || sessionFresh)
                {
                    missing[path] = DateTime.UtcNow.AddMinutes(2);
                    throw new RouterException(RouterError.PageUnavailable, path);
                }
                signedIn = false;
            }
        }

        /// Some pages want a one-time code. Most firmware hands it out at PPageToken; some only print it in the main page.
        /// If neither gives one, that page is skipped: the session itself may be perfectly fine.
        string PageToken()
        {
            for (int attempt = 0; ; attempt++)
            {
                SignIn();
                int st;
                string t = Send("POST", PPageToken, null, true, out st);
                if (st == 200 && t.Length > 0 && !t.Contains("<")) { sessionProof = DateTime.UtcNow; return t; }
                string index = Send("GET", PIndex, null, false, out st);
                bool live = st == 200 && !HasForm(index);
                if (live)
                {
                    sessionProof = DateTime.UtcNow;
                    var m = Regex.Match(index, @"<input[^>]*(?:hwonttoken|onttoken)[^>]*>", RegexOptions.IgnoreCase);
                    var v = Regex.Match(m.Value, @"value\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase);
                    if (v.Success) return v.Groups[1].Value;
                }
                if (live || attempt > 0) throw new RouterException(RouterError.PageUnavailable, PPageToken);
                signedIn = false;
            }
        }

        /// True when the router still accepts this session. Signs in again once if it has run out.
        void NeedSession()
        {
            for (int attempt = 0; attempt < 2; attempt++)
            {
                SignIn();
                int st; string index = Send("GET", PIndex, null, false, out st);
                if (st == 200 && !HasForm(index)) { sessionProof = DateTime.UtcNow; return; }
                signedIn = false;
            }
            throw new RouterException(RouterError.Busy, "The router signed the app straight out again. Close its web page in other browsers, wait a minute, then try again.");
        }

        string TryRead(string method, string path, bool withToken = false)
        {
            try { return Read(method, path, withToken); }
            catch (RouterException ex) { if (ex.Kind == RouterError.PageUnavailable) return null; throw; }
        }

        T Guard<T>(Func<T> work)
        {
            lock (gate)
            {
                try { return work(); }
                catch (WebException) { signedIn = false; throw new RouterException(RouterError.Unreachable, "Can't reach the router at " + host + "."); }
                catch (IOException) { signedIn = false; throw new RouterException(RouterError.Unreachable, "Lost the connection to the router."); }
            }
        }

        // ------------------------------------------------------------ public reads

        public RouterStatus ReadStatus() { return ReadStatus(null); }

        /// With a previous status, reads only the pages that need no form token, so a form the person
        /// is filling in on the router's own site is never disturbed. The rest is carried over.
        public RouterStatus ReadStatus(RouterStatus before)
        {
            return Guard(() =>
            {
                var s = new RouterStatus();
                string wifi = TryRead("GET", PWifi);
                var bands = new Dictionary<int, string>();
                if (wifi != null) ParseWifi(wifi, s, bands);
                string dev = TryRead("POST", PDevices);
                if (dev != null) s.Devices = ParseDevices(dev, TryRead("POST", PDhcp), bands);
                if (before != null)
                {
                    s.WanKnown = before.WanKnown; s.WanConnected = before.WanConnected; s.WanIp = before.WanIp; s.WanUptime = before.WanUptime;
                    s.RxPower = before.RxPower; s.Model = before.Model; s.Firmware = before.Firmware; s.Cpu = before.Cpu; s.Memory = before.Memory;
                    return s;
                }
                string wan = TryRead("POST", PWan, true);
                if (wan != null) ParseWan(wan, s);
                string diag = TryRead("POST", PDiagnose, true);
                double rx;
                if (diag != null && double.TryParse(HuaweiJs.Var("opticInfo", diag).Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out rx))
                    s.RxPower = rx;
                string info = TryRead("GET", PInfo);
                if (info != null) ParseInfo(info, s);
                if (s.Model.Length == 0) s.Model = Model;
                if (dev == null && wan == null && wifi == null && diag == null) NeedSession();
                if (dev == null && wan == null && wifi == null && diag == null)
                    throw new RouterException(RouterError.NotSupported, "Signed in, but this router did not share its status pages.");
                return s;
            });
        }

        /// Total bytes received and sent, or null if this router does not report them.
        public ulong[] ReadCounters()
        {
            return Guard(() =>
            {
                string t = TryRead("GET", POptic);
                if (t != null)
                {
                    var recs = HuaweiJs.Records("stStats", t, new[] { "domain", "ErrorsSent", "ErrorsReceived", "DiscardPacketsReceived", "BytesSent", "BytesReceived" });
                    var r = recs.FirstOrDefault(x => x.Get("domain").IndexOf("gpon", StringComparison.OrdinalIgnoreCase) >= 0) ?? recs.FirstOrDefault();
                    var c = r == null ? null : Pair(r.Get("BytesReceived"), r.Get("BytesSent"));
                    if (c != null) return c;
                }
                foreach (string page in new[] { PPppStats, PIpStats })
                {
                    t = TryRead("GET", page);
                    if (t == null) continue;
                    foreach (var r in HuaweiJs.Records("WaninfoStats", t, new[] { "domain", "BytesSent", "BytesReceived" }))
                    {
                        var c = Pair(r.Get("BytesReceived"), r.Get("BytesSent"));
                        if (c != null) return c;
                    }
                }
                return null;
            });
        }

        static ulong[] Pair(string rx, string tx)
        {
            ulong a, b;
            return ulong.TryParse(rx, out a) && ulong.TryParse(tx, out b) ? new[] { a, b } : null;
        }

        /// The same request as the Restart button on the router's own page. Changes no settings.
        public void Restart()
        {
            Guard<object>(() =>
            {
                string token;
                try { token = PageToken(); }
                catch (RouterException ex) { if (ex.Kind != RouterError.PageUnavailable) throw; throw new RouterException(RouterError.NotSupported, "This router doesn't allow a restart from the app. Use its own page."); }
                int st = 0;
                try { Send("POST", PRestart, new Dictionary<string, string> { { "x.X_HW_Token", token } }, false, out st); }
                catch (WebException) { st = 200; }     // the router drops the connection as it goes down
                catch (IOException) { st = 200; }
                signedIn = false;
                if (st >= 400) throw new RouterException(RouterError.NotSupported, "The router refused to restart from the app (code " + st + ").");
                return null;
            });
        }

        /// A checked, live session for the router's own web page, so it opens already signed in.
        public string SessionCookie()
        {
            return Guard(() =>
            {
                NeedSession();
                return jar.Values.FirstOrDefault(x => x.Contains("sid=")) ?? jar.Values.LastOrDefault() ?? "";
            });
        }

        public string Host { get { return host; } }

        /// A checked session as cookies, for the app's own window onto the router's website.
        public Dictionary<string, string> SessionCookies() { return Guard(() => { NeedSession(); return new Dictionary<string, string>(jar); }); }
        /// The person pressed Logout on that website: sign in again next time.
        public void SignedOutThere() { lock (gate) signedIn = false; }
        /// The harmless cookie some router scripts read (language). Never the session.
        public string PlainCookie { get { lock (gate) { string v; return jar.TryGetValue("Cookie", out v) && !v.Contains("sid=") ? v : "body:Language:english:id=1"; } } }

        public class PageReply { public int Status; public string ContentType = "", Location = "", CacheControl = ""; public byte[] Body; }
        int lane;

        /// Hands one browser request to the router with the app's session, for the router's own website on a phone.
        /// This is the only path that is not read-only, and it only repeats what the person did on that website.
        public PageReply PassThrough(string method, string target, string viaHost, string referer, string contentType, string requestedWith, byte[] body)
        {
            for (int attempt = 0; ; attempt++)
            {
                string session = cookie;
                if (!signedIn || session == null) { SessionCookie(); session = cookie; }
                var req = (HttpWebRequest)WebRequest.Create("http://" + host + target);
                req.Method = method; req.Proxy = null; req.AllowAutoRedirect = false; req.Timeout = 20000; req.ReadWriteTimeout = 20000;
                req.ServicePoint.ConnectionLimit = 1; req.ServicePoint.Expect100Continue = false;
                req.ConnectionGroupName = "page" + (System.Threading.Interlocked.Increment(ref lane) & 3);   // a few pictures at once, without crowding the router
                req.Referer = referer.StartsWith("http://" + viaHost + "/") ? "http://" + host + referer.Substring(7 + viaHost.Length) : "http://" + host + "/";
                req.Headers["Origin"] = "http://" + host; req.Headers["Cookie"] = session; LikeBrowser(req);
                if (requestedWith.Length > 0) req.Headers["X-Requested-With"] = requestedWith;
                if (contentType.Length > 0) req.ContentType = contentType;
                if (method != "GET" && method != "HEAD") { req.ContentLength = body.Length; if (body.Length > 0) using (var s = req.GetRequestStream()) s.Write(body, 0, body.Length); }
                HttpWebResponse resp;
                try { resp = (HttpWebResponse)req.GetResponse(); }
                catch (WebException ex) { resp = ex.Response as HttpWebResponse; if (resp == null) throw; }
                using (resp)
                using (var m = new MemoryStream())
                {
                    resp.GetResponseStream().CopyTo(m);
                    var r = new PageReply { Status = (int)resp.StatusCode, ContentType = resp.ContentType ?? "", CacheControl = resp.Headers["Cache-Control"] ?? "", Location = resp.Headers["Location"] ?? "", Body = m.ToArray() };
                    r.Location = Regex.Replace(r.Location, "^https?://" + Regex.Escape(host.Split(':')[0]) + @"(:\d+)?(?=/|$)", "");
                    // Full addresses inside pages would lead out of the signed-in copy and to the router's sign-in page.
                    if (r.Body.Length < 3000000 && Regex.IsMatch(r.ContentType + " " + target.Split('?')[0], @"html|javascript|css|\.(asp|js|css|html?)$", RegexOptions.IgnoreCase))
                    {
                        string raw = Latin.GetString(r.Body), full = "http://" + host;
                        if (raw.Contains(full)) r.Body = Latin.GetBytes(Regex.Replace(raw, Regex.Escape(full) + @"(?![\d.:])", "http://" + viaHost));
                    }
                    bool html = r.ContentType.Contains("html") || r.ContentType.Length == 0;
                    bool signedOut = r.Status == 403 || (html && r.Body.Length < 400000 && Encoding.UTF8.GetString(r.Body).ToLowerInvariant().Contains("txt_username"));
                    // Signs in again only for pages being opened. A form that was sent is never repeated.
                    if (signedOut && attempt == 0 && method == "GET" && (target.StartsWith("/index.asp") || target == "/"))
                    {
                        lock (gate) if (cookie == session) signedIn = false;
                        continue;
                    }
                    return r;
                }
            }
        }

        /// Signs out so the router's own web page is free to use.
        public void SignOut()
        {
            lock (gate)
            {
                if (!signedIn) return;
                try
                {
                    int st;
                    string t = Send("POST", PPageToken, null, true, out st);
                    bool code = st == 200 && !t.Contains("<");
                    Send("POST", PLogout, new Dictionary<string, string> { { "x.X_HW_Token", code ? t : "" } }, false, out st);
                }
                catch (WebException) { }
                catch (IOException) { }
                signedIn = false; jar.Clear(); cookie = null;
            }
        }

        // ------------------------------------------------------------ parsing

        static int LastNumber(string domain)
        {
            int n;
            return int.TryParse(domain.Substring(domain.LastIndexOf('.') + 1), out n) ? n : 0;
        }

        static void ParseWifi(string t, RouterStatus s, Dictionary<int, string> bands)
        {
            foreach (var r in HuaweiJs.Records("stRadio", t, new[] { "domain", "OperatingFrequencyBand", "Enable" }))
            {
                bool on = r.Get("Enable") == "1";
                if (r.Get("OperatingFrequencyBand").StartsWith("2")) s.Wifi24 = on;
                else if (r.Get("OperatingFrequencyBand").StartsWith("5")) s.Wifi5 = on;
            }
            var names = new List<string>();
            foreach (var r in HuaweiJs.Records("stWlanInfo", t, new[] { "domain", "name", "ssid", "X_HW_ServiceEnable", "enable", "X_HW_RFBand", "bindenable" }))
            {
                int n = LastNumber(r.Get("domain"));
                if (n == 0) continue;
                string band = r.Get("X_HW_RFBand").Trim();
                if (band.Length > 0) bands[n] = band.StartsWith("5") ? "5 GHz" : "2.4 GHz";
                if (r.Get("enable") == "1" && r.Get("X_HW_ServiceEnable") != "0" && r.Get("ssid").Length > 0 && !names.Contains(r.Get("ssid")))
                    names.Add(r.Get("ssid"));
            }
            s.WifiNames = string.Join(", ", names);
        }

        static void ParseWan(string t, RouterStatus s)
        {
            var ppp = new[] { "domain", "X_HW_VXLAN_Enable", "X_HW_OperateDisable", "ConnectionTrigger", "MACAddress", "Status",
                "LastConnErr", "RemoteWanInfo", "Name", "Enable", "EnableLanDhcp", "DstIPForwardingList", "ConnectionStatus", "Mode",
                "IPAddress", "Gateway", "NATEnable", "X_HW_NatType", "dnsstr", "Username", "Password", "DialMode", "ConnectionControl",
                "VlanId", "MultiVlanID", "Pri8021", "LcpEchoReqCheck", "ServiceList", "ExServiceList", "Tr069Flag", "IdleDisconnectTime",
                "MacId", "IPv4Enable", "IPv6Enable", "IPv6MultiCastVlan", "PriPolicy", "DefaultPri", "MaxMRUSize", "PPPoEACName",
                "X_HW_IdleDetectMode", "Uptime" };
            var ip = new[] { "domain", "X_HW_VXLAN_Enable", "X_HW_OperateDisable", "ConnectionTrigger", "MACAddress", "Status",
                "LastConnErr", "RemoteWanInfo", "Name", "Enable", "EnableLanDhcp", "DstIPForwardingList", "ConnectionStatus", "Mode",
                "IPMode", "IPAddress", "SubnetMask", "Gateway", "NATEnable", "X_HW_NatType", "dnsstr", "VlanId", "MultiVlanID", "Pri8021",
                "VenderClassID", "ClientID", "ServiceList", "ExServiceList", "Tr069Flag", "MacId", "IPv4Enable", "IPv6Enable",
                "IPv6MultiCastVlan", "PriPolicy", "DefaultPri", "MaxMTUSize", "DHCPLeaseTime", "NTPServer", "TimeZoneInfo", "SIPServer",
                "StaticRouteInfo", "VendorInfo", "DHCPLeaseTimeRemaining", "Uptime" };
            var all = HuaweiJs.Records("WanPPP", t, ppp).Concat(HuaweiJs.Records("WanIP", t, ip)).ToList();
            var best = all.OrderByDescending(r => r.Get("ServiceList").ToUpperInvariant().Contains("INTERNET"))
                          .ThenByDescending(r => r.Get("ConnectionStatus") == "Connected").FirstOrDefault();
            if (best == null) return;
            s.WanKnown = true;
            string state = best.Get("ConnectionStatus").Length > 0 ? best.Get("ConnectionStatus") : best.Get("Status");
            s.WanConnected = state == "Connected";
            s.WanIp = best.Get("IPAddress");
            long.TryParse(best.Get("Uptime"), out s.WanUptime);
        }

        static void ParseInfo(string t, RouterStatus s)
        {
            int n;
            if (int.TryParse(HuaweiJs.Var("cpuUsed", t).TrimEnd('%'), out n)) s.Cpu = n;
            if (int.TryParse(HuaweiJs.Var("memUsed", t).TrimEnd('%'), out n)) s.Memory = n;
            var r = HuaweiJs.Records("stDeviceInfo", t, new[] { "domain", "SerialNumber", "HardwareVersion", "SoftwareVersion", "ModelName" }).FirstOrDefault();
            if (r != null) { s.Model = r.Get("ModelName"); s.Firmware = r.Get("SoftwareVersion"); }
        }

        public static string NormalMac(string mac)
        {
            string hex = Regex.Replace(mac ?? "", "[^0-9A-Fa-f]", "").ToUpperInvariant();
            if (hex.Length != 12) return "";
            return string.Join("-", Enumerable.Range(0, 6).Select(i => hex.Substring(i * 2, 2)));
        }

        static string CleanName(string n)
        {
            n = (n ?? "").Trim();
            return n == "--" || n == "0" ? "" : n;
        }

        static List<RouterDevice> ParseDevices(string t, string dhcp, Dictionary<int, string> bands)
        {
            var ps = new[] { "Domain", "IpAddr", "MacAddr", "Port", "IpType", "DevType", "DevStatus", "PortType", "Time", "HostName",
                "IPv4Enabled", "IPv6Enabled", "DeviceType", "UserDevAlias", "UserSpecifiedDeviceType" };
            var byMac = new Dictionary<string, RouterDevice>();
            foreach (var r in HuaweiJs.Records("USERDevice", t, ps).Concat(HuaweiJs.Records("USERDeviceNew", t, ps)))
            {
                string mac = NormalMac(r.Get("MacAddr"));
                if (mac.Length == 0) continue;
                RouterDevice d;
                if (!byMac.TryGetValue(mac, out d)) byMac[mac] = d = new RouterDevice { Mac = mac };
                if (r.Get("DevStatus").Equals("Online", StringComparison.OrdinalIgnoreCase)) d.Online = true;
                if (d.Ip.Length == 0) d.Ip = r.Get("IpAddr");
                if (d.Name.Length == 0) d.Name = CleanName(r.Get("UserDevAlias"));
                if (d.Name.Length == 0) d.Name = CleanName(r.Get("HostName"));
                if (d.System.Length == 0) d.System = r.Get("DevType");
                if (d.Port.Length == 0) d.Port = PortLabel(r.Get("Port"), bands);
            }
            if (dhcp != null)
                foreach (var r in HuaweiJs.Records("DHCPInfo", dhcp, new[] { "domain", "name", "ip", "mac" }))
                {
                    RouterDevice d;
                    if (byMac.TryGetValue(NormalMac(r.Get("mac")), out d) && d.Name.Length == 0) d.Name = CleanName(r.Get("name"));
                }
            return byMac.Values.ToList();
        }

        static string PortLabel(string port, Dictionary<int, string> bands)
        {
            var m = Regex.Match(port ?? "", @"^(SSID|LAN|ETH)\s*(\d+)", RegexOptions.IgnoreCase);
            if (!m.Success) return "";
            int n = int.Parse(m.Groups[2].Value);
            if (m.Groups[1].Value.ToUpperInvariant() != "SSID") return "Cable, port " + n;
            string band;
            return bands.TryGetValue(n, out band) ? "Wi-Fi " + band : "Wi-Fi";
        }
    }
}
