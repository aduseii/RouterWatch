using System;
using System.Diagnostics;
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
        readonly Label head = new Label(), note = new Label();
        readonly ActionButton go = new ActionButton("Open in browser", true);
        static Task<CoreWebView2Environment> env;
        WebView2 view; bool started;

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
                var v = new WebView2 { Dock = DockStyle.Fill, Visible = false, DefaultBackgroundColor = Theme.Canvas };
                Controls.Add(v);
                await v.EnsureCoreWebView2Async(await env);
                var c = v.CoreWebView2;
                c.Settings.IsPasswordAutosaveEnabled = false; c.Settings.AreDevToolsEnabled = false; c.Settings.IsStatusBarEnabled = false;
                c.NavigationStarting += (s, e) => { if (!Local(e.Uri)) { e.Cancel = true; Outside(e.Uri); } };
                c.NewWindowRequested += (s, e) => { e.Handled = true; if (!Local(e.Uri)) Outside(e.Uri); else if (PopUp != null) PopUp(e.Uri); else c.Navigate(e.Uri); };
                view = v; c.Navigate(Url()); v.Visible = true; v.BringToFront(); v.Focus();
            }
            catch (Exception ex)
            {
                env = null; Store.Log("Window: " + ex);
                if (IsDisposed) return;
                head.Text = "Opened in your browser"; note.Text = "This PC is missing the Windows part that shows pages inside an app, so Router Watch uses your browser instead."; go.Visible = true; PerformLayout();
                Outside(Url());
            }
        }
        static bool Local(string uri) { Uri u; return uri == "about:blank" || (Uri.TryCreate(uri, UriKind.Absolute, out u) && u.Host == "127.0.0.1" && (u.Port == PhoneServer.PagePort || u.Port == PhoneServer.RouterPort)); }
        static void Outside(string uri) { Uri u; if (Uri.TryCreate(uri, UriKind.Absolute, out u) && (u.Scheme == "http" || u.Scheme == "https")) try { if (Environment.OSVersion.Platform == PlatformID.Win32NT) Process.Start(u.AbsoluteUri); else Process.Start("/usr/bin/xdg-open", u.AbsoluteUri); } catch (Exception ex) { Store.Log("Browser: " + ex.Message); } }
    }

    /// The router's own website, already signed in. Nothing on it is clicked or changed by the app.
    class RouterWindow : Form
    {
        public RouterWindow(Func<string> url)
        {
            Theme.Frame(this); Text = "Router settings"; StartPosition = FormStartPosition.CenterScreen;
            ClientSize = new Size(Theme.S(1180), Theme.S(780)); MinimumSize = new Size(Theme.S(640), Theme.S(480));
            var w = new WebHost { Dock = DockStyle.Fill, Url = url }; Controls.Add(w); Shown += delegate { w.Open(); };
        }
    }
}
