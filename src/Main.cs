using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

[assembly: AssemblyTitle("Router Watch")]
[assembly: AssemblyProduct("Router Watch")]
[assembly: AssemblyDescription("See your home router and the devices on it without signing in each time")]
[assembly: System.Runtime.Versioning.TargetFramework(".NETFramework,Version=v4.7.2", FrameworkDisplayName = ".NET Framework 4.7.2")]

namespace RouterWatch
{
    static class Program
    {
        public const string Version = BuildInfo.Version;      // from the VERSION file
        public static Icon AppIcon;
        static readonly string InstallDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RouterWatch");
        static Mutex mutex;

        /// Kept tiny on purpose: whatever goes wrong while starting is written down and shown, never a silent exit.
        [STAThread]
        static void Main(string[] args)
        {
            try { Run(args); }
            catch (Exception ex)
            {
                Store.Log("Start: " + ex);
                MessageBox.Show("Router Watch couldn't start. Send Claude a picture of this message.\n\n" + ex.GetType().Name + ": " + ex.Message, "Router Watch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        static void Run(string[] args)
        {
            ServicePointManager.SecurityProtocol = SecurityProtocolType.Tls12;
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            using (var s = Assembly.GetExecutingAssembly().GetManifestResourceStream("app.ico")) AppIcon = new Icon(s);
            Theme.Init(args.Contains("--dark") ? true : args.Contains("--light") ? (bool?)false : null);
            ToolStripManager.Renderer = new ToolStripProfessionalRenderer(new MenuColors()) { RoundedEdges = false };
            Application.ThreadException += (s, e) => Store.Log("Error: " + e.Exception);

            bool portable = args.Contains("--portable");
            string here = Path.GetDirectoryName(Assembly.GetExecutingAssembly().Location);
            bool installed = string.Equals(here.TrimEnd('\\'), InstallDir, StringComparison.OrdinalIgnoreCase);
            if (!portable && !installed)
            {
                using (var ask = new ConfirmDialog("Install Router Watch?",
                    "It goes in your own user folder and appears in the Start menu. If you have the older Router Watch, this replaces it and keeps your device names and Telegram alerts.", 4, "Install Router Watch"))
                {
                    ask.StartPosition = FormStartPosition.CenterScreen; ask.ShowInTaskbar = true;
                    if (ask.ShowDialog() != DialogResult.OK) return;
                }
                if (!TakeMutex(true)) return;
                try
                {
                    Install(here);
                    mutex.ReleaseMutex(); mutex.Dispose();
                    Process.Start(Path.Combine(InstallDir, "RouterWatch.exe"));
                }
                catch (Exception ex)
                {
                    Store.Log("Install: " + ex);
                    MessageBox.Show("Router Watch couldn't be copied into place. Restart the PC, then open this file again.\n\n" + ex.Message, "Router Watch", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                }
                return;
            }

            // Versions up to 3.1.1 start the new one in a way that hands it their open ports, which then stay taken.
            // Starting once more through Windows' shell hands over nothing, and this copy lets go of them as it closes.
            if (args.Contains("--updated") && Environment.OSVersion.Platform == PlatformID.Win32NT) { StartAgain("--replaced" + (args.Contains("--tray") ? " --tray" : "")); return; }
            if (!TakeMutex(args.Contains("--updated") || args.Contains("--replaced"))) return;
            Updater.CleanUp();
            bool made;
            using (var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\RouterWatch_Show", out made))
            using (var quit = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\RouterWatch_Quit", out made))
            {
                var form = new MainForm(args.Contains("--tray"));
                IntPtr force = form.Handle;
#if TEST
                if (args.Contains("--screen-test")) form.ScreenTest();
#endif
                var t = new Thread(() =>
                {
                    try
                    {
                        while (true)
                        {
                            int i = WaitHandle.WaitAny(new WaitHandle[] { show, quit });
                            if (i == 1) form.BeginInvoke((Action)form.Quit); else form.BeginInvoke((Action)form.Open);
                        }
                    }
                    catch (Exception) { }
                }) { IsBackground = true };
                t.Start();
                Application.Run(form.Context);
            }
            try { mutex.ReleaseMutex(); } catch (Exception) { }
        }

        /// Starts this program again after an update. Mono is only for the tests.
        public static void StartAgain(string args)
        {
            string exe = Assembly.GetExecutingAssembly().Location, keep = string.Join(" ", Environment.GetCommandLineArgs().Skip(1).Where(a => a == "--portable" || a == "--light" || a == "--dark"));
            bool win = Environment.OSVersion.Platform == PlatformID.Win32NT;
            Process.Start(new ProcessStartInfo(win ? exe : "mono", (win ? "" : "\"" + exe + "\" ") + keep + " " + args) { UseShellExecute = win });      // never false on Windows: the new copy would inherit the open ports
        }

        static bool Signal(string name)
        {
            try { using (var h = EventWaitHandle.OpenExisting(name)) return h.Set(); }
            catch (Exception) { return false; }
        }

        /// One copy at a time. The mutex name matches version 1, so an old copy that is still open is noticed too.
        static bool TakeMutex(bool replacing)
        {
            bool mine;
            mutex = new Mutex(true, @"Local\RouterWatch_SingleInstance", out mine);
            if (mine) return true;
            if (!replacing && Signal(@"Local\RouterWatch_Show")) return false;
            if (replacing && Signal(@"Local\RouterWatch_Quit")) { try { if (mutex.WaitOne(10000)) return true; } catch (AbandonedMutexException) { return true; } }
            while (true)
            {
                using (var d = new ConfirmDialog("Close the older Router Watch first",
                    "It is still running. Find its icon near the clock (you may need the small arrow), right-click it and choose Exit. Then press Try again.", 3, "Try again"))
                {
                    d.StartPosition = FormStartPosition.CenterScreen; d.ShowInTaskbar = true;
                    if (d.ShowDialog() != DialogResult.OK) return false;
                }
                try { if (mutex.WaitOne(500)) return true; } catch (AbandonedMutexException) { return true; }
            }
        }

        static void Install(string from)
        {
            Directory.CreateDirectory(InstallDir);
            foreach (string f in Updater.Files)
            {
                string src = Path.Combine(from, f);
                if (File.Exists(src)) File.Copy(src, Path.Combine(InstallDir, f), true);
                else if (f.EndsWith(".exe") || f.EndsWith(".dll")) throw new FileNotFoundException("Unzip the whole folder first, then open RouterWatch.exe. Missing: " + f);
            }
            Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), "Router Watch.lnk"), "");
            if (File.Exists(StartupLink)) Shortcut(StartupLink, "--tray");
        }

        static string StartupLink { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Startup), "Router Watch.lnk"); } }
        public static bool StartsWithWindows
        {
            get { return File.Exists(StartupLink); }
            set { if (value) Shortcut(StartupLink, "--tray"); else if (File.Exists(StartupLink)) File.Delete(StartupLink); }
        }

