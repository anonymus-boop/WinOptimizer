using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Win32;

public class MainForm : Form
{
    internal static readonly Color Bg = Color.FromArgb(12, 12, 12), Side = Color.FromArgb(20, 20, 20),
        Card = Color.FromArgb(28, 28, 28), CardHover = Color.FromArgb(38, 38, 38),
        Fg = Color.FromArgb(240, 240, 240), Muted = Color.FromArgb(160, 160, 160),
        Accent = Color.FromArgb(225, 225, 225), AccentHot = Color.White, Off = Color.FromArgb(64, 64, 64);
    const string AllGroups = "All tweaks";
    public const string CheckGroup = "PC check", PingGroup = "Ping test";
    const TextFormatFlags TextFlags = TextFormatFlags.NoPrefix | TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis;

    readonly HashSet<Tweak> chosen = new HashSet<Tweak>();
    readonly HashSet<Tweak> active = new HashSet<Tweak>();   // already on, on this PC
    readonly RowList list = new RowList();
    readonly TextBox log = new TextBox();
    readonly Label title = new Label(), count = new Label(), status = new Label();
    readonly LinkLabel tagline = new LinkLabel();
    readonly List<Nav> navs = new List<Nav>();
    readonly List<Control> inputs = new List<Control>();
    readonly Font nameFont = new Font("Segoe UI Semibold", 10.5f), badgeFont = new Font("Segoe UI", 7f, FontStyle.Bold);
    readonly float scale;
    int hover = -1, lookToken, badgeLimit;   // lookToken: newest PC check or ping test, so older results are dropped
    string tipText;
    readonly Dictionary<int, float> glow = new Dictionary<int, float>();   // hover fade per row, 0 to 1
    readonly Timer fade = new Timer { Interval = 16 };
    readonly ToolTip tip = new ToolTip { OwnerDraw = true, InitialDelay = 400, ReshowDelay = 100, AutoPopDelay = 15000 };

    internal static Size Fit(Size wanted, Rectangle area, int margin)
    {
        return new Size(Math.Min(wanted.Width, area.Width - margin), Math.Min(wanted.Height, area.Height - margin));
    }

    internal int P(int px) { return (int)Math.Round(px * scale); }   // DPI-scale a 96-dpi pixel size

    public MainForm()
    {
        using (var g = CreateGraphics()) scale = g.DpiX / 96f;
        Text = "WinOptimizer";
        Font = new Font("Segoe UI", 9.5f);
        BackColor = Bg;
        ForeColor = Fg;
        var area = Screen.FromPoint(Cursor.Position).WorkingArea;   // on a small screen the window must not run off the edge
        ClientSize = Fit(new Size(P(1120), P(740)), area, P(60));
        MinimumSize = new Size(Math.Min(P(900), area.Width), Math.Min(P(700), area.Height));   // tall enough that the sidebar needs no scrollbar
        StartPosition = FormStartPosition.CenterScreen;
        Icon = new Icon(typeof(MainForm).Assembly.GetManifestResourceStream("app.ico"));

        // ----- main area: header, tweak list, log, buttons -----
        var main = new Panel { Dock = DockStyle.Fill, BackColor = Bg, Padding = new Padding(P(24), P(18), P(24), P(14)) };

        list.DrawMode = DrawMode.OwnerDrawFixed;
        list.ItemHeight = P(64);
        list.BorderStyle = BorderStyle.None;
        list.BackColor = Bg;
        list.IntegralHeight = false;
        list.Dock = DockStyle.Fill;
        list.DrawItem += delegate(object o, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Bounds.Width <= 0) return;
            // Draw off-screen, then show the finished row at once, so it never flashes.
            using (var row = new Bitmap(e.Bounds.Width, e.Bounds.Height, PixelFormat.Format32bppRgb))
            {
                using (var g = Graphics.FromImage(row)) DrawRow(g, e, new Rectangle(0, 0, row.Width, row.Height));
                e.Graphics.DrawImage(row, e.Bounds);
            }
        };
        list.MouseDown += delegate(object o, MouseEventArgs e) { int i = RowAt(e.Location); if (i >= 0 && e.Button == MouseButtons.Left) Toggle(i); };
        list.MouseMove += delegate(object o, MouseEventArgs e) { SetHover(RowAt(e.Location)); };
        list.MouseLeave += delegate { SetHover(-1); };
        list.KeyDown += delegate(object o, KeyEventArgs e) { if ((e.KeyCode == Keys.Space || e.KeyCode == Keys.Enter) && list.SelectedIndex >= 0) { Toggle(list.SelectedIndex); e.Handled = true; } };
        list.HandleCreated += delegate { SetWindowTheme(list.Handle, "DarkMode_Explorer", null); };
        list.AccessibleName = "Tweaks";
        inputs.Add(list);

