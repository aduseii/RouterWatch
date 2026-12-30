using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;

namespace RouterWatch
{
    class WifiNetwork
    {
        public int Index; public string Name = "", Password = "", Band = "", Security = "", Problem = "";
        public bool On, PasswordHidden, Open;
        public Dictionary<string, string> Raw = new Dictionary<string, string>();
    }
    class BlockedDevice { public string Mac = "", Name = "", Record = ""; }
    class RouterSettings
    {
        public List<WifiNetwork> Networks = new List<WifiNetwork>();
        public List<BlockedDevice> Blocked = new List<BlockedDevice>();
        public bool? Wifi24, Wifi5; public bool BlockingKnown, BlockingOn, BlockList;
    }

    /// The part that can change the router, for Router settings in the app.
    ///
    /// Rules: only what the person pressed and confirmed; every value that isn't being changed is sent back exactly as the
    /// router showed it; if anything needed is missing or unfamiliar, nothing is sent; and a change only counts as done
    /// once the router shows it when read again.
    partial class HuaweiRouter
    {
        const string PWlan = "/html/amp/wlanbasic/WlanBasic.asp", PWlan2 = PWlan + "?2G", PWlan5 = PWlan + "?5G";
        const string PBlock = "/html/bbsp/wlanmacfilter/wlanmacfilter.asp", PBlockCable = "/html/bbsp/macfilter/macfilter.asp";
        const string Wlan = "InternetGatewayDevice.LANDevice.1.WLANConfiguration.", Filter = "InternetGatewayDevice.X_HW_Security.WLANMacFilter";
        const string FilterPage = "&RequestFile=html/bbsp/wlanmacfilter/wlanmacfilter.asp", WlanPage = "&RequestFile=html/amp/wlanbasic/WlanBasic.asp";

        /// The complete list of changes this app can make. Send() refuses every other address.
        static readonly Regex Changes = new Regex("^(?:" + string.Join("|", new[]
        {
            Regex.Escape("/html/amp/wlanbasic/set.cgi?c1=InternetGatewayDevice.X_HW_DEBUG.WLANConfigAction&w=InternetGatewayDevice.X_HW_DEBUG.AMP.WifiCoverSetWlanBasic&y=" + Wlan) + "([1-8])" +
                Regex.Escape("&z=" + Wlan) + "\\1" + Regex.Escape(".WPS&k=" + Wlan) + "\\1" + Regex.Escape(".PreSharedKey.1&c2=InternetGatewayDevice.X_HW_DEBUG.WLANConfigAction" + WlanPage),
            Regex.Escape("/html/amp/wlanbasic/set.cgi?x=InternetGatewayDevice.X_HW_DEBUG.AMP.SetWifiCoverEnable&y=InternetGatewayDevice.LANDevice.1.WiFi.Radio.") + "[12]" + Regex.Escape(WlanPage),
            Regex.Escape("/html/bbsp/wlanmacfilter/add.cgi?x=" + Filter + FilterPage),
            Regex.Escape("/html/bbsp/wlanmacfilter/del.cgi?x=" + Filter + FilterPage),
            Regex.Escape("/html/bbsp/wlanmacfilter/set.cgi?x=InternetGatewayDevice.X_HW_Security" + FilterPage)
        }) + ")$");

        // ------------------------------------------------------------ reading

        /// Reads a settings page. "expect" is a word every good copy contains.
        string SettingsPage(string path, string expect)
        {
            for (int attempt = 0; ; attempt++)
            {
                SignIn();
                int st; string t = Send("GET", path, null, false, out st);
                if (st == 200 && !HasForm(t) && t.Contains(expect)) { sessionProof = DateTime.UtcNow; return t; }
                if (attempt > 0 || (st == 200 && !HasForm(t))) return null;
                signedIn = false;
            }
        }

        static int WlanNumber(string domain) { var m = Regex.Match(domain, @"WLANConfiguration\.([1-8])(?!\d)"); return m.Success ? m.Groups[1].Value[0] - '0' : 0; }

