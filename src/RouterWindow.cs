using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.WinForms;

namespace RouterWatch
{
    /// Shows one of the app's own local addresses. If Windows' built-in browser part is missing, the same page opens in the normal browser.
    class WebHost : Panel
    {
        public Func<string> Url; public Action<string> PopUp;
        public string Address = "";                     // the router's address, when this shows its website
        public Func<CoreWebView2, Task> Prepare;       // runs before the first page
        readonly Label head = new Label(), note = new Label();
        readonly ActionButton go = new ActionButton("Open in browser", true);
        static Task<CoreWebView2Environment> env;
        WebView2 view; bool started; DateTime passAt = DateTime.MinValue;

        public WebHost()
        {
            BackColor = Theme.Canvas; head.Font = Theme.Title; note.Font = Theme.Body; note.ForeColor = Theme.Muted; head.AutoSize = note.AutoSize = false;
            head.TextAlign = note.TextAlign = ContentAlignment.MiddleCenter;
            Controls.AddRange(new Control[] { head, note, go }); go.Visible = false;
            go.Click += delegate { Outside(Url()); };
        }
        protected override void OnLayout(LayoutEventArgs e)
        {
            base.OnLayout(e); int y = Height / 2 - Theme.S(80), w = Math.Min(Theme.S(480), Width - Theme.S(48)), x = (Width - w) / 2;
            head.SetBounds(x, y, w, Theme.S(32)); note.SetBounds(x, y + Theme.S(40), w, Theme.S(48)); go.Location = new Point((Width - go.Width) / 2, y + Theme.S(104));
        }
        public void Fail(string title, string text) { started = true; head.Text = title; note.Text = text; go.Visible = false; if (view != null) view.Visible = false; }

        public void Recover() { started = false; head.Text = note.Text = ""; go.Visible = false; }