        static void Shortcut(string link, string args)
        {
            Type t = Type.GetTypeFromProgID("WScript.Shell");
            object shell = Activator.CreateInstance(t);
            object lnk = t.InvokeMember("CreateShortcut", BindingFlags.InvokeMethod, null, shell, new object[] { link });
            string exe = Path.Combine(InstallDir, "RouterWatch.exe");
            Action<string, object> set = (n, v) => lnk.GetType().InvokeMember(n, BindingFlags.SetProperty, null, lnk, new[] { v });
            set("TargetPath", exe); set("Arguments", args); set("WorkingDirectory", InstallDir); set("IconLocation", exe + ",0");
            set("Description", "See your router and the devices on it");
            lnk.GetType().InvokeMember("Save", BindingFlags.InvokeMethod, null, lnk, null);
        }
    }

    /// The window is a frame around the app's own page (ui.html), which PhoneServer serves. The phone shows the same page.
    /// This class keeps the data: it reads the router, watches the network and sends alerts.
    class MainForm : Form, IPhoneHost
    {
        public readonly ApplicationContext Context = new ApplicationContext();
        readonly Store store = new Store();
        readonly WebHost page = new WebHost();
        readonly NotifyIcon tray = new NotifyIcon();
        readonly System.Windows.Forms.Timer poll = new System.Windows.Forms.Timer { Interval = 3000 }, scanTimer = new System.Windows.Forms.Timer();
        bool stuck;      // the page's ports are taken by something else
        readonly Updater updater = new Updater(); DateTime updateAt = DateTime.Now.AddSeconds(20); bool checking;
        HuaweiRouter router; RouterStatus status; PhoneServer server;
        bool polling, scanning, scanned, exiting, hinted, active;
        int tick, zeros; string message;
        DateTime pauseUntil = DateTime.MinValue, restartUntil = DateTime.MinValue, hiddenAt = DateTime.Now, statusAt = DateTime.MinValue, phoneSeen = DateTime.MinValue, lastBytesAt;
        ulong[] lastBytes; double down = -1, up = -1;