        static readonly string[] WlanFields = { "domain", "name", "enable", "ssid", "wlHide", "DeviceNum", "wmmEnable", "BeaconType", "BasicEncryptionModes", "BasicAuthenticationMode", "KeyIndex", "EncryptionLevel",
            "WPAEncryptionModes", "WPAAuthenticationMode", "IEEE11iEncryptionModes", "IEEE11iAuthenticationMode", "X_HW_WPAand11iEncryptionModes", "X_HW_WPAand11iAuthenticationMode", "WPARekey", "RadiusServer", "RadiusPort", "RadiusKey",
            "X_HW_ServiceEnable", "LowerLayers", "X_HW_WAPIEncryptionModes", "X_HW_WAPIAuthenticationMode", "X_HW_WAPIServer", "X_HW_WAPIPort", "X_HW_WPSConfigurated", "UAPSDEnable", "IsolationEnable" };

        static List<WifiNetwork> ParseNetworks(string page)
        {
            var all = new List<WifiNetwork>(); bool useKpp = HuaweiJs.Var("kppUsedFlag", page) == "1", masked = HuaweiJs.Var("wifiPasswordMask", page) == "1";
            var keys = HuaweiJs.Records("stPreSharedKey", page, new[] { "domain", "psk", "kpp" });
            var modes = HuaweiJs.Records("stWlanWifi", page, new[] { "domain", "name", "enable", "ssid", "mode", "channel", "power", "Country", "AutoChannelEnable", "channelWidth" });
            var wps = HuaweiJs.Records("stWpsPin", page, new[] { "domain", "X_HW_ConfigMethod", "DevicePassword", "X_HW_PinGenerator", "Enable" });
            foreach (var r in HuaweiJs.Records("stWlan", page, WlanFields))
            {
                int n = WlanNumber(r.Get("domain")); if (n == 0 || r.Get("ssid").Length == 0 || all.Any(x => x.Index == n)) continue;
                var w = new WifiNetwork { Index = n, Name = r.Get("ssid"), On = r.Get("enable") == "1" && r.Get("X_HW_ServiceEnable") != "0", Raw = r };
                string radio = r.Get("LowerLayers"); w.Band = radio.EndsWith("Radio.1") ? "2.4 GHz" : radio.EndsWith("Radio.2") ? "5 GHz" : n <= 4 ? "2.4 GHz" : "5 GHz";
                var k = keys.FirstOrDefault(x => WlanNumber(x.Get("domain")) == n); var m = modes.FirstOrDefault(x => WlanNumber(x.Get("domain")) == n); var p = wps.FirstOrDefault(x => WlanNumber(x.Get("domain")) == n);
                if (k != null) w.Password = useKpp && k.Get("kpp").Length > 0 ? k.Get("kpp") : k.Get("psk");
                w.PasswordHidden = masked || Regex.IsMatch(w.Password, @"^\*+$"); if (w.PasswordHidden) w.Password = "";
                r["#mode"] = m == null ? "" : m.Get("mode");
                foreach (string f in new[] { "Enable", "X_HW_ConfigMethod", "X_HW_PinGenerator", "DevicePassword" }) r["#wps" + f] = p == null ? "" : p.Get(f);

                string beacon = r.Get("BeaconType"); bool old = beacon == "WPAand11i" || beacon == "WPA/WPA2";
                bool wpa2 = (beacon == "11i" || beacon == "WPA2") && r.Get("IEEE11iAuthenticationMode") == "PSKAuthentication" || old && r.Get("X_HW_WPAand11iAuthenticationMode") == "PSKAuthentication";
                w.Open = beacon.Length == 0 || beacon == "None" || beacon == "Basic";
                w.Security = w.Open ? "No password" : wpa2 ? "WPA2" : beacon.StartsWith("WPA") ? beacon : "Other security";
                var need = new List<string> { "enable", "wlHide", "DeviceNum", "wmmEnable", "BeaconType", "BasicAuthenticationMode", "KeyIndex", "EncryptionLevel", "WPARekey", "IEEE11iAuthenticationMode", "IEEE11iEncryptionModes", "#mode", "#wpsEnable", "#wpsX_HW_ConfigMethod", "#wpsX_HW_PinGenerator", "#wpsDevicePassword" };
                if (old) need.AddRange(new[] { "X_HW_WPAand11iAuthenticationMode", "X_HW_WPAand11iEncryptionModes" });
                var gone = need.Where(f => r.Get(f).Length == 0).ToList();
                w.Problem = !wpa2 ? "This network uses " + (w.Open ? "no password" : w.Security) + ", which Router Watch can't change safely." : gone.Count > 0 ? "Your router doesn't show everything needed to change this safely." : "";
                if (gone.Count > 0 && wpa2) w.Raw["#missing"] = string.Join(" ", gone);
                all.Add(w);
            }
            return all;
        }

