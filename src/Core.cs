using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Web.Script.Serialization;

namespace RouterWatch
{
    class Device
    {
        public string Mac = "", Ip = "", Name = "", HostName = "", Brand = "", Port = "", Model = "", Told = "", System = "";      // Told: the maker the device itself names
        public DateTime? FirstSeen, LastSeen;
        public bool Known, Watch, Online;

        public string DisplayName
        {
            get
            {
                if (Name.Length > 0) return Name;
                if (!Guess.Empty(HostName)) return Guess.Pretty(HostName);
                if (Model.Length > 0) return Model;
                string b = Maker;
                if (b.Length > 0) return b + (b == "Amazon" || !Phone ? " device" : " phone");
                return System == "Windows" ? "Windows PC" : System.Length > 0 ? (Phone ? "Android phone" : "Android device") : Phone ? "Phone or tablet" : "Unnamed device";
            }
        }
        /// Phones make up their hardware address, so the maker comes from what they say instead.
        string Maker { get { string g = Guess.Maker(HostName, Model, Told); return g.Length > 0 ? g : Told.Length > 0 ? Told : Brand == "Unknown" || Brand == "Private address" ? "" : Brand; } }
        public bool Phone { get { return Brand == "Private address"; } }
        public string BrandText { get { string b = Maker; return b.Length > 0 ? b : Phone ? "Hidden by the phone" : "Unknown"; } }
    }

    class Settings
    {
        public string BotToken = "", ChatId = "";
        public int IntervalSec = 60, OfflineMinutes = 10;
        public bool Popups = true, AutoUpdate = true;
        public string RouterHost = "", RouterUser = "", RouterSecret = "";   // secret is encrypted by Windows
        public bool Phone; public string PhoneSecret = "";                  // "PIN:key", encrypted by Windows
    }

    /// Reads and writes %APPDATA%\RouterWatch\data.json, the same file version 1 used.
    class Store
    {
        public readonly Settings Settings = new Settings();
        public readonly Dictionary<string, Device> Devices = new Dictionary<string, Device>();
        public bool BaselineDone;
        readonly string file;
        public static string DataDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "RouterWatch");

        public Store()
        {
            Directory.CreateDirectory(DataDir);
            file = Path.Combine(DataDir, "data.json");
            if (File.Exists(file))
            {
                try { Load(File.ReadAllText(file, Encoding.UTF8)); }
                catch (Exception ex)
                {
                    Log("Could not read data.json: " + ex.Message);
                    try { File.Copy(file, file + ".broken", true); } catch { }
                }
            }
        }

        static string Str(IDictionary<string, object> d, string k)
        {
            object v; return d.TryGetValue(k, out v) && v != null ? Convert.ToString(v, CultureInfo.InvariantCulture) : "";
        }
        static bool Bool(IDictionary<string, object> d, string k, bool def)
        {
            object v; return d.TryGetValue(k, out v) && v is bool ? (bool)v : def;
        }
        static int Int(IDictionary<string, object> d, string k, int def, int min, int max)
        {
            double n;
            return double.TryParse(Str(d, k), NumberStyles.Float, CultureInfo.InvariantCulture, out n) ? Math.Max(min, Math.Min(max, (int)n)) : def;
        }
        static DateTime? Date(IDictionary<string, object> d, string k)
        {
            object v;
            if (d.TryGetValue(k, out v) && v is DateTime) return ((DateTime)v).ToLocalTime();
            DateTime t;
            return DateTime.TryParse(Str(d, k), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out t) ? (DateTime?)t.ToLocalTime() : null;
        }