        public MainForm(bool startHidden)
        {
            Theme.Frame(this);
            Text = "Router Watch"; StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.S(1100), Theme.S(760)); MinimumSize = new Size(Theme.S(400), Theme.S(560));
            page.Dock = DockStyle.Fill; Controls.Add(page);
            BuildTray();
            FormClosing += (s, e) =>
            {
                if (exiting || e.CloseReason != CloseReason.UserClosing) return;
                e.Cancel = true; Hide();
                if (!hinted) { hinted = true; Balloon("Still watching", "Router Watch stays by the clock. Right-click it to exit."); }
            };
            VisibleChanged += delegate { Seen(); }; Resize += delegate { Seen(); };

            var st = store.Settings;
            if (st.RouterSecret.Length > 0)
            {
                string pw = Store.Unprotect(st.RouterSecret);
                if (pw.Length > 0 && HuaweiRouter.IsPrivateAddress(st.RouterHost)) router = new HuaweiRouter(st.RouterHost, st.RouterUser, pw);
            }
            server = new PhoneServer(this);
            stuck = !server.Start();
            if (st.Phone) SetPhone(true, false);
            page.Url = () => "http://127.0.0.1:" + PhoneServer.PagePort + "/pc?t=" + server.NewTicket();
            if (stuck) page.Fail("Getting ready", "Another program is using something Router Watch needs. It keeps trying and opens by itself. If this stays, right-click its icon near the clock, choose Exit, and open it again."); else if (!startHidden) page.Open();
            poll.Tick += delegate { if (stuck && server.Start()) { stuck = false; page.Recover(); if (Visible) page.Open(); } Poll(); Updates(); }; poll.Start();
            scanTimer.Interval = st.IntervalSec * 1000; scanTimer.Tick += delegate { Scan(); server.CheckAddress(); }; scanTimer.Start();
            TrayText();
            var t = new System.Windows.Forms.Timer { Interval = 50 };
            t.Tick += delegate { t.Dispose(); if (!startHidden) Show(); Scan(); };
            t.Start();
        }

        T OnUi<T>(Func<T> f) { return InvokeRequired ? (T)Invoke(f) : f(); }

        // ------------------------------------------------------------ reading the router

        bool Watching { get { return (Visible && WindowState != FormWindowState.Minimized) || (DateTime.UtcNow - phoneSeen).TotalSeconds < 20; } }
        /// While someone is on the router's own site, only reads that can't disturb a half-filled form are made.

        void Seen()
        {
            if (Watching) { hiddenAt = DateTime.MaxValue; tick = 0; page.Open(); Poll(); }
            else if (hiddenAt == DateTime.MaxValue) hiddenAt = DateTime.Now;
        }

        /// The router allows few sign-ins at a time, so the app signs out once nobody has looked for 5 minutes.
        void ReleaseSessionIfIdle()
        {
            if (Watching || changing || router == null || (hiddenAt != DateTime.MaxValue && (DateTime.Now - hiddenAt).TotalMinutes < 5)) return;
            active = false; var r = router; lastBytes = null; Task.Run(() => r.SignOut());
        }

        async void Poll()
        {
            if (router == null || polling) return;
            if (!Watching) { if (active) ReleaseSessionIfIdle(); return; }
            if (DateTime.Now < pauseUntil) return;
            polling = active = true;
            var r = router; bool full = tick++ % 5 == 0 || status == null;
            RouterStatus st = null; ulong[] bytes = null; RouterException error = null;
            try { await Task.Run(() => { if (full) st = r.ReadStatus(); bytes = r.ReadCounters(); }); }
            catch (RouterException ex) { error = ex; }
            catch (Exception ex) { Store.Log("Poll: " + ex); error = new RouterException(RouterError.Busy, "The router's reply didn't make sense."); }
            polling = false;
            if (IsDisposed || r != router) return;
            if (error != null) { ShowError(error); return; }
            message = null; restartUntil = DateTime.MinValue;
            if (bytes != null) Speed(bytes);
            if (st == null) return;
            status = st; statusAt = DateTime.Now;
            if (st.Devices != null) Apply(st.Devices.Select(d => new Found { Mac = d.Mac, Ip = d.Ip, HostName = d.Name, Port = d.Port, System = Guess.System(d.System), Online = d.Online }).ToList(), true);
        }