        List<WifiNetwork> Networks()
        {
            string page = SettingsPage(PWlan, "stWlan"); var all = page == null ? new List<WifiNetwork>() : ParseNetworks(page);
            foreach (var other in new[] { new[] { PWlan2, "2.4 GHz" }, new[] { PWlan5, "5 GHz" } })
                if (!all.Any(w => w.Band == other[1])) { page = SettingsPage(other[0], "stWlan"); if (page != null) all.AddRange(ParseNetworks(page).Where(w => all.All(x => x.Index != w.Index))); }
            return all.OrderBy(w => w.Band == "5 GHz").ThenBy(w => w.Index).ToList();
        }

        void ReadBlocked(RouterSettings s)
        {
            string page = SettingsPage(PBlock, "MacFilterSrc"); if (page == null) return;
            s.BlockingOn = HuaweiJs.Var("enableFilter", page) == "1"; string mode = HuaweiJs.Var("Mode", page); s.BlockList = mode == "0";
            s.BlockingKnown = Regex.IsMatch(HuaweiJs.Var("enableFilter", page), "^[01]$") && Regex.IsMatch(mode, "^[01]$");
            s.Blocked = Rows(page, Filter).Select(v => new BlockedDevice
            {
                Record = v[0], Mac = v.Skip(1).Select(NormalMac).FirstOrDefault(x => x.Length > 0) ?? "",
                Name = CleanName(v.Skip(1).FirstOrDefault(x => NormalMac(x).Length == 0 && x.Length > 1 && x.IndexOf("SSID", StringComparison.OrdinalIgnoreCase) < 0) ?? "")
            }).Where(b => b.Mac.Length > 0).ToList();
        }
        static List<List<string>> Rows(string page, string parent) { return HuaweiJs.Instances("stMacFilter", page).Where(v => v.Count > 1 && Regex.IsMatch(v[0], "^" + Regex.Escape(parent) + @"\.\d+$")).ToList(); }

        void ReadRadios(RouterSettings s)
        {
            string t = TryRead("GET", PWifi); if (t == null) return;
            var st = new RouterStatus(); ParseWifi(t, st, new Dictionary<int, string>()); s.Wifi24 = st.Wifi24; s.Wifi5 = st.Wifi5;
        }

        public RouterSettings ReadSettings()
        {
            return Guard(() =>
            {
                var s = new RouterSettings { Networks = Networks() }; ReadRadios(s); ReadBlocked(s);
                if (s.Networks.Count == 0 && !s.BlockingKnown && s.Wifi24 == null && s.Wifi5 == null) { NeedSession(); throw new RouterException(RouterError.NotSupported, "Your router didn't show its settings to the app. Try again in a minute."); }
                return s;
            });
        }

        // ------------------------------------------------------------ changing

        /// Every settings form carries a one-time code from its own page.
        static string FormCode(string page)
        {
            foreach (Match tag in Regex.Matches(page, @"<input\b[^>]*>", RegexOptions.IgnoreCase))
            {
                if (!Regex.IsMatch(tag.Value, @"\b(?:id|name)\s*=\s*[""']?(?:hwonttoken|onttoken|x\.x_hw_token)\b", RegexOptions.IgnoreCase)) continue;
                var v = Regex.Match(tag.Value, @"\bvalue\s*=\s*[""']([^""']+)[""']", RegexOptions.IgnoreCase); if (v.Success) return HuaweiJs.Unescape(v.Groups[1].Value);
            }
            return "";
        }

