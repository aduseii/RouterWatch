using System;
using System.Linq;
using System.Net;
using System.Threading;
using RouterWatch;

static class ClientTest
{
    static int bad;
    static void Is(string what, object got, object want) { bool ok = Equals(got, want); if (!ok) bad++; Console.WriteLine((ok ? "ok    " : "FAIL  ") + what + ": " + got + (ok ? "" : "  (wanted " + want + ")")); }
    static string State(string h) { return new WebClient { Proxy = null }.DownloadString("http://" + h + "/test/state"); }
    static int Main(string[] a)
    {
        string h = a[0];
        Is("public address refused", HuaweiRouter.IsPrivateAddress("8.8.8.8"), false);
        Is("host name refused", HuaweiRouter.IsPrivateAddress("192.168.1.1.evil.com"), false);
        var wrong = new HuaweiRouter(h, "root", "nope");
        for (int i = 0; i < 3; i++) try { wrong.ReadStatus(); Is("wrong password", "accepted", "rejected"); } catch (RouterException e) { Is("wrong password", e.Kind, RouterError.WrongPassword); }
        Is("wrong password sent only once", State(h).Contains("\"bad\": 1"), true);
        var r = new HuaweiRouter(h, "root", "right&pass+1");
        var s = r.ReadStatus();
        Is("model", s.Model, "HG8145X6-10"); Is("wan", s.WanConnected, true); Is("uptime", s.WanUptime, 283901L); Is("signal", s.RxPower, (double?)-15.93);
        Is("wifi 2.4", s.Wifi24, (bool?)true); Is("wifi names", s.WifiNames, "Test Home, Test Home 5G"); Is("devices", s.Devices.Count, 6);
        var tv = s.Devices.First(d => d.Mac == "00-1A-79-00-00-05"); Is("alias", tv.Name, "Living room TV"); Is("cable", tv.Port, "Cable, port 2");
        var lap = s.Devices.First(d => d.Mac == "3C-22-FB-00-00-03"); Is("band", lap.Port, "Wi-Fi 5 GHz"); Is("host", lap.Name, "Work-Laptop");
        Is("offline", s.Devices.First(d => d.Name == "iPad").Online, false);
        var c1 = r.ReadCounters(); Thread.Sleep(1200); var c2 = r.ReadCounters(); Is("counters move", c2[0] > c1[0], true);
        Is("one sign-in for all reads", State(h).Contains("\"logins\": 1"), true);
        new WebClient { Proxy = null }.DownloadString("http://" + h + "/test/expire"); Thread.Sleep(10500);
        Is("reads again after the session expires", r.ReadStatus().WanConnected, true);
        Is("second sign-in only", State(h).Contains("\"logins\": 2"), true);
        // ---- changes
        Func<Action, string> t = f => { try { f(); return "done"; } catch (RouterException e) { return e.Message; } };
        Is("reading alone changes nothing", State(h).Contains("\"writes\": []"), true);
        var g = r.ReadSettings(); Is("networks", string.Join("|", g.Networks.Select(w => w.Name + " " + w.Band + " " + w.Security)), "Test Home 2.4 GHz WPA2|Test Home 5G 5 GHz WPA2|Newer Net 5 GHz WPA3"); Is("password read", g.Networks[1].Password, "first pass-1"); Is("no blocks yet", g.Blocked.Count, 0);
        Is("change name and password", t(() => r.SetWifi(2, "Ama & Kofi's 5G", "new=pass&w0rd ")), "done"); g = r.ReadSettings(); Is("new name kept exactly", g.Networks[1].Name + "/" + g.Networks[1].Password, "Ama & Kofi's 5G/new=pass&w0rd "); Is("other network untouched", g.Networks[0].Name + "/" + g.Networks[0].Password, "Test Home/first pass-1");
        Is("unfamiliar security refused", t(() => r.SetWifi(6, "x", "abcdefgh1")).Contains("can't change safely"), true);
        Is("short password", HuaweiRouter.CheckWifi("a", "short") != null, true); Is("long name", HuaweiRouter.CheckWifi(new string('é', 17), "longenough") != null, true); Is("good pair", HuaweiRouter.CheckWifi("Home", "longenough"), null);
        Is("5 GHz off", t(() => r.SetBand(true, false)), "done"); Is("last Wi-Fi stays on", t(() => r.SetBand(false, false)).Contains("only Wi-Fi still on"), true); Is("5 GHz on", t(() => r.SetBand(true, true)), "done");
        Is("block", t(() => r.Block("3C-22-FB-00-00-03", "Work <Laptop>")), "done"); g = r.ReadSettings(); Is("blocked", g.Blocked.Count + g.Blocked[0].Mac + g.Blocked[0].Name + g.BlockingOn, "13C-22-FB-00-00-03Work LaptopTrue"); Is("cable device refused", t(() => r.Block("00-1A-79-00-00-05", "TV")).Contains("uses a cable"), true);
        Is("unblock", t(() => r.Unblock("3C-22-FB-00-00-03")), "done"); Is("nothing blocked", r.ReadSettings().Blocked.Count, 0);
        int sent = State(h).Split(new[] { ".cgi?" }, StringSplitOptions.None).Length - 1; Is("only the confirmed changes were sent", sent, 6);
        r.SignOut(); Is("signed out", State(h).Contains("\"sid\": null"), true);
        Console.WriteLine(bad == 0 ? "ALL PASSED" : bad + " FAILED"); return bad;
    }
}