        fade.Tick += FadeStep;
        Disposed += delegate { fade.Dispose(); tip.Dispose(); };
        tip.Popup += delegate(object o, PopupEventArgs e)
        {
            var size = TextRenderer.MeasureText(tipText ?? "", Font, new Size(P(420), 0), TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
            e.ToolTipSize = new Size(size.Width + P(24), size.Height + P(16));
        };
        tip.Draw += delegate(object o, DrawToolTipEventArgs e)
        {
            using (var b = new SolidBrush(CardHover)) e.Graphics.FillRectangle(b, e.Bounds);
            using (var pen = new Pen(Off)) e.Graphics.DrawRectangle(pen, 0, 0, e.Bounds.Width - 1, e.Bounds.Height - 1);
            TextRenderer.DrawText(e.Graphics, e.ToolTipText, Font, new Rectangle(P(12), P(8), e.Bounds.Width - P(24), e.Bounds.Height - P(16)), Fg, TextFormatFlags.NoPrefix | TextFormatFlags.WordBreak);
        };

        log.Multiline = true;
        log.ReadOnly = true;
        log.ScrollBars = ScrollBars.Vertical;
        log.BorderStyle = BorderStyle.None;
        log.BackColor = Side;
        log.ForeColor = Muted;
        log.Font = new Font("Consolas", 9f);
        log.Dock = DockStyle.Fill;
        log.Text = "Results appear here after you click Apply or Undo.\r\n";
        log.HandleCreated += delegate { SetWindowTheme(log.Handle, "DarkMode_Explorer", null); };
        var logWrap = new Panel { Dock = DockStyle.Bottom, Height = P(120), Padding = new Padding(0, P(12), 0, 0), BackColor = Bg };
        var logInner = new Panel { Dock = DockStyle.Fill, BackColor = Side, Padding = new Padding(P(10), P(8), P(4), P(8)) };
        logInner.Controls.Add(log);
        logWrap.Controls.Add(logInner);

        var footer = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = P(58), Padding = new Padding(0, P(14), 0, 0), BackColor = Bg, WrapContents = false };
        footer.Controls.Add(Btn("Apply selected", true, delegate { Run(true); }));
        footer.Controls.Add(Btn("Undo selected", false, delegate { Run(false); }));
        footer.Controls.Add(Btn("Select recommended", false, delegate { SelectRecommended(); }));
        footer.Controls.Add(Btn("Select none", false, delegate { chosen.Clear(); Changed(); }));
        status.AutoSize = true;
        status.ForeColor = Muted;
        status.UseMnemonic = false;
        status.Margin = new Padding(P(8), P(10), 0, 0);
        footer.Controls.Add(status);

        var header = new Panel { Dock = DockStyle.Top, Height = P(74), BackColor = Bg };
        title.Font = new Font("Segoe UI Semibold", 18f);
        title.ForeColor = Fg;
        title.UseMnemonic = false;
        title.Dock = DockStyle.Top;
        title.Height = P(40);
        count.ForeColor = Muted;
        count.UseMnemonic = false;
        count.Dock = DockStyle.Top;
        count.Height = P(26);
        header.Controls.Add(count);
        header.Controls.Add(title);

        // WinForms docks the first-added control last, so Fill goes first.
        main.Controls.Add(list);
        main.Controls.Add(logWrap);
        main.Controls.Add(footer);
        main.Controls.Add(header);

        // ----- sidebar: brand, categories, extra actions -----
        var side = new Panel { Dock = DockStyle.Left, Width = P(240), BackColor = Side, Padding = new Padding(P(14), P(18), P(14), P(14)) };
        var navPanel = new FlowLayoutPanel { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Side, AutoScroll = true };
        var groups = new List<string> { CheckGroup, PingGroup, AllGroups };
        foreach (var t in Tweaks.All) if (!groups.Contains(t.Group)) groups.Add(t.Group);
        foreach (var g in groups) { var n = new Nav(g, this); navs.Add(n); inputs.Add(n); navPanel.Controls.Add(n); }
        navPanel.AutoScroll = false;   // the usual way to get only an up-and-down scrollbar: switch off the sideways one, then back on
        navPanel.HorizontalScroll.Enabled = false;
        navPanel.HorizontalScroll.Visible = false;
        navPanel.HorizontalScroll.Maximum = 0;
        navPanel.AutoScroll = true;
        navPanel.ClientSizeChanged += delegate { foreach (var n in navs) n.Width = navPanel.ClientSize.Width; };   // a scrollbar must not add a sideways one