        void Load(string json)
        {
            var root = new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(json.TrimStart('\uFEFF'));
            object o;
            if (root.TryGetValue("settings", out o) && o is Dictionary<string, object>)
            {
                var s = (Dictionary<string, object>)o;
                Settings.BotToken = Str(s, "botToken"); Settings.ChatId = Str(s, "chatId");
                Settings.IntervalSec = Int(s, "intervalSec", 60, 30, 900);
                Settings.OfflineMinutes = Int(s, "offlineMinutes", 10, 2, 240);
                Settings.Popups = Bool(s, "popups", true); Settings.AutoUpdate = Bool(s, "autoUpdate", true);
                Settings.RouterHost = Str(s, "routerHost"); Settings.RouterUser = Str(s, "routerUser"); Settings.RouterSecret = Str(s, "routerSecret");
                Settings.Phone = Bool(s, "phone", false); Settings.PhoneSecret = Str(s, "phoneSecret");
            }
            BaselineDone = Bool(root, "baselineDone", false);
            if (root.TryGetValue("devices", out o) && o is IEnumerable)
                foreach (object item in (IEnumerable)o)
                {
                    var d = item as Dictionary<string, object>;
                    if (d == null || Str(d, "mac").Length == 0) continue;
                    var dev = new Device
                    {
                        Mac = Str(d, "mac"), Ip = Str(d, "ip"), Name = Str(d, "name"), HostName = Str(d, "hostname"), Brand = Str(d, "vendor"),
                        Port = Str(d, "port"), Model = Str(d, "model"), Told = Str(d, "maker"), System = Str(d, "system"), FirstSeen = Date(d, "firstSeen"), LastSeen = Date(d, "lastSeen"),
                        Known = Bool(d, "known", false), Watch = Bool(d, "watch", false), Online = Bool(d, "online", false)
                    };
                    Devices[dev.Mac] = dev;
                }
        }

        public void Save()
        {
            try
            {
                Func<DateTime?, string> f = t => t.HasValue ? t.Value.ToString("o", CultureInfo.InvariantCulture) : "";
                var root = new Dictionary<string, object>
                {
                    { "app", "Router Watch " + Program.Version },
                    { "settings", new Dictionary<string, object> {
                        { "botToken", Settings.BotToken }, { "chatId", Settings.ChatId }, { "intervalSec", Settings.IntervalSec },
                        { "offlineMinutes", Settings.OfflineMinutes }, { "popups", Settings.Popups }, { "autoUpdate", Settings.AutoUpdate },
                        { "routerHost", Settings.RouterHost }, { "routerUser", Settings.RouterUser }, { "routerSecret", Settings.RouterSecret },
                        { "phone", Settings.Phone }, { "phoneSecret", Settings.PhoneSecret } } },
                    { "baselineDone", BaselineDone },
                    { "devices", Devices.Values.Select(d => new Dictionary<string, object> {
                        { "mac", d.Mac }, { "ip", d.Ip }, { "name", d.Name }, { "hostname", d.HostName }, { "vendor", d.Brand }, { "port", d.Port }, { "model", d.Model }, { "maker", d.Told }, { "system", d.System },
                        { "firstSeen", f(d.FirstSeen) }, { "lastSeen", f(d.LastSeen) }, { "known", d.Known }, { "watch", d.Watch }, { "online", d.Online } }).ToArray() }
                };
                string tmp = file + ".tmp";
                File.WriteAllText(tmp, new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Serialize(root), new UTF8Encoding(false));
                if (File.Exists(file)) File.Delete(file);
                File.Move(tmp, file);
            }
            catch (Exception ex) { Log("Save failed: " + ex.Message); }
        }

        /// Encrypted with the Windows account key: only this user on this PC can read it back.
        public static string Protect(string s)
        {
            return Convert.ToBase64String(ProtectedData.Protect(Encoding.UTF8.GetBytes(s), Encoding.UTF8.GetBytes("RouterWatch"), DataProtectionScope.CurrentUser));
        }
        public static string Unprotect(string s)
        {
            try { return Encoding.UTF8.GetString(ProtectedData.Unprotect(Convert.FromBase64String(s), Encoding.UTF8.GetBytes("RouterWatch"), DataProtectionScope.CurrentUser)); }
            catch { return ""; }
        }

        public static void Log(string msg)
        {
            try { Directory.CreateDirectory(DataDir); File.AppendAllText(Path.Combine(DataDir, "error.log"), "[" + DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss") + "] " + msg + Environment.NewLine); } catch { }
        }
    }

    class Found
    {
        public string Mac, Ip = "", HostName = "", Port = "", Brand = "", Model = "", Maker = "", System = "";
        public bool Online, IsSelf, IsRouter;
    }