        /// Sends one change. A Wi-Fi change can cut its own answer off, so a lost connection isn't a failure: the reading afterwards decides.
        void Change(string path, Dictionary<string, string> form)
        {
            string reply; int st;
            try { reply = Send("POST", path, form, false, out st); }
            catch (WebException) { signedIn = false; return; }
            catch (IOException) { signedIn = false; return; }
            if (st == 403 || HasForm(reply)) { signedIn = false; throw new RouterException(RouterError.NotSupported, "The router didn't accept the change. Nothing was changed. Try again."); }
            if (Regex.IsMatch(reply, "err_no_right|no right", RegexOptions.IgnoreCase)) throw new RouterException(RouterError.NotSupported, "This router login isn't allowed to change that.");
            if (st >= 400) throw new RouterException(RouterError.NotSupported, "The router refused the change (code " + st + ").");
        }

        /// Reads again until the router shows the change. Short waits, outside the lock, so the rest of the app keeps going.
        void Confirm(Func<bool> done)
        {
            bool answered = false;
            for (int i = 0; i < 9; i++)
            {
                Thread.Sleep(i == 0 ? 1200 : 2500);
                try { if (Guard(done)) return; answered = true; }
                catch (RouterException ex) { if (ex.Kind == RouterError.WrongPassword) throw; answered = false; }
            }
            throw new RouterException(RouterError.Busy, answered ? "The router still shows the old setting. Check again in a minute before trying once more."
                : "The change was sent, but the router stopped answering. If this PC uses that Wi-Fi, connect it again, then check here.");
        }

        public static string CheckWifi(string name, string password)
        {
            int n = Encoding.UTF8.GetByteCount(name);
            if (name.Trim().Length == 0 || n > 32 || name.Any(char.IsControl)) return "name:Enter a Wi-Fi name up to 32 letters long.";
            if (password.Length < 8 || password.Length > 63 || password.Any(c => c < 32 || c > 126)) return "wpass:Use 8 to 63 letters, numbers or symbols, without accents or emoji.";
            return null;
        }