        public async void Open()
        {
            if (started || Url == null) return;
            started = true;
            try
            {
                if (env == null) env = CoreWebView2Environment.CreateAsync(null, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RouterWatch", "WebView"), null);
                var v = new WebView2 { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = Address.Length > 0 ? Color.White : Theme.Canvas };
                Controls.Add(v);
                await v.EnsureCoreWebView2Async(await env);
                var c = v.CoreWebView2;
                c.Settings.IsPasswordAutosaveEnabled = false; c.Settings.AreDevToolsEnabled = false; c.Settings.IsStatusBarEnabled = false;
                c.NavigationStarting += (s, e) => { if (!Mine(e.Uri)) { e.Cancel = true; Outside(e.Uri); } };
                c.NewWindowRequested += (s, e) => { e.Handled = true; if (!Mine(e.Uri)) Outside(e.Uri); else if (PopUp != null) PopUp(e.Uri); else c.Navigate(e.Uri); };
                // This window never needs a PIN. If its pass is gone or refused, it simply gets a new one.
                c.WebResourceResponseReceived += (s, e) =>
                {
                    if (Address.Length > 0 || e.Response.StatusCode != 401 || !Local(e.Request.Uri) || (DateTime.UtcNow - passAt).TotalSeconds < 5) return;
                    passAt = DateTime.UtcNow; BeginInvoke((Action)(() => { if (!IsDisposed) c.Navigate(Url()); }));
                };
                view = v; if (Prepare != null) { await Prepare(c); if (IsDisposed) return; }
                c.Navigate(Address.Length > 0 ? "http://" + Address + "/index.asp" : Url()); v.Visible = true; v.BringToFront(); v.Focus();
            }
            catch (RouterException ex) { if (!IsDisposed) { Fail("The router didn't open", ex.Message + " Close this window and try again."); PerformLayout(); } }
            catch (Exception ex)
            {
                env = null; Store.Log("Window: " + ex);
                if (IsDisposed) return;
                head.Text = "Opened in your browser"; note.Text = "This PC is missing the Windows part that shows pages inside an app, so Router Watch uses your browser instead."; go.Visible = true; PerformLayout();
                Outside(Url());
            }
        }
#if TEST
        public void Wipe() { view.CoreWebView2.CookieManager.DeleteAllCookies(); }
        public Task<string> Ask(string js) { return view.CoreWebView2.ExecuteScriptAsync(js); }
#endif
        bool Mine(string uri) { Uri u; return Local(uri) || (Address.Length > 0 && Uri.TryCreate(uri, UriKind.Absolute, out u) && u.Host == Address.Split(':')[0]); }
        public void Say(string title) { head.Text = title; }
        static bool Local(string uri) { Uri u; return uri == "about:blank" || (Uri.TryCreate(uri, UriKind.Absolute, out u) && u.Host == "127.0.0.1" && (u.Port == PhoneServer.PagePort || u.Port == PhoneServer.RouterPort)); }
        static void Outside(string uri) { Uri u; if (Uri.TryCreate(uri, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https")) try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) Process.Start(u.AbsoluteUri); else Process.Start("/usr/bin/xdg-open", u.AbsoluteUri); } catch (Exception ex) { Store.Log("Browser: " + ex.Message); } }
    }

    /// The router's own website, already signed in. The window goes straight to the router with the app's session,
    /// so every page and frame works as in a normal browser. Nothing on it is clicked or changed by the app.
    class RouterWindow : Form
    {
        readonly HuaweiRouter router; readonly WebHost web; CoreWebView2 core;
        bool leaving; int renewed, logged;

        public RouterWindow(HuaweiRouter router, Func<string> fallback)
        {
            this.router = router;
            Theme.Frame(this); Text = "Router settings"; StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.S(1180), Theme.S(780)); MinimumSize = new Size(Theme.S(640), Theme.S(480));
            web = new WebHost { Dock = DockStyle.Fill, Url = fallback, Address = router.Host, Prepare = Prepare }; Controls.Add(web);
            Shown += delegate { web.Say("Signing in..."); web.Open(); };
            FormClosing += delegate { ForgetSession(); };
        }

        async Task Prepare(CoreWebView2 c)
        {
            core = c; c.Settings.UserAgent = HuaweiRouter.Agent;
            await c.AddScriptToExecuteOnDocumentCreatedAsync(Listen);
            await GiveSession();
            c.FrameNavigationCompleted += (s, e) => { if (!e.IsSuccess && logged++ < 40) Store.Log("Site: an inner page didn't open, " + e.WebErrorStatus); };
            c.NavigationStarting += (s, e) => { if (e.Uri.IndexOf("logout", StringComparison.OrdinalIgnoreCase) >= 0) leaving = true; };
            c.WebResourceResponseReceived += (s, e) =>
            {
                try { if (e.Response.StatusCode >= 400 && logged++ < 40) Store.Log("Site: " + e.Response.StatusCode + " " + new Uri(e.Request.Uri).AbsolutePath); } catch (Exception) { }
            };
            c.NavigationCompleted += async (s, e) =>
            {
                try
                {
                    string r = await c.ExecuteScriptAsync("document.getElementById('txt_Username')?1:0");
                    if (r != "1") { CheckLater(c); return; }
                    if (leaving) { router.SignedOutThere(); Close(); return; }                       // they pressed Logout
                    if (++renewed > 3) return;                                                      // then their own sign-in form stays
                    router.SignedOutThere(); await GiveSession(); if (!IsDisposed) c.Navigate("http://" + router.Host + "/index.asp");
                }
                catch (Exception ex) { Store.Log("Site: " + ex.Message); }
            };
        }

        /// Only the router's cookies. The app's own window shares this cookie store and keeps its pass there.
        readonly HashSet<string> given = new HashSet<string> { "Cookie", "CookieHttp" };
        void ForgetSession()
        {
            try { if (core != null) foreach (string name in given) core.CookieManager.DeleteCookiesWithDomainAndPath(name, router.Host.Split(':')[0], "/"); } catch (Exception) { }
        }

        // Notes what goes wrong inside the router's pages, for the log: script errors and whether its inner pages are showing.
        // Addresses, sizes and error texts only; never what a page says.
        const string Listen = "addEventListener('error',function(e){try{var t=top;(t.__rw=t.__rw||[]).length<15&&t.__rw.push((e.message||('could not load '+(e.target&&(e.target.src||e.target.href)||''))).slice(0,140)+' @'+(e.filename||location.pathname).split('?')[0].split('/').pop()+':'+(e.lineno||0))}catch(x){}},true)";
        const string Inspect = "JSON.stringify({v:document.readyState,cookie:document.cookie.split(';').map(function(c){return c.split('=')[0].trim()}),size:[innerWidth,innerHeight],errors:window.__rw||[],frames:[].slice.call(document.querySelectorAll('iframe,frame')).map(function(f){var o={id:f.id,src:(f.getAttribute('src')||'').split('?')[0],w:f.offsetWidth,h:f.offsetHeight,shown:getComputedStyle(f).visibility+' '+getComputedStyle(f).display};try{var d=f.contentDocument;o.at=d.location.pathname;o.state=d.readyState;o.letters=d.body?d.body.innerText.length:-1;o.tall=d.body?d.body.scrollHeight:-1}catch(x){o.blocked=1}return o})})";
        bool checking;
        async void CheckLater(CoreWebView2 c)
        {
            if (checking) return; checking = true;
            try { await Task.Delay(9000); if (!IsDisposed) Store.Log("Site check " + Program.Version + ": " + await c.ExecuteScriptAsync(Inspect)); }
            catch (Exception ex) { if (!IsDisposed) Store.Log("Site check: " + ex.Message); }
            checking = false;
        }

        async Task GiveSession()
        {
            var cookies = await Task.Run(() => router.SessionCookies());
            if (IsDisposed) return;
            ForgetSession();
            given.UnionWith(cookies.Keys);
            foreach (var k in cookies) core.CookieManager.AddOrUpdateCookie(core.CookieManager.CreateCookie(k.Key, k.Value, router.Host.Split(':')[0], "/"));
        }

#if TEST
        /// For the test on real Windows: what the page and its frame really show.
        public async Task<string> Look()
        {
            return core == null ? "no window" : await core.ExecuteScriptAsync("location.pathname+' | '+document.body.innerText.slice(0,60)+' | '+(document.querySelector('iframe')?document.querySelector('iframe').contentDocument.body.innerText:'no frame')");
        }
#endif
    }
}