    /// Finds devices without the router: pings the network, then reads Windows' own neighbour table.
    static class Scanner
    {
        [DllImport("iphlpapi.dll")]
        static extern int GetIpNetTable(IntPtr table, ref int size, bool order);

        public static string Gateway()
        {
            string ip; NetworkInterface nic; IPAddress gw;
            return Local(out ip, out nic, out gw) ? gw.ToString() : "";
        }

        static bool Local(out string selfIp, out NetworkInterface nic, out IPAddress gateway)
        {
            selfIp = null; nic = null; gateway = null;
            foreach (var n in NetworkInterface.GetAllNetworkInterfaces()
                .Where(x => x.OperationalStatus == OperationalStatus.Up && x.NetworkInterfaceType != NetworkInterfaceType.Loopback && x.NetworkInterfaceType != NetworkInterfaceType.Tunnel))
            {
                try
                {
                    var p = n.GetIPProperties();
                    var gw = p.GatewayAddresses.Select(g => g.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork && !a.Equals(IPAddress.Any));
                    var ip = p.UnicastAddresses.Select(a => a.Address).FirstOrDefault(a => a.AddressFamily == AddressFamily.InterNetwork);
                    if (gw == null || ip == null || !HuaweiRouter.IsPrivateAddress(gw.ToString())) continue;
                    selfIp = ip.ToString(); nic = n; gateway = gw;
                    return true;
                }
                catch (NetworkInformationException) { }
            }
            return false;
        }

        public static List<Found> Scan(HashSet<string> asked)
        {
            string selfIp; NetworkInterface nic; IPAddress gateway;
            if (!Local(out selfIp, out nic, out gateway)) throw new InvalidOperationException("This PC is not connected to a network.");
            string prefix = selfIp.Substring(0, selfIp.LastIndexOf('.') + 1);
            var tasks = new Dictionary<string, Task<PingReply>>();
            var pings = new List<Ping>();
            for (int i = 1; i < 255; i++)
            {
                string ip = prefix + i;
                if (ip == selfIp) continue;
                var p = new Ping(); pings.Add(p);
                try { tasks[ip] = p.SendPingAsync(ip, 800); } catch (Exception) { }
            }
            try { Task.WaitAll(tasks.Values.ToArray(), 4000); } catch (AggregateException) { }
            var replied = new HashSet<string>(tasks.Where(t => t.Value.Status == TaskStatus.RanToCompletion && t.Value.Result.Status == IPStatus.Success).Select(t => t.Key));
            foreach (var p in pings) try { p.Dispose(); } catch (Exception) { }

            var found = new Dictionary<string, Found>();
            foreach (var kv in Neighbours())
            {
                if (!kv.Key.StartsWith(prefix)) continue;
                Found f;
                bool on = replied.Contains(kv.Key);
                if (found.TryGetValue(kv.Value, out f)) { if (on) { f.Online = true; f.Ip = kv.Key; } continue; }
                found[kv.Value] = new Found { Mac = kv.Value, Ip = kv.Key, Online = on, IsRouter = kv.Key == gateway.ToString() };
            }
            string self = HuaweiRouter.NormalMac(nic.GetPhysicalAddress().ToString());
            if (self.Length > 0) found[self] = new Found { Mac = self, Ip = selfIp, Online = true, IsSelf = true, HostName = Environment.MachineName };

            var dns = found.Values.Where(f => f.Online && !f.IsSelf && !asked.Contains(f.Mac)).Take(40)
                .Select(f => new { f, t = Dns.GetHostEntryAsync(f.Ip) }).ToList();
            try { Task.WaitAll(dns.Select(x => (Task)x.t).ToArray(), 2500); } catch (AggregateException) { }
            foreach (var x in dns)
            {
                IPAddress junk;
                if (x.t.Status == TaskStatus.RanToCompletion && !string.IsNullOrEmpty(x.t.Result.HostName) && !IPAddress.TryParse(x.t.Result.HostName, out junk))
                    x.f.HostName = x.t.Result.HostName.Split('.')[0];
            }
            var quiet = found.Values.Where(f => f.Online && !f.IsSelf && !f.IsRouter && !asked.Contains(f.Mac)).Take(60).ToList();
            if (quiet.Count > 0)
            {
                var clues = Names.Find(selfIp, quiet.Select(f => f.Ip).Distinct().ToList());
                foreach (var f in quiet) { var c = clues[f.Ip]; lock (c) { if (c.Name.Length > 0) f.HostName = c.Name; f.Model = c.Model; f.Maker = c.Maker; f.System = c.System; } }
            }
            return found.Values.ToList();
        }

