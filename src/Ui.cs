using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace RouterWatch
{
    /// One set of colours, type sizes and spacing for the whole app. Spacing is in steps of 4 and 8.
    static class Theme
    {
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attr, ref int value, int size);
        [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string id);

        public static bool Dark;
        public static float Scale = 1f;
        public static Color Canvas, Surface, Hover, Selected, Border, ControlBorder, Text, Muted, Accent, AccentHover, OnAccent, Good, Warn, Bad;
        public static Font Body, BodyStrong, Meta, Value, Title;

        public static int S(int px) { return (int)Math.Round(px * Scale); }
        static Color C(int rgb) { return Color.FromArgb(255, (rgb >> 16) & 255, (rgb >> 8) & 255, rgb & 255); }

        public static void Init(bool? forceDark)
        {
            try { SetProcessDPIAware(); } catch (Exception) { }
            using (var g = Graphics.FromHwnd(IntPtr.Zero)) Scale = Math.Max(1f, g.DpiX / 96f);
            Dark = forceDark ?? WindowsIsDark();
            if (Dark)
            {
                Canvas = C(0x16181C); Surface = C(0x24272C); Hover = C(0x2C3036); Selected = C(0x343A44); Border = C(0x2C2F35); ControlBorder = C(0x24272C);
                Text = C(0xEDEEF0); Muted = C(0x9BA1AA); Accent = C(0x4E8BFF); AccentHover = C(0x6A9DFF); OnAccent = Color.White; Good = Text; Warn = C(0xF59B47); Bad = C(0xFF6B63);
            }
            else
            {
                Canvas = C(0xF1F3F5); Surface = C(0xE3E8F0); Hover = C(0xDAE1EC); Selected = C(0xCDD7E6); Border = C(0xDFE3E8); ControlBorder = C(0xE3E8F0);
                Text = C(0x191919); Muted = C(0x6B6F76); Accent = C(0x0A59F7); AccentHover = C(0x0848CC); OnAccent = Color.White; Good = Text; Warn = C(0xD96A00); Bad = C(0xE02E2E);
            }
            string regular = Pick("Segoe UI", "Open Sans"), strong = Pick("Segoe UI Semibold", "Open Sans SemiBold", "Open Sans");
            Body = Make(regular, 14); BodyStrong = Make(strong, 14); Meta = Make(regular, 12); Value = Make(strong, 20); Title = Make(strong, 20);
        }

        static bool WindowsIsDark()
        {
            try
            {
                object v = Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", "AppsUseLightTheme", 1);
                return v is int && (int)v == 0;
            }
            catch (Exception) { return false; }
        }
        static string Pick(params string[] names)
        {
            var have = new HashSet<string>(FontFamily.Families.Select(f => f.Name));
            return names.FirstOrDefault(have.Contains) ?? SystemFonts.MessageBoxFont.FontFamily.Name;
        }
        static Font Make(string family, int px) { return new Font(family, px * Scale, FontStyle.Regular, GraphicsUnit.Pixel); }

        public static void Frame(Form f)
        {
            f.BackColor = Canvas; f.ForeColor = Text; f.Font = Body; f.Icon = Program.AppIcon;
            f.AutoScaleMode = AutoScaleMode.None;
            f.HandleCreated += delegate { int on = Dark ? 1 : 0, cap = Dark ? 0x3B2316 : 0xFBE4D5; try { DwmSetWindowAttribute(f.Handle, 20, ref on, 4); DwmSetWindowAttribute(f.Handle, 35, ref cap, 4); } catch (Exception) { } };
        }
        public static void DarkScroll(Control c)
        {
            if (Dark) c.HandleCreated += delegate { try { SetWindowTheme(c.Handle, "DarkMode_Explorer", null); } catch (Exception) { } };
        }

        public static GraphicsPath Round(Rectangle r, int radius)
        {
            int d = radius * 2; var p = new GraphicsPath();
            p.AddArc(r.X, r.Y, d, d, 180, 90); p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90); p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            p.CloseFigure(); return p;
        }
        public static void Draw(Graphics g, string s, Font f, Rectangle r, Color c, TextFormatFlags extra = TextFormatFlags.Default)
        {
            TextRenderer.DrawText(g, s, f, r, c, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.SingleLine | TextFormatFlags.NoPadding | extra);
        }
    }

    /// Button with hover, pressed, focus and busy states. Same corner radius everywhere.
    class ActionButton : Button
    {
        readonly bool primary;
        bool hover, down, busy;
        string idleText;
        public ActionButton(string text, bool primary = false)
        {
            this.primary = primary; Text = text; Font = primary ? Theme.BodyStrong : Theme.Body; Cursor = Cursors.Hand;
            SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
            Fit();
        }
        public void Fit() { Size = new Size(TextRenderer.MeasureText(Text, Font).Width + Theme.S(36), Theme.S(40)); }
        public void Busy(string busyText)
        {
            if (busyText != null) { if (!busy) idleText = Text; busy = true; Text = busyText; }
            else if (busy) { busy = false; Text = idleText; }
            Cursor = busy ? Cursors.WaitCursor : Cursors.Hand; Invalidate();
        }
        protected override void OnClick(EventArgs e) { if (!busy) base.OnClick(e); }
        protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
        protected override void OnMouseLeave(EventArgs e) { hover = down = false; Invalidate(); base.OnMouseLeave(e); }
        protected override void OnMouseDown(MouseEventArgs e) { down = true; Invalidate(); base.OnMouseDown(e); }
        protected override void OnMouseUp(MouseEventArgs e) { down = false; Invalidate(); base.OnMouseUp(e); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics; g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(Parent == null ? Theme.Canvas : Parent.BackColor);
            var r = new Rectangle(0, 0, Width - 1, Height - 1);
            Color fill = primary ? (hover || down || busy ? Theme.AccentHover : Theme.Accent) : (down ? Theme.Selected : hover ? Theme.Hover : Theme.Surface);
            using (var p = Theme.Round(r, r.Height / 2))
            using (var b = new SolidBrush(fill))
            using (var pen = new Pen(primary ? fill : Theme.ControlBorder))
            { g.FillPath(b, p); g.DrawPath(pen, p); }
            if (Focused && ShowFocusCues)
                using (var p = Theme.Round(Rectangle.Inflate(r, -Theme.S(3), -Theme.S(3)), r.Height / 2 - Theme.S(3)))
                using (var pen = new Pen(primary ? Theme.OnAccent : Theme.Accent, Theme.Scale)) g.DrawPath(pen, p);
            Theme.Draw(g, Text, Font, r, primary ? Theme.OnAccent : Theme.Text, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
    }

    class MenuColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground { get { return Theme.Surface; } }
        public override Color MenuItemSelected { get { return Theme.Selected; } }
        public override Color MenuItemSelectedGradientBegin { get { return Theme.Selected; } }
        public override Color MenuItemSelectedGradientEnd { get { return Theme.Selected; } }
        public override Color MenuItemBorder { get { return Theme.Selected; } }
        public override Color MenuBorder { get { return Theme.ControlBorder; } }
        public override Color ImageMarginGradientBegin { get { return Theme.Surface; } }
        public override Color ImageMarginGradientMiddle { get { return Theme.Surface; } }
        public override Color ImageMarginGradientEnd { get { return Theme.Surface; } }
        public override Color SeparatorDark { get { return Theme.Border; } }
        public override Color SeparatorLight { get { return Theme.Surface; } }
        public override Color CheckBackground { get { return Theme.Selected; } }
        public override Color CheckSelectedBackground { get { return Theme.Selected; } }
    }

    /// Base for the small windows: title-sized heading, content column, buttons bottom right.
    class SmallDialog : Form
    {
        protected int Y = Theme.S(24);
        protected readonly int W = Theme.S(432);
        public SmallDialog(string title)
        {
            Theme.Frame(this);
            Text = title; FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false; ShowInTaskbar = false;
            StartPosition = FormStartPosition.CenterParent;
        }
        protected T Put<T>(T c, int height, int gap = 16) where T : Control
        {
            c.SetBounds(Theme.S(24), Y, W, Theme.S(height)); Controls.Add(c); Y += Theme.S(height + gap); return c;
        }
        protected Label Para(string text, int lines, bool muted = true)
        {
            return Put(new Label { Text = text, ForeColor = muted ? Theme.Muted : Theme.Text, Font = Theme.Body, AutoSize = false }, lines * 21);
        }
        protected void Buttons(ActionButton primary, string cancelText = "Cancel")
        {
            var cancel = new ActionButton(cancelText) { DialogResult = DialogResult.Cancel };
            primary.Location = new Point(Theme.S(24) + W - primary.Width, Y + Theme.S(8));
            cancel.Location = new Point(primary.Left - Theme.S(8) - cancel.Width, primary.Top);
            Controls.Add(cancel); Controls.Add(primary);
            CancelButton = cancel;
            ClientSize = new Size(W + Theme.S(48), primary.Bottom + Theme.S(24));
        }
    }

    class ConfirmDialog : SmallDialog
    {
        public ConfirmDialog(string title, string consequence, int lines, string verb) : base(title)
        {
            Para(consequence, lines, false);
            var go = new ActionButton(verb, true) { DialogResult = DialogResult.OK };
            Buttons(go);
            Shown += delegate { ((Control)CancelButton).Focus(); };     // the safe choice has focus
        }
    }

}