        /// Looks for a new version every 6 hours. It goes in by itself while nobody is using the app; otherwise the page offers it.
        async void Updates()
        {
            if (checking || exiting) return;
            if (updater.Ready && store.Settings.AutoUpdate && !Watching && !changing && DateTime.Now >= restartUntil) { InstallUpdate(); return; }
            if (DateTime.Now < updateAt) return;
            checking = true; updateAt = DateTime.Now.AddHours(6);
            await Task.Run(() => updater.Check());
            checking = false;
        }
        bool InstallUpdate()
        {
            store.Save(); if (!updater.Apply(!Visible)) { updater.Version = ""; return false; }
            BeginInvoke((Action)Quit); return true;
        }

        const string RestartText = "The router is restarting. This usually takes 2 to 4 minutes, and this page comes back by itself.";

        void ShowError(RouterException ex)
        {
            tick = 0; lastBytes = null;
            if (DateTime.Now < restartUntil) { pauseUntil = DateTime.Now.AddSeconds(8); message = RestartText; return; }
            switch (ex.Kind)
            {
                case RouterError.WrongPassword: router = null; status = null; message = "The router didn't accept the saved login. If the password was changed, enter the new one."; break;
                case RouterError.Unreachable: pauseUntil = DateTime.Now.AddSeconds(15); message = "Can't reach the router. Check that it is on and this PC is connected to it. Trying again by itself."; break;
                case RouterError.NotSupported: pauseUntil = DateTime.Now.AddMinutes(10); message = ex.Message + " The device list still works."; break;
                default: pauseUntil = DateTime.Now.AddSeconds(60); message = "The router is busy. Trying again in a minute."; break;
            }
        }

        void Speed(ulong[] now)
        {
            var t = DateTime.UtcNow;
            if (lastBytes != null && now[0] >= lastBytes[0] && now[1] >= lastBytes[1])
            {
                double sec = (t - lastBytesAt).TotalSeconds;
                if (sec < 0.8) return;
                bool still = now[0] == lastBytes[0] && now[1] == lastBytes[1];
                zeros = still ? zeros + 1 : 0;
                if (still && zeros < 2 && down >= 0) return;     // some firmware updates its counters slower than we read them
                down = (now[0] - lastBytes[0]) * 8 / sec / 1e6; up = (now[1] - lastBytes[1]) * 8 / sec / 1e6;
            }
            lastBytes = now; lastBytesAt = t;
        }

        static string Mbps(double v) { return v < 0 ? "" : v.ToString(v >= 100 ? "0" : "0.0", CultureInfo.InvariantCulture); }
        static string Span(long sec) { return sec >= 172800 ? sec / 86400 + " days" : sec >= 7200 ? sec / 3600 + " hours" : Math.Max(1, sec / 60) + " min"; }
        static string Ago(DateTime t) { return t.Date == DateTime.Today ? "at " + t.ToString("HH:mm") : t.Date == DateTime.Today.AddDays(-1) ? "yesterday" : t.ToString("d MMMM", CultureInfo.InvariantCulture); }

        // ------------------------------------------------------------ what the page asks for

        object IPhoneHost.PhoneState(bool pc)
        {
            return OnUi<object>(() =>
            {
                if (!pc) phoneSeen = DateTime.UtcNow;
                bool stale = (DateTime.Now - statusAt).TotalSeconds > 60; if (stale) { tick = 0; Poll(); }
                var s = stale ? null : status; object live = null;
                if (s != null)
                {
                    double p = s.RxPower ?? 0; bool any = s.RxPower.HasValue;
                    var on = new List<string>(); if (s.Wifi24 == true) on.Add("2.4"); if (s.Wifi5 == true) on.Add("5");
                    live = new
                    {
                        net = !s.WanKnown ? "Status unknown" : s.WanConnected ? "Connected" : "No internet", netInfo = s.WanConnected && s.WanUptime > 0 ? "For " + Span(s.WanUptime) : "", netBad = s.WanKnown && !s.WanConnected,
                        fibre = !any ? "" : p > -8 ? "Too strong" : p >= -24 ? "Good" : p >= -27 ? "Weak" : "Bad", fibreInfo = any ? p.ToString("0.0", CultureInfo.InvariantCulture) + " dBm" : "", fibreTone = !any || (p <= -8 && p >= -24) ? "" : p < -27 ? "bad" : "warn",
                        down = Mbps(down), up = Mbps(up), wifi = on.Count == 0 ? (s.Wifi24.HasValue || s.Wifi5.HasValue ? "Off" : "Not reported") : string.Join(" and ", on) + " GHz on", wifiNames = s.WifiNames
                    };
                }
                var ph = pc ? (object)new { on = store.Settings.Phone && server.LanAddress.Length > 0, address = server.LanAddress, pin = store.Settings.Phone ? server.Pin : "" } : null;
                return new
                {
                    pc, connected = router != null, model = status != null && status.Model.Length > 0 ? status.Model : router != null ? router.Model : "", host = store.Settings.RouterHost, message, live, phone = ph, scanned,
                    update = pc && updater.Ready ? new { version = updater.Version, notes = updater.Notes } : null,
                    devices = store.Devices.Values.OrderBy(d => d.DisplayName, StringComparer.CurrentCultureIgnoreCase).Select(d => new
                    {
                        mac = d.Mac, name = d.DisplayName, ip = d.Ip, port = d.Port, brand = d.BrandText, model = d.Model, system = d.System, online = d.Online, known = d.Known, watch = d.Watch, hidden = d.Phone,
                        seen = d.LastSeen.HasValue ? "Last seen " + Ago(d.LastSeen.Value) : "Not seen lately"
                    }).ToArray()
                };
            });
        }