        var extras = new FlowLayoutPanel { Dock = DockStyle.Bottom, Height = P(152), FlowDirection = FlowDirection.TopDown, WrapContents = false, BackColor = Side };
        foreach (var b in new[] {
            Btn("Game Boost...", false, delegate { using (var d = new GameBoost(this)) if (d.ShowDialog(this) == DialogResult.OK) Log(d.Result); }),
            Btn("Set game GPU...", false, delegate { SetGameGpu(); }),
            Btn("Startup apps...", false, delegate { Process.Start("ms-settings:startupapps"); }),
            Btn("Restart PC", false, delegate
            {
                if (MessageBox.Show(this, "Restart now? Save your work first.", "WinOptimizer", MessageBoxButtons.YesNo) == DialogResult.Yes)
                    Process.Start(new ProcessStartInfo("shutdown", "/r /t 0") { CreateNoWindow = true, UseShellExecute = false });
            }) })
        {
            b.AutoSize = false;
            b.MinimumSize = Size.Empty;   // MakeButton asks for 38 px, which would beat the 34 px these need to fit
            b.Size = new Size(P(212), P(34));
            b.TextAlign = ContentAlignment.MiddleLeft;
            b.Margin = new Padding(0, 0, 0, P(4));
            extras.Controls.Add(b);
        }

        tagline.Text = "Gaming & speed tweaks";
        tagline.UseMnemonic = false;
        tagline.LinkArea = new LinkArea(0, 0);   // becomes a link when there is an update
        tagline.ForeColor = Muted;
        tagline.LinkColor = tagline.ActiveLinkColor = Color.FromArgb(255, 176, 64);
        tagline.Dock = DockStyle.Top;
        tagline.Height = P(28);
        tagline.LinkClicked += delegate { Process.Start("explorer.exe", Updates.Page); };   // through Explorer, so the browser does not get this app's admin rights
        var brand = new Label { Text = "WinOptimizer", Font = new Font("Segoe UI Semibold", 16f), ForeColor = Fg, Dock = DockStyle.Top, Height = P(36) };
        side.Controls.Add(navPanel);
        side.Controls.Add(extras);
        side.Controls.Add(tagline);
        side.Controls.Add(brand);