        /// Changes one network's name and password. Everything else about it is sent back unchanged.
        public void SetWifi(int index, string name, string password)
        {
            Guard<object>(() =>
            {
                var w = Networks().FirstOrDefault(x => x.Index == index);
                if (w == null) throw new RouterException(RouterError.NotSupported, "That Wi-Fi network is no longer there.");
                if (w.Problem.Length > 0) throw new RouterException(RouterError.NotSupported, w.Problem);
                string page = SettingsPage(PWlan, "stWlan"), code = page == null ? "" : FormCode(page);
                if (code.Length == 0) throw new RouterException(RouterError.NotSupported, "The router didn't open its Wi-Fi form. Nothing was changed. Try again.");
                var r = w.Raw; string d = Wlan + index, i = index.ToString();
                Change("/html/amp/wlanbasic/set.cgi?c1=InternetGatewayDevice.X_HW_DEBUG.WLANConfigAction&w=InternetGatewayDevice.X_HW_DEBUG.AMP.WifiCoverSetWlanBasic&y=" + d + "&z=" + d + ".WPS&k=" + d + ".PreSharedKey.1&c2=InternetGatewayDevice.X_HW_DEBUG.WLANConfigAction" + WlanPage,
                    new Dictionary<string, string>
                    {
                        { "y.Enable", r.Get("enable") }, { "y.SSIDAdvertisementEnabled", r.Get("wlHide") }, { "y.SSID", name }, { "y.X_HW_AssociateNum", r.Get("DeviceNum") }, { "y.BeaconType", r.Get("BeaconType") },
                        { "y.IEEE11iAuthenticationMode", r.Get("IEEE11iAuthenticationMode") }, { "y.IEEE11iEncryptionModes", r.Get("IEEE11iEncryptionModes") }, { "k.PreSharedKey", password }, { "y.X_HW_GroupRekey", r.Get("WPARekey") },
                        { "z.Enable", r.Get("#wpsEnable") }, { "z.X_HW_ConfigMethod", r.Get("#wpsX_HW_ConfigMethod") }, { "z.X_HW_PinGenerator", r.Get("#wpsX_HW_PinGenerator") }, { "z.DevicePassword", r.Get("#wpsDevicePassword") },
                        { "w.SsidInst", i }, { "w.SSID", name }, { "w.Enable", r.Get("enable") }, { "w.Standard", r.Get("#mode") }, { "w.BasicAuthenticationMode", r.Get("BasicAuthenticationMode") }, { "w.BasicEncryptionModes", r.Get("BasicEncryptionModes") },
                        { "w.WPAAuthenticationMode", r.Get("WPAAuthenticationMode") }, { "w.WPAEncryptionModes", r.Get("WPAEncryptionModes") }, { "w.IEEE11iAuthenticationMode", r.Get("IEEE11iAuthenticationMode") }, { "w.IEEE11iEncryptionModes", r.Get("IEEE11iEncryptionModes") },
                        { "w.MixAuthenticationMode", r.Get("X_HW_WPAand11iAuthenticationMode") }, { "w.MixEncryptionModes", r.Get("X_HW_WPAand11iEncryptionModes") }, { "w.SSIDAdvertisementEnabled", r.Get("wlHide") }, { "w.WMMEnable", r.Get("wmmEnable") },
                        { "w.MaxAssociateNum", r.Get("DeviceNum") }, { "w.BeaconType", r.Get("BeaconType") }, { "w.WEPEncryptionLevel", r.Get("EncryptionLevel") }, { "w.WEPKeyIndex", r.Get("KeyIndex") }, { "w.Key", password },
                        { "c1.ActionType", "0" }, { "c2.ActionType", "1" }, { "c2.SSIDList", i }, { "x.X_HW_Token", code }
                    });
                return null;
            });
            Confirm(() => { var now = Networks().FirstOrDefault(x => x.Index == index); return now != null && now.Name == name && (now.PasswordHidden || now.Password == password); });
        }

        /// Turns a whole band on or off. The last one that is on stays on: without it nobody could reach the router over Wi-Fi.
        public void SetBand(bool five, bool on)
        {
            bool already = Guard(() =>
            {
                var s = new RouterSettings(); ReadRadios(s); bool? now = five ? s.Wifi5 : s.Wifi24, other = five ? s.Wifi24 : s.Wifi5;
                if (now == null) throw new RouterException(RouterError.NotSupported, "Your router doesn't show whether this Wi-Fi is on, so the app leaves it alone.");
                if (now == on) return true;
                if (!on && other != true) throw new RouterException(RouterError.NotSupported, "This is the only Wi-Fi still on. Turn the other one on first, or everyone loses Wi-Fi.");
                string page = SettingsPage(five ? PWlan5 : PWlan2, "stWlan") ?? SettingsPage(PWlan, "stWlan"), code = page == null ? "" : FormCode(page);
                if (code.Length == 0) throw new RouterException(RouterError.NotSupported, "The router didn't open its Wi-Fi form. Nothing was changed. Try again.");
                string flag = on ? "1" : "0", radio = five ? "2" : "1";
                Change("/html/amp/wlanbasic/set.cgi?x=InternetGatewayDevice.X_HW_DEBUG.AMP.SetWifiCoverEnable&y=InternetGatewayDevice.LANDevice.1.WiFi.Radio." + radio + WlanPage,
                    new Dictionary<string, string> { { "x.Enable", flag }, { "x.RadioInst", radio }, { "y.Enable", flag }, { "x.X_HW_Token", code } });
                return false;
            });
            if (!already) Confirm(() => { var s = new RouterSettings(); ReadRadios(s); return (five ? s.Wifi5 : s.Wifi24) == on; });
        }