        volatile bool changing;      // a router change is being made: no update or sign-out in the middle of it
        static HashSet<string> OwnMacs()
        {
            return new HashSet<string>(System.Net.NetworkInformation.NetworkInterface.GetAllNetworkInterfaces().Select(n => HuaweiRouter.NormalMac(n.GetPhysicalAddress().ToString())).Where(m => m.Length > 0));
        }

        /// Router settings on the page. Reading shows what the router has; everything else is one change the person confirmed.
        object IPhoneHost.RouterAction(string action, Func<string, string> arg)
        {
            var r = OnUi(() => { active = true; return router; });
            if (r == null) return new { error = "Connect the router first." };
            try
            {
                if (action == "read")
                {
                    var x = r.ReadSettings();
                    return OnUi<object>(() =>
                    {
                        var st = status; var facts = new List<string[]>(); Action<string, string> fact = (k, v) => { if (!string.IsNullOrEmpty(v)) facts.Add(new[] { k, v }); };
                        if (st != null)
                        {
                            fact("Model", st.Model); fact("Software", st.Firmware); fact("Internet address", st.WanIp); if (st.WanConnected && st.WanUptime > 0) fact("Online for", Span(st.WanUptime));
                            if (st.RxPower.HasValue) fact("Fibre signal", st.RxPower.Value.ToString("0.0", CultureInfo.InvariantCulture) + " dBm"); if (st.Cpu.HasValue) fact("Processor use", st.Cpu + "%"); if (st.Memory.HasValue) fact("Memory use", st.Memory + "%");
                        }
                        return new
                        {
                            networks = x.Networks.Select(w => new { id = w.Index, name = w.Name, password = w.Password, hidden = w.PasswordHidden, open = w.Open, band = w.Band, security = w.Security, on = w.On, problem = w.Problem }).ToArray(),
                            wifi24 = x.Wifi24, wifi5 = x.Wifi5, blockKnown = x.BlockingKnown, blockOff = x.Blocked.Count > 0 && !x.BlockingOn, allowOnly = x.BlockingOn && !x.BlockList,
                            blocked = x.Blocked.Select(b => { Device d; return new { mac = b.Mac, name = store.Devices.TryGetValue(b.Mac, out d) ? d.DisplayName : b.Name.Length > 0 ? b.Name : b.Mac }; }).ToArray(), facts = facts.ToArray()
                        };
                    });
                }
                changing = true;
                switch (action)
                {
                    case "wifi":
                    {
                        string name = arg("name"), pass = arg("password"), bad = HuaweiRouter.CheckWifi(name, pass); int id;
                        if (bad != null) return new { error = bad.Substring(bad.IndexOf(':') + 1), field = bad.Substring(0, bad.IndexOf(':')) };
                        if (!int.TryParse(arg("id"), out id)) return new { error = "That Wi-Fi network is no longer there." };
                        r.SetWifi(id, name, pass); break;
                    }
                    case "band": r.SetBand(arg("band") == "5", arg("on") == "True"); break;
                    case "block":
                    {
                        string mac = HuaweiRouter.NormalMac(arg("mac"));
                        if (OwnMacs().Contains(mac)) return new { error = "This is the PC Router Watch runs on. Blocking it would lock you out." };
                        string name = OnUi(() => { Device d; return store.Devices.TryGetValue(mac, out d) ? d.DisplayName : ""; });
                        r.Block(mac, name); break;
                    }
                    case "unblock": r.Unblock(HuaweiRouter.NormalMac(arg("mac"))); break;
                    default: return new { error = "Not allowed." };
                }
                OnUi<object>(() => { tick = 0; pauseUntil = DateTime.MinValue; Poll(); return null; });
                return new { ok = true };
            }
            catch (RouterException ex) { if (action != "read") Store.Log("Change " + action + ": " + ex.Message); return new { error = ex.Message }; }
            finally { changing = false; }
        }

