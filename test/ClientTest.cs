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
        Is("cookie for the web page", State(h).Contains(r.SessionCookie().Split(':')[0].Substring(4)), true);
        r.SignOut(); Is("signed out", State(h).Contains("\"sid\": null"), true);
        Console.WriteLine(bad == 0 ? "ALL PASSED" : bad + " FAILED"); return bad;
    }
}