        Controls.Add(main);
        Controls.Add(side);
        ShowGroup(AllGroups);
        SelectRecommended();
    }

    protected override async void OnShown(EventArgs e)
    {
        base.OnShown(e);
        FindActive();
        var update = await Task.Run(new Func<Version>(Updates.Find));
        if (update == null) return;
        tagline.Text = "Update available: v" + update;
        tagline.LinkArea = new LinkArea(0, tagline.Text.Length);
    }

    async void FindActive()
    {
        try
        {
            await Task.Run(delegate
            {
                Backup.ForgetApps();
                foreach (var t in Tweaks.All.OrderBy(t => t.Package != null || t.Name.StartsWith("Cloudflare")))   // the slow ones last
                {
                    var tweak = t;
                    bool on = Backup.IsOn(t);
                    Ui(delegate { if (on ? active.Add(tweak) : active.Remove(tweak)) list.Invalidate(); });
                }
            });
        }
        catch (Exception ex) { Log("Could not check which tweaks are already on: " + ex.Message); }   // only the ON tags are missing
    }

    // Removing apps is never preselected: only on the Remove apps page does this tick the rarely used ones.
    void SelectRecommended()
    {
        chosen.Clear();
        foreach (var t in Tweaks.All) if (t.Recommended && (t.Package == null || title.Text == t.Group)) chosen.Add(t);
        Changed();
    }

    // ---------- list ----------
    public void ShowGroup(string group)
    {
        title.Text = group;
        list.BeginUpdate();
        list.Items.Clear();
        foreach (var t in Tweaks.All) if (group == AllGroups || t.Group == group) list.Items.Add(t);
        list.EndUpdate();
        hover = -1;
        glow.Clear();
        lookToken++;
        list.Placeholder = "";
        foreach (var n in navs) { n.Selected = n.Group == group; n.Invalidate(); }
        Changed();
        if (group == CheckGroup) ShowFindings(PcCheck.Run, "Checking your PC...");
        if (group == PingGroup) ShowFindings(PingTest.Run, "Testing your connection, takes a few seconds...");
    }

    async void ShowFindings(Func<List<Finding>> look, string busy)
    {
        int me = ++lookToken;
        var page = title.Text;
        count.Text = busy;
        list.Placeholder = busy;
        list.Invalidate();
        List<Finding> found;
        bool failed = false;
        try { found = await Task.Run(look); }
        catch (Exception ex)
        {
            failed = true;
            found = new List<Finding> { new Finding(Level.Info, page, "Could not run: " + ex.GetBaseException().Message.Trim()) };
        }
        if (me != lookToken) return;   // the user moved on, or ran it again
        list.Placeholder = "";
        list.Items.Clear();
        foreach (var f in found) list.Items.Add(f);
        if (failed) { count.Text = "Something went wrong. Click " + page + " to try again."; return; }
        if (page == PingGroup) { count.Text = "Lower is better. Jitter is how much your ping jumps around. Click Ping test to run it again."; return; }
        int fix = found.Count(f => f.Level == Level.Fix);
        count.Text = fix == 0 ? "No problems found." : fix + (fix == 1 ? " thing" : " things") + " to fix. This can help more than all the tweaks.";
    }

    // Same setting as Settings > System > Display > Graphics.
    void SetGameGpu()
    {
        using (var d = new OpenFileDialog { Title = "Choose the game's .exe (not its launcher)", Filter = "Programs (*.exe)|*.exe" })
        {
            if (d.ShowDialog(this) != DialogResult.OK) return;
            using (var k = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\DirectX\UserGpuPreferences"))
            {
                string old = k.GetValue(d.FileName) as string, game = Path.GetFileName(d.FileName);
                bool on = (old ?? "").Contains("GpuPreference=2;");
                if (on && MessageBox.Show(this, game + " already uses the most powerful GPU. Let Windows choose again?", "WinOptimizer", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                string now = Tweaks.DirectXSetting(old, "GpuPreference", on ? null : "2");
                if (now == "") k.DeleteValue(d.FileName, false); else k.SetValue(d.FileName, now);
                Log(game + (on ? ": Windows chooses the GPU again." : ": will use the most powerful GPU (if the PC has two), and Automatic power now counts it as a game. Restart the game."));
            }
        }
    }

    void Changed()
    {
        count.Text = chosen.Count + " of " + Tweaks.All.Length + " selected   ·   a System Restore point is tried first   ·   settings can be undone, cleanup can't";
        foreach (var n in navs) n.Invalidate();
        list.Invalidate();
    }

    string CountText(string group)
    {
        if (group == CheckGroup || group == PingGroup) return "";
        int on = 0, all = 0;
        foreach (var t in Tweaks.All) if (group == AllGroups || t.Group == group) { all++; if (chosen.Contains(t)) on++; }
        return on + "/" + all;
    }

    int RowAt(Point p)
    {
        int i = list.IndexFromPoint(p);
        return i >= 0 && list.GetItemRectangle(i).Contains(p) ? i : -1;
    }

    void Toggle(int i)
    {
        var t = list.Items[i] as Tweak;
        if (t == null) return;   // PC check and ping test rows have no switch
        if (!chosen.Remove(t)) chosen.Add(t);
        Changed();
    }

    void SetHover(int i)
    {
        if (i == hover) return;
        hover = i;
        if (i >= 0 && !glow.ContainsKey(i)) glow[i] = 0f;
        fade.Start();
        var text = i >= 0 ? Truncated(i) : null;
        if (text != tipText) { tipText = text; tip.Hide(list); tip.SetToolTip(list, text); }
    }

    // Fades the hovered row in and the one the mouse left out, about 100 ms. Each row is painted whole, so it does not flicker.
    void FadeStep(object sender, EventArgs e)
    {
        bool moving = false;
        foreach (var i in glow.Keys.ToList())
        {
            float target = i == hover ? 1f : 0f, now = glow[i];
            now = Math.Abs(target - now) <= 0.25f ? target : now + (target > now ? 0.25f : -0.25f);
            if (now == 0f) glow.Remove(i); else { glow[i] = now; moving |= now != target; }
            if (i < list.Items.Count) list.Invalidate(list.GetItemRectangle(i));
        }
        if (!moving) fade.Stop();
    }

    float Glow(int i) { float v; return glow.TryGetValue(i, out v) ? v : 0f; }

    static Color Mix(Color a, Color b, float t)
    {
        return Color.FromArgb(a.R + (int)((b.R - a.R) * t), a.G + (int)((b.G - a.G) * t), a.B + (int)((b.B - a.B) * t));
    }

    // The whole description of a row that is too narrow to show it all, else null (then there is no tooltip).
    string Truncated(int i)
    {
        var t = list.Items[i] as Tweak;
        var f = list.Items[i] as Finding;
        string desc = t != null ? t.Desc : f != null ? f.Desc : null;
        return desc != null && TextRenderer.MeasureText(desc, Font, Size.Empty, TextFormatFlags.NoPrefix).Width > list.ClientSize.Width - P(102) ? desc : null;
    }

    void DrawRow(Graphics g, DrawItemEventArgs e, Rectangle row)
    {
        var t = list.Items[e.Index] as Tweak;
        var f = list.Items[e.Index] as Finding;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.Clear(Bg);

        var card = new Rectangle(row.X, row.Y + P(3), row.Width - P(6), row.Height - P(6));
        badgeLimit = card.Right - P(14);
        using (var path = Round(card, P(10)))
        {
            using (var b = new SolidBrush(Mix(Card, CardHover, Glow(e.Index)))) g.FillPath(b, path);
            if (list.Focused && e.Index == list.SelectedIndex && (e.State & DrawItemState.NoFocusRect) == 0)   // focus ring, for keyboard users only
                using (var pen = new Pen(Color.FromArgb(150, Accent), P(1))) g.DrawPath(pen, path);
        }

        var sw = new Rectangle(card.X + P(18), card.Y + (card.Height - P(22)) / 2, P(42), P(22));
        Color mark = f == null ? Accent : f.Level == Level.Fix ? Color.FromArgb(255, 176, 64) : f.Level == Level.Ok ? Color.FromArgb(72, 199, 142) : Muted;
        if (t != null)
        {
            bool on = chosen.Contains(t);
            using (var path = Round(sw, P(11))) using (var b = new SolidBrush(on ? Accent : Off)) g.FillPath(b, path);
            int k = P(16);
            using (var b = new SolidBrush(on ? Bg : Color.FromArgb(170, 170, 170)))
                g.FillEllipse(b, on ? sw.Right - k - P(3) : sw.X + P(3), sw.Y + P(3), k, k);
        }
        else using (var b = new SolidBrush(mark)) g.FillEllipse(b, sw.X + P(13), sw.Y + P(3), P(16), P(16));

        string name = t != null ? t.Name : f.Name, desc = t != null ? t.Desc : f.Desc;
        int x = sw.Right + P(18), w = card.Right - x - P(18);
        int nameW = Math.Min(w, TextRenderer.MeasureText(g, name, nameFont, Size.Empty, TextFormatFlags.NoPrefix).Width);
        TextRenderer.DrawText(g, name, nameFont, new Rectangle(x, card.Y + P(8), w, P(24)), Fg, TextFlags);
        TextRenderer.DrawText(g, desc, Font, new Rectangle(x, card.Y + P(32), w, P(22)), Muted, TextFlags);

        int bx = x + nameW + P(8);
        if (f != null) { Badge(g, f.Level == Level.Fix ? "FIX THIS" : f.Level == Level.Ok ? "OK" : "INFO", bx, card.Y + P(12), Color.FromArgb(46, 46, 46), mark); return; }
        if (active.Contains(t)) bx = Badge(g, t.Package == null ? "ON" : "NOT INSTALLED", bx, card.Y + P(12), Color.FromArgb(46, 46, 46), Color.FromArgb(72, 199, 142));
        if (t.Recommended) bx = Badge(g, t.Package == null ? "RECOMMENDED" : "RARELY USED", bx, card.Y + P(12), Color.FromArgb(70, 70, 70), Fg);
        if (title.Text == AllGroups) Badge(g, t.Group.ToUpperInvariant(), bx, card.Y + P(12), Color.FromArgb(46, 46, 46), Muted);
    }

    int Badge(Graphics g, string text, int x, int y, Color back, Color fore)
    {
        var size = TextRenderer.MeasureText(g, text, badgeFont, Size.Empty, TextFormatFlags.NoPrefix);
        var r = new Rectangle(x, y, size.Width + P(4), P(17));
        if (r.Right > badgeLimit) return x;   // on a narrow window a badge that does not fit is left out, not cut off
        using (var path = Round(r, P(8))) using (var b = new SolidBrush(back)) g.FillPath(b, path);
        TextRenderer.DrawText(g, text, badgeFont, r, fore, TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        return r.Right + P(6);
    }

    static GraphicsPath Round(Rectangle r, int radius)
    {
        int d = radius * 2;
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    // A button that is greyed out while tweaks are being applied.
    Button Btn(string text, bool primary, EventHandler onClick)
    {
        var b = MakeButton(text, primary, onClick);
        inputs.Add(b);
        return b;
    }

    internal Button MakeButton(string text, bool primary, EventHandler onClick)
    {
        var b = new Button
        {
            Text = text, UseMnemonic = false, FlatStyle = FlatStyle.Flat, Cursor = Cursors.Hand,
            AutoSize = true, MinimumSize = new Size(0, P(38)), Padding = new Padding(P(12), 0, P(12), 0), Margin = new Padding(0, 0, P(8), 0),
            BackColor = primary ? Accent : Card, ForeColor = primary ? Bg : Fg,
            Font = primary ? new Font("Segoe UI Semibold", 10f) : Font
        };
        b.FlatAppearance.BorderSize = 0;
        b.FlatAppearance.MouseOverBackColor = primary ? AccentHot : CardHover;
        b.FlatAppearance.MouseDownBackColor = primary ? Accent : Off;
        b.Click += onClick;
        return b;
    }

    // ---------- applying ----------
    async void Run(bool apply)
    {
        var todo = Tweaks.All.Where(chosen.Contains).ToList();
        if (todo.Count == 0) { MessageBox.Show(this, "Turn on at least one tweak first.", "WinOptimizer"); return; }
        if (!apply)
        {
            todo.Reverse();   // e.g. a setting inside a power plan before the plan itself
            int unsaved = todo.Count(t => Backup.Load(t.Name) == null);
            if (unsaved > 0)
            {
                var answer = MessageBox.Show(this, "For " + unsaved + " of these " + todo.Count + " tweaks there are no saved settings, because this version has not applied them on this PC.\n\n" +
                    "Reset those to Windows defaults as well? This can also reinstall apps.\n\nYes = reset them    No = skip them", "WinOptimizer", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
                if (answer == DialogResult.Cancel) return;
                if (answer == DialogResult.No) todo.RemoveAll(t => Backup.Load(t.Name) == null);
                if (todo.Count == 0) return;
            }
        }

        foreach (var c in inputs) c.Enabled = false;
        log.Clear();
        await Task.Run(delegate
        {
            if (apply)
            {
                Status("Creating a System Restore point...");
                Log("Creating a System Restore point (can take a minute; Windows allows one per 24 h)...");
                Exec(Tweaks.RestorePoint);
                try { if (Backup.Before == null) Backup.Before = PcCheck.Usage() + "\n" + PingTest.Internet().Desc; }
                catch (Exception ex) { Log("    ! Could not save the before figures: " + ex.Message); }
            }
            for (int i = 0; i < todo.Count; i++)
            {
                var t = todo[i];
                Status((apply ? "Applying " : "Undoing ") + (i + 1) + " of " + todo.Count + ": " + t.Name);
                Log((apply ? "APPLY  " : "UNDO   ") + t.Name);
                if (apply)
                {
                    try { Backup.Save(t); }
                    catch (Exception ex) { Log("    ! Skipped, your current setting could not be saved: " + ex.Message); continue; }
                    foreach (var cmd in t.Apply) Exec(cmd);
                }
                else
                {
                    bool ok = true;
                    foreach (var cmd in Backup.Load(t.Name) ?? t.Undo) ok &= Exec(cmd);
                    if (ok) Backup.Forget(t.Name);   // kept after an error, so Undo can be tried again
                }
            }
        });
        Log("Done. Restart your PC so everything takes effect.");
        Status("Done - restart your PC so everything takes effect.");
        foreach (var c in inputs) c.Enabled = true;
        FindActive();
    }

    // Runs one cmd.exe line; logs only failures so the log stays readable.
    bool Exec(string cmd)
    {
        string text;
        bool ok = Shell.Run(cmd, out text);
        if (!ok) Log("    ! " + text.Replace("\r\n", " ") + "\r\n      (" + cmd + ")");
        else if (cmd.StartsWith("echo ")) Log("    " + text);
        return ok;
    }

    void Ui(Action a)
    {
        try { if (InvokeRequired) BeginInvoke(a); else a(); }
        catch (InvalidOperationException) { }   // the window was closed while something still ran (includes ObjectDisposedException)
    }
    void Log(string line) { Ui(delegate { log.AppendText(line + "\r\n"); }); }
    void Status(string text) { Ui(delegate { status.Text = text; }); }

    // ---------- dark window chrome ----------
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr hwnd, string app, string idList);

    // Composited painting stops the flicker while the window is resized.
    protected override CreateParams CreateParams { get { var cp = base.CreateParams; cp.ExStyle |= 0x02000000; return cp; } }

    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        DarkTitleBar(Handle);
    }

    internal static void DarkTitleBar(IntPtr window)
    {
        int dark = 1;
        DwmSetWindowAttribute(window, 20, ref dark, 4);   // Win10 20H1+ / Win11; ignored elsewhere
    }

    class RowList : ListBox
    {
        public string Placeholder = "";   // shown while the list is empty, e.g. during a check

        protected override void WndProc(ref Message m)
        {
            if (m.Msg != 0x14) { base.WndProc(ref m); return; }   // 0x14 = WM_ERASEBKGND
            // Rows paint over themselves; wiping them first is what made the list flash. Only clear the space below the last one.
            int top = Items.Count == 0 ? 0 : Math.Max(0, GetItemRectangle(Items.Count - 1).Bottom);
            if (top < ClientSize.Height)
                using (var g = Graphics.FromHdc(m.WParam)) using (var b = new SolidBrush(BackColor))
                {
                    g.FillRectangle(b, 0, top, ClientSize.Width, ClientSize.Height - top);
                    if (Items.Count == 0 && Placeholder != "")
                        TextRenderer.DrawText(g, Placeholder, Font, new Rectangle(0, 0, ClientSize.Width, ClientSize.Height * 2 / 3), Muted, TextFormatFlags.NoPrefix | TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
                }
            m.Result = (IntPtr)1;
        }
    }

    // Sidebar category entry: name on the left, "selected/total" on the right.
    class Nav : Control
    {
        public readonly string Group;
        public bool Selected;
        readonly MainForm form;
        bool hot;

        public Nav(string group, MainForm f)
        {
            Group = group; form = f;
            AccessibleName = group;
            AccessibleRole = AccessibleRole.PushButton;
            DoubleBuffered = true;
            Cursor = Cursors.Hand;
            Font = f.Font;
            Size = new Size(f.P(212), f.P(32));
            Margin = new Padding(0, 0, 0, f.P(2));
            TabStop = true;
        }

        protected override void OnMouseEnter(EventArgs e) { hot = true; Invalidate(); }
        protected override void OnMouseLeave(EventArgs e) { hot = false; Invalidate(); }
        protected override void OnClick(EventArgs e) { Focus(); form.ShowGroup(Group); }
        protected override void OnKeyDown(KeyEventArgs e) { if (e.KeyCode == Keys.Enter || e.KeyCode == Keys.Space) form.ShowGroup(Group); }
        protected override void OnGotFocus(EventArgs e) { Invalidate(); }
        protected override void OnLostFocus(EventArgs e) { Invalidate(); }

        protected override void OnPaint(PaintEventArgs e)
        {
            var g = e.Graphics;
            g.Clear(Selected ? Color.FromArgb(44, 44, 44) : hot || Focused ? Color.FromArgb(32, 32, 32) : Side);
            if (Selected) using (var b = new SolidBrush(Accent)) g.FillRectangle(b, 0, form.P(9), form.P(3), Height - form.P(18));
            var r = new Rectangle(form.P(14), 0, Width - form.P(26), Height);
            string n = form.CountText(Group);
            int countW = TextRenderer.MeasureText(g, n, Font, Size.Empty, TextFormatFlags.NoPrefix).Width;
            TextRenderer.DrawText(g, Group, Font, new Rectangle(r.X, 0, r.Width - countW - form.P(6), Height), Selected ? Fg : Color.FromArgb(200, 200, 200), TextFlags);
            TextRenderer.DrawText(g, n, Font, r, Muted, TextFormatFlags.NoPrefix | TextFormatFlags.Right | TextFormatFlags.VerticalCenter);
        }
    }
}