        string IPhoneHost.PhoneAction(string action, string mac, string name)
        {
            if (action == "restart")
            {
                var r = OnUi(() => router); if (r == null) return "Connect the router first.";
                try { r.Restart(); } catch (RouterException ex) { return ex.Message; }
                return OnUi<string>(() =>
                {
                    restartUntil = DateTime.Now.AddMinutes(6); pauseUntil = DateTime.Now.AddSeconds(25); lastBytes = null; tick = 0; message = RestartText; return null;
                });
            }
            return OnUi<string>(() =>
            {
                Device d; if (!store.Devices.TryGetValue(mac, out d)) return "That device is no longer in the list.";
                switch (action)
                {
                    case "rename": if (name.Length == 0 || name.Length > 60) return "Enter a name up to 60 letters long."; d.Name = name; d.Known = true; break;
                    case "known": d.Known = true; break;
                    case "watch": d.Watch = true; break;
                    case "unwatch": d.Watch = false; break;
                    case "remove": store.Devices.Remove(mac); break;
                    default: return "Not allowed.";
                }
                store.Save(); TrayText(); return null;
            });
        }

        /// Only the page inside this PC's own window can reach these.
        object IPhoneHost.PcAction(string action, Func<string, string> arg)
        {
            var s = store.Settings;
            switch (action)
            {
                case "connect":
                {
                    string h = arg("host"), u = arg("user"), p = arg("pass");
                    if (!HuaweiRouter.IsPrivateAddress(h)) return new { error = "Enter a home address, such as 192.168.100.1.", field = "host" };
                    if (u.Length == 0) return new { error = "Enter the username.", field = "user" };
                    if (p.Length == 0) return new { error = "Enter the password.", field = "pass" };
                    var r = new HuaweiRouter(h, u, p); RouterStatus first;
                    var steps = new List<string>(); r.Trace = x => { lock (steps) if (steps.Count < 60) steps.Add("  " + x); };
                    try { first = r.ReadStatus(); }
                    catch (RouterException ex) { Store.Log("Connect: " + ex.Message + "\r\n" + string.Join("\r\n", steps)); return new { error = ex.Message, field = ex.Kind == RouterError.Unreachable ? "host" : "pass" }; }
                    Store.Log("Connected\r\n" + string.Join("\r\n", steps)); r.Trace = delegate { };
                    return OnUi<object>(() =>
                    {
                        var old = router; router = r; if (old != null) Task.Run(() => old.SignOut());
                        s.RouterHost = h; s.RouterUser = u; s.RouterSecret = Store.Protect(p); store.Save();
                        status = first; statusAt = DateTime.Now; message = null; lastBytes = null; down = up = -1; pauseUntil = DateTime.MinValue; tick = 0; Poll();
                        return new { ok = true };
                    });
                }
                case "forget":
                    return OnUi<object>(() =>
                    {
                        var old = router; router = null; status = null; message = null;
                        if (old != null) Task.Run(() => old.SignOut());
                        s.RouterUser = s.RouterSecret = ""; store.Save(); return new { ok = true };
                    });
                case "settings":
                    return OnUi<object>(() => new { host = s.RouterHost.Length > 0 ? s.RouterHost : Or(Scanner.Gateway(), "192.168.100.1"), user = Or(s.RouterUser, "root"), saved = s.RouterSecret.Length > 0, token = s.BotToken, chat = s.ChatId, popups = s.Popups, autoupdate = s.AutoUpdate, startup = Program.StartsWithWindows, version = Program.Version });
                case "save":
                    return OnUi<object>(() =>
                    {
                        s.BotToken = arg("token"); s.ChatId = arg("chat"); s.Popups = arg("popups") == "True"; s.AutoUpdate = arg("autoupdate") == "True"; bool want = arg("startup") == "True"; store.Save();
                        try { if (want != Program.StartsWithWindows) Program.StartsWithWindows = want; } catch (Exception ex) { Store.Log("Startup: " + ex.Message); return new { error = "Saved, but Windows didn't allow the start-up change." }; }
                        return new { ok = true };
                    });
                case "findchat":
                    try { string id = Telegram.FindChat(arg("token")); return id != null ? (object)new { chat = id } : new { error = "No message found. Send your bot a message in Telegram, then try again." }; }
                    catch (Exception) { return new { error = "Telegram didn't answer. Check the token and your internet." }; }
                case "test":
                    try { Telegram.Send(arg("token"), arg("chat"), "Router Watch is connected. New devices on your network will be reported here."); return new { ok = true }; }
                    catch (Exception) { return new { error = "Not sent. Press Start in your bot's chat, then try again." }; }
                case "checkupdate":
                {
                    string problem = updater.Check();
                    return problem != null ? (object)new { error = problem } : new { version = updater.Version };
                }
                case "update": return OnUi<object>(() => updater.Ready && InstallUpdate() ? (object)new { ok = true } : new { error = "The update couldn't be put in place. The version you have still works." });
                case "phoneon": return OnUi<object>(() => SetPhone(true, false) ? (object)new { ok = true } : new { error = "Phone access couldn't start. Check that this PC is on your home network, then try again." });
                case "phoneoff": return OnUi<object>(() => { SetPhone(false, false); return new { ok = true }; });
                case "newpin": return OnUi<object>(() => { SetPhone(true, true); return new { ok = true }; });
            }
            return new { error = "Not allowed." };
        }
        static string Or(string a, string b) { return a.Length > 0 ? a : b; }