        static IEnumerable<KeyValuePair<string, string>> Neighbours()
        {
            var list = new List<KeyValuePair<string, string>>();
            if (Environment.OSVersion.Platform != PlatformID.Win32NT) return list;
            int size = 0;
            GetIpNetTable(IntPtr.Zero, ref size, false);
            if (size <= 0) return list;
            size += 4096;
            IntPtr buf = Marshal.AllocHGlobal(size);
            try
            {
                if (GetIpNetTable(buf, ref size, false) != 0) return list;
                int n = Marshal.ReadInt32(buf);
                for (int i = 0; i < n; i++)
                {
                    // MIB_IPNETROW: index, address length, address[8], IPv4, type  (24 bytes)
                    IntPtr row = IntPtr.Add(buf, 4 + i * 24);
                    if (Marshal.ReadInt32(row, 4) != 6 || Marshal.ReadInt32(row, 20) == 2) continue;
                    var mac = new byte[6]; Marshal.Copy(IntPtr.Add(row, 8), mac, 0, 6);
                    if (mac.All(b => b == 0) || mac.All(b => b == 255) || (mac[0] == 1 && mac[1] == 0 && mac[2] == 0x5E)) continue;
                    var ip = new byte[4]; Marshal.Copy(IntPtr.Add(row, 16), ip, 0, 4);
                    list.Add(new KeyValuePair<string, string>(new IPAddress(ip).ToString(), BitConverter.ToString(mac)));
                }
            }
            finally { Marshal.FreeHGlobal(buf); }
            return list;
        }

        public static bool IsPrivateMac(string mac) { return mac.Length > 1 && "26AE".IndexOf(mac[1]) >= 0; }

        /// Looks up the maker from the first half of the hardware address only.
        public static string LookUpBrand(string mac)
        {
            var req = (HttpWebRequest)WebRequest.Create("https://api.macvendors.com/" + mac.Substring(0, 8));
            req.Timeout = 5000;
            try { using (var r = new StreamReader(req.GetResponse().GetResponseStream())) return r.ReadToEnd().Trim(); }
            catch (WebException ex)
            {
                var resp = ex.Response as HttpWebResponse;
                return resp != null && resp.StatusCode == HttpStatusCode.NotFound ? "Unknown" : "";
            }
        }
    }

    static class Telegram
    {
        static Dictionary<string, object> Call(string token, string method, Dictionary<string, object> args)
        {
            var js = new JavaScriptSerializer();
            using (var w = new WebClient { Encoding = Encoding.UTF8 })
            {
                w.Headers[HttpRequestHeader.ContentType] = "application/json; charset=utf-8";
                return js.Deserialize<Dictionary<string, object>>(w.UploadString("https://api.telegram.org/bot" + token + "/" + method, js.Serialize(args)));
            }
        }
        public static void Send(string token, string chat, string text)
        {
            Call(token, "sendMessage", new Dictionary<string, object> { { "chat_id", chat }, { "text", text }, { "disable_web_page_preview", true } });
        }
        public static string FindChat(string token)
        {
            var res = Call(token, "getUpdates", new Dictionary<string, object>());
            string id = null;
            foreach (object u in (IEnumerable)res["result"])
                foreach (string key in new[] { "message", "edited_message", "my_chat_member" })
                {
                    object m, c;
                    if (((Dictionary<string, object>)u).TryGetValue(key, out m) && ((Dictionary<string, object>)m).TryGetValue("chat", out c))
                        id = Convert.ToString(((Dictionary<string, object>)c)["id"], CultureInfo.InvariantCulture);
                }
            return id;
        }
    }
}