        /// Keeps one device off the Wi-Fi. Never touches a list that works the other way round ("only these may join").
        public void Block(string mac, string name)
        {
            bool already = Guard(() =>
            {
                string t = Read("POST", PDevices, false), port = null;
                foreach (var r in HuaweiJs.Records("USERDevice", t, new[] { "Domain", "IpAddr", "MacAddr", "Port" }).Concat(HuaweiJs.Records("USERDeviceNew", t, new[] { "Domain", "IpAddr", "MacAddr", "Port" })))
                    if (NormalMac(r.Get("MacAddr")) == mac && Regex.IsMatch(r.Get("Port"), "^SSID", RegexOptions.IgnoreCase)) port = r.Get("Port");
                var m = Regex.Match(port ?? "", @"^SSID[ -]*([1-8])$", RegexOptions.IgnoreCase);
                if (!m.Success) throw new RouterException(RouterError.NotSupported, "The router only blocks devices it has seen on Wi-Fi. This one uses a cable or hasn't joined lately.");
                var s = new RouterSettings(); ReadBlocked(s);
                if (!s.BlockingKnown) throw new RouterException(RouterError.NotSupported, "Your router didn't show its block list, so nothing was changed.");
                if (s.BlockingOn && !s.BlockList) throw new RouterException(RouterError.NotSupported, "Your router is set to let only listed devices join, so blocking works the other way round there. Nothing was changed.");
                if (!s.BlockingOn)
                {
                    string cable = SettingsPage(PBlockCable, "MacFilter");
                    if (s.Blocked.Count > 0 || (cable != null && HuaweiJs.Instances("stMacFilter", cable).Any(v => v.Count > 1 && v[0].Contains("MacFilter.")))) throw new RouterException(RouterError.NotSupported, "Your router has an old block list that is switched off, and turning it on would block everything in it. Unblock those devices in Router settings first.");
                    Change("/html/bbsp/wlanmacfilter/set.cgi?x=InternetGatewayDevice.X_HW_Security" + FilterPage, new Dictionary<string, string> { { "x.MacFilterPolicy", "0" }, { "x.MacFilterRight", "1" }, { "x.X_HW_Token", PageToken() } });
                    s = new RouterSettings(); ReadBlocked(s);
                    if (!s.BlockingOn || !s.BlockList) throw new RouterException(RouterError.NotSupported, "The router didn't switch blocking on. The device was not blocked.");
                }
                if (s.Blocked.Any(b => b.Mac == mac)) return true;
                string safe = Regex.Replace(name, @"[^A-Za-z0-9 _.-]", "").Trim(); if (safe.Length > 32) safe = safe.Substring(0, 32).Trim();
                Change("/html/bbsp/wlanmacfilter/add.cgi?x=" + Filter + FilterPage, new Dictionary<string, string> { { "x.SourceMACAddress", mac.Replace('-', ':').ToLowerInvariant() }, { "x.SSIDName", "SSID-" + m.Groups[1].Value }, { "x.DeviceName", safe }, { "x.Enable", "1" }, { "x.X_HW_Token", PageToken() } });
                return false;
            });
            if (!already) Confirm(() => { var s = new RouterSettings(); ReadBlocked(s); return s.BlockingOn && s.BlockList && s.Blocked.Any(b => b.Mac == mac); });
        }

        public void Unblock(string mac)
        {
            Guard<object>(() =>
            {
                var s = new RouterSettings(); ReadBlocked(s);
                foreach (var b in s.Blocked.Where(x => x.Mac == mac))
                    Change("/html/bbsp/wlanmacfilter/del.cgi?x=" + Filter + FilterPage, new Dictionary<string, string> { { b.Record, "" }, { "x.X_HW_Token", PageToken() } });
                return null;
            });
            Confirm(() => { var s = new RouterSettings(); ReadBlocked(s); return s.BlockingKnown && s.Blocked.All(b => b.Mac != mac); });
        }
    }
}