        bool SetPhone(bool on, bool fresh)
        {
            var s = store.Settings; var p = Store.Unprotect(s.PhoneSecret).Split(':');
            if (fresh || p.Length != 2 || p[0].Length != 6) { p = new[] { PhoneServer.NewPin(), PhoneServer.RandomHex(32) }; s.PhoneSecret = Store.Protect(p[0] + ":" + p[1]); }
            server.SetPin(p[0], p[1]);
            bool ok = server.Lan(on); s.Phone = on; store.Save(); return ok;
        }

        // ------------------------------------------------------------ watching devices

        readonly Dictionary<string, DateTime> askedAt = new Dictionary<string, DateTime>();
        async void Scan()
        {
            if (scanning) return;
            scanning = true;
            // Devices with a name are asked again every 6 hours, the rest every 10 minutes: a phone only answers while it is awake.
            var asked = new HashSet<string>(store.Devices.Values.Where(d => { DateTime t; return askedAt.TryGetValue(d.Mac, out t) && DateTime.Now < t.AddMinutes(Guess.Empty(d.HostName) ? 10 : 360); }).Select(d => d.Mac));
            var needBrand = store.Devices.Values.Where(d => d.Brand.Length == 0).Select(d => d.Mac).Take(4).ToList();
            List<Found> found = null; var brands = new Dictionary<string, string>();
            try
            {
                await Task.Run(() =>
                {
                    found = Scanner.Scan(asked);
                    foreach (string mac in needBrand)
                    {
                        if (Scanner.IsPrivateMac(mac)) { brands[mac] = "Private address"; continue; }
                        brands[mac] = Scanner.LookUpBrand(mac); Thread.Sleep(1100);
                    }
                });
            }
            catch (Exception ex) { Store.Log("Scan: " + ex.Message); }
            scanning = false; scanned = true;
            if (IsDisposed) return;
            foreach (var b in brands) { Device d; if (b.Value.Length > 0 && store.Devices.TryGetValue(b.Key, out d)) d.Brand = b.Value; }
            if (found != null) { foreach (var f in found.Where(x => x.Online && !asked.Contains(x.Mac))) askedAt[f.Mac] = DateTime.Now; Apply(found, false); }
        }

        void Apply(List<Found> found, bool fromRouter)
        {
            var now = DateTime.Now; bool baseline = !store.BaselineDone;
            var fresh = new List<Device>(); var back = new List<Device>(); var gone = new List<Device>();
            foreach (var f in found)
            {
                Device d;
                if (!store.Devices.TryGetValue(f.Mac, out d))
                {
                    if (!f.Online) continue;
                    d = new Device { Mac = f.Mac, FirstSeen = now, Known = baseline || f.IsSelf || f.IsRouter };
                    if (f.IsSelf) d.Name = "This PC"; if (f.IsRouter) d.Name = "Router";
                    if (Scanner.IsPrivateMac(f.Mac)) d.Brand = "Private address";
                    store.Devices[f.Mac] = d; if (!d.Known) fresh.Add(d);
                }
                if (f.Ip.Length > 0) d.Ip = f.Ip;
                if (f.Port.Length > 0) d.Port = f.Port;
                if (!Guess.Empty(f.HostName) && (fromRouter || Guess.Empty(d.HostName))) d.HostName = f.HostName;
                if (f.Model.Length > 0) d.Model = f.Model; if (f.Maker.Length > 0) d.Told = f.Maker; if (f.System.Length > 0) d.System = f.System;
                if (f.Online)
                {
                    if (!d.Online && d.Watch && !fresh.Contains(d)) back.Add(d);
                    d.Online = true; d.LastSeen = now;
                }
            }
            foreach (var d in store.Devices.Values.Where(x => x.Online && (!x.LastSeen.HasValue || (now - x.LastSeen.Value).TotalMinutes >= store.Settings.OfflineMinutes)))
            { d.Online = false; if (d.Watch) gone.Add(d); }

            if (baseline && found.Count > 0) store.BaselineDone = true;
            string at = now.ToString("d MMM, HH:mm", CultureInfo.InvariantCulture);
            if (fresh.Count > 0)
            {
                string head = fresh.Count == 1 ? "New device on your network" : fresh.Count + " new devices on your network";
                Alert(head, string.Join("\n\n", fresh.Select(d => d.DisplayName + "\nBrand: " + d.BrandText + "\nIP: " + d.Ip + "\nMAC: " + d.Mac)) + "\n\n" + at, fresh[0].DisplayName + ", " + fresh[0].Ip);
            }
            foreach (var d in back) Alert(d.DisplayName + " is back online", at, d.Ip);
            foreach (var d in gone) Alert(d.DisplayName + " left the network", at, "Last seen at " + (d.LastSeen.HasValue ? d.LastSeen.Value.ToString("HH:mm") : "an earlier time"));
            store.Save(); TrayText();
        }

        void Alert(string head, string body, string shortBody)
        {
            Balloon(head, shortBody);
            var s = store.Settings; if (s.BotToken.Length == 0 || s.ChatId.Length == 0) return;
            string tok = s.BotToken, chat = s.ChatId;
            Task.Run(() => { try { Telegram.Send(tok, chat, head + "\n\n" + body); } catch (Exception ex) { Store.Log("Telegram: " + ex.Message); } });
        }

        // ------------------------------------------------------------ tray

        void TrayText()
        {
            int fresh = store.Devices.Values.Count(d => !d.Known), on = store.Devices.Values.Count(d => d.Online);
            tray.Text = fresh > 0 ? "Router Watch: " + fresh + " new" : "Router Watch: " + on + " online";
        }
        void BuildTray()
        {
            var m = new ContextMenuStrip { Font = Theme.Body, ShowImageMargin = false };
            Action<string, Action> add = (t, a) => { var i = m.Items.Add(t); i.ForeColor = Theme.Text; i.Click += delegate { a(); }; };
            add("Open Router Watch", Open); m.Items.Add(new ToolStripSeparator()); add("Exit", Quit);
            tray.ContextMenuStrip = m; tray.Icon = Program.AppIcon; tray.Text = "Router Watch"; tray.Visible = true;
            tray.MouseClick += (s, e) => { if (e.Button == MouseButtons.Left) Open(); };
            tray.BalloonTipClicked += delegate { Open(); };
        }
        void Balloon(string head, string body) { if (store.Settings.Popups && tray.Visible) tray.ShowBalloonTip(8000, head, body.Length == 0 ? " " : body, ToolTipIcon.None); }
        public void Open() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); }
#if TEST
        /// On real Windows: connects to the pretend router, opens Router settings, then loses its pass and must come back without a PIN.
        public async void ScreenTest()
        {
            Func<string, Task> run = async js => { await page.Ask(js); };
            try
            {
                await Task.Delay(14000);
                await run("api.pc('connect',{host:'" + Environment.GetEnvironmentVariable("ROUTERWATCH_TEST_SITE") + "',user:'root',pass:'right&pass+1'}).then(load)"); await Task.Delay(9000);
                await run("document.getElementById('site').click()"); await Task.Delay(9000);
                Store.Log("Settings screen: " + await page.Ask("document.getElementById('sheet').innerText.replace(/\\s+/g,' ').slice(0,400)"));
                page.Wipe(); await Task.Delay(9000);
                Store.Log("After losing its pass: " + await page.Ask("document.getElementById('lock').hidden?'open':'asks for a PIN'"));
            }
            catch (Exception ex) { Store.Log("Start: " + ex); }
            Quit();
        }
#endif
        public void Quit()
        {
            exiting = true; server.Stop(); poll.Stop(); scanTimer.Stop(); store.Save(); tray.Visible = false;
            var r = router; if (r != null) Task.Run(() => r.SignOut()).Wait(3000);
            Close(); Context.ExitThread();
        }
    }
}
