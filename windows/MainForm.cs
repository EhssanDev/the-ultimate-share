using System.Drawing.Drawing2D;
using System.Diagnostics;
using Microsoft.Win32;

namespace UltimateShare;

static class Theme
{
    public static readonly Color Bg = Color.FromArgb(11, 13, 18);
    public static readonly Color Panel = Color.FromArgb(20, 24, 33);
    public static readonly Color Panel2 = Color.FromArgb(30, 35, 48);
    public static readonly Color Hair = Color.FromArgb(38, 44, 59);
    public static readonly Color Ink = Color.FromArgb(242, 244, 248);
    public static readonly Color Sub = Color.FromArgb(138, 147, 166);
    public static readonly Color Accent = Color.FromArgb(76, 141, 255);
    public static readonly Color Green = Color.FromArgb(61, 220, 151);
    public static readonly Color Red = Color.FromArgb(255, 92, 92);
    public static float K = 1f;
    public static int S(int v) => (int)Math.Round(v * K);

    public static GraphicsPath Round(Rectangle r, int rad)
    {
        var p = new GraphicsPath();
        int d = rad * 2;
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static string Size(long b) => b <= 0 ? "—" : b < 1024 ? b + " B" : b < 1 << 20 ? b / 1024 + " KB" : b < 1L << 30 ? $"{b / 1048576.0:0.0} MB" : $"{b / 1073741824.0:0.00} GB";
}

class Card : Control
{
    public string Title = "", Sub = "", Right = "";
    public Color RightColor = Theme.Sub, DotColor = Theme.Sub;
    public bool ShowDot, ShowSwitch, On, Outline;
    public float Progress = -1;
    public Card()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using (var path = Theme.Round(r, Theme.S(14)))
        {
            using var b = new SolidBrush(Theme.Panel);
            g.FillPath(b, path);
            using var pen = new Pen(Outline ? Theme.Accent : Theme.Hair, 1.2f);
            g.DrawPath(pen, path);
        }
        int x = Theme.S(16);
        if (ShowDot)
        {
            using var b = new SolidBrush(DotColor);
            g.FillEllipse(b, x, Height / 2 - Theme.S(5), Theme.S(10), Theme.S(10));
            x += Theme.S(26);
        }
        int rightW = ShowSwitch ? Theme.S(64) : 0;
        using var f1 = new Font("Segoe UI Semibold", 10.5f);
        using var f2 = new Font("Segoe UI", 8.5f);
        var tr = new Rectangle(x, Theme.S(11), Width - x - rightW - Theme.S(60), Theme.S(22));
        TextRenderer.DrawText(g, Title, f1, tr, Theme.Ink, Theme.Panel, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.Left);
        var sr = new Rectangle(x, Theme.S(33), Width - x - rightW - Theme.S(20), Theme.S(18));
        TextRenderer.DrawText(g, Sub, f2, sr, Sub == "" ? Theme.Sub : (Right == "✕" ? Theme.Red : Theme.Sub), Theme.Panel, TextFormatFlags.EndEllipsis | TextFormatFlags.NoPadding | TextFormatFlags.Left);
        if (ShowSwitch)
        {
            var sw = new Rectangle(Width - Theme.S(60), Height / 2 - Theme.S(11), Theme.S(44), Theme.S(22));
            using var p = Theme.Round(sw, Theme.S(11));
            using var tb = new SolidBrush(On ? Theme.Accent : Theme.Panel2);
            g.FillPath(tb, p);
            int d = Theme.S(16);
            using var kb = new SolidBrush(On ? Color.White : Color.FromArgb(170, 175, 190));
            g.FillEllipse(kb, On ? sw.Right - d - Theme.S(3) : sw.X + Theme.S(3), sw.Y + Theme.S(3), d, d);
        }
        if (Right != "")
        {
            using var f3 = new Font("Segoe UI Semibold", 10f);
            TextRenderer.DrawText(g, Right, f3, new Rectangle(Width - Theme.S(70), Theme.S(10), Theme.S(56), Theme.S(22)), RightColor, Theme.Panel, TextFormatFlags.Right | TextFormatFlags.NoPadding);
        }
        if (Progress >= 0)
        {
            var pr = new Rectangle(x, Height - Theme.S(14), Width - x - Theme.S(16), Theme.S(5));
            using var pp = Theme.Round(pr, Theme.S(2));
            using var bb = new SolidBrush(Theme.Panel2);
            g.FillPath(bb, pp);
            int w = (int)(pr.Width * Math.Min(1f, Progress));
            if (w > 4)
            {
                using var fp = Theme.Round(new Rectangle(pr.X, pr.Y, w, pr.Height), Theme.S(2));
                using var ab = new SolidBrush(Theme.Accent);
                g.FillPath(ab, fp);
            }
        }
    }
}

class DropZone : Control
{
    public string Line1 = "", Line2 = "";
    public bool Hot;
    public DropZone()
    {
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        AllowDrop = true;
        Cursor = Cursors.Hand;
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(1, 1, Width - 3, Height - 3);
        using var path = Theme.Round(r, Theme.S(18));
        using var b = new SolidBrush(Hot ? Color.FromArgb(24, 36, 64) : Theme.Panel);
        g.FillPath(b, path);
        using var pen = new Pen(Hot ? Theme.Accent : Theme.Hair, 2f) { DashStyle = DashStyle.Dash };
        g.DrawPath(pen, path);
        using var f1 = new Font("Segoe UI Semibold", 13f);
        using var f2 = new Font("Segoe UI", 9.5f);
        TextRenderer.DrawText(g, Line1, f1, new Rectangle(0, Height / 2 - Theme.S(26), Width, Theme.S(30)), Theme.Ink, Hot ? Color.FromArgb(24, 36, 64) : Theme.Panel, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
        TextRenderer.DrawText(g, Line2, f2, new Rectangle(0, Height / 2 + Theme.S(6), Width, Theme.S(24)), Theme.Sub, Hot ? Color.FromArgb(24, 36, 64) : Theme.Panel, TextFormatFlags.HorizontalCenter | TextFormatFlags.NoPadding);
    }
}

class Btn : Control
{
    public bool Primary;
    public Btn(string t, bool primary)
    {
        Text = t;
        Primary = primary;
        SetStyle(ControlStyles.AllPaintingInWmPaint | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Cursor = Cursors.Hand;
    }

    bool hover;
    protected override void OnMouseEnter(EventArgs e) { hover = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; Invalidate(); base.OnMouseLeave(e); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Theme.Bg);
        g.SmoothingMode = SmoothingMode.AntiAlias;
        var r = new Rectangle(0, 0, Width - 1, Height - 1);
        using var path = Theme.Round(r, Theme.S(13));
        var fill = Primary ? (hover ? Color.FromArgb(96, 155, 255) : Theme.Accent) : (hover ? Theme.Panel2 : Theme.Panel);
        using var b = new SolidBrush(fill);
        g.FillPath(b, path);
        if (!Primary) { using var pen = new Pen(Theme.Hair, 1.2f); g.DrawPath(pen, path); }
        using var f = new Font("Segoe UI Semibold", 10f);
        TextRenderer.DrawText(g, Text, f, ClientRectangle, Primary ? Color.White : Theme.Ink, fill, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.NoPadding);
    }
}

class Cap : Label
{
    public Cap(string t)
    {
        Text = t;
        ForeColor = Theme.Sub;
        BackColor = Theme.Bg;
        Font = new Font("Segoe UI Semibold", 8.5f);
        AutoSize = false;
        Height = Theme.S(34);
        TextAlign = ContentAlignment.BottomLeft;
    }
}

class MainForm : Form
{
    readonly FlowLayoutPanel col = new();
    readonly FlowLayoutPanel devHost = new();
    readonly FlowLayoutPanel actHost = new();
    readonly FlowLayoutPanel sendHost = new();
    readonly DropZone drop = new();
    readonly Btn addBtn = new("＋  Add device", false);
    readonly Btn clipBtn = new("Send clipboard", false);
    readonly Btn folderBtn = new("Open received folder", false);
    readonly NotifyIcon tray = new();
    readonly System.Windows.Forms.Timer timer = new();
    readonly ToolStripMenuItem miStart = new("Start with Windows") { CheckOnClick = true };
    readonly ToolStripMenuItem miSendTo = new("Add to “Send to” menu") { CheckOnClick = true };
    string sig = "";
    bool exiting;
    readonly Label title = new();
    readonly Label subtitle = new();

    public MainForm(bool startHidden)
    {
        Theme.K = DeviceDpi / 96f;
        Text = "Ultimate Share";
        BackColor = Theme.Bg;
        ForeColor = Theme.Ink;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(Theme.S(460), Theme.S(780));
        MinimumSize = new Size(Theme.S(400), Theme.S(560));
        StartPosition = FormStartPosition.CenterScreen;
        AllowDrop = true;
        try { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath); } catch { }

        col.Dock = DockStyle.Fill;
        col.FlowDirection = FlowDirection.TopDown;
        col.WrapContents = false;
        col.AutoScroll = true;
        col.BackColor = Theme.Bg;
        col.Padding = new Padding(Theme.S(20), Theme.S(16), Theme.S(20), Theme.S(24));
        Controls.Add(col);

        title.Text = "Ultimate Share";
        title.Font = new Font("Segoe UI Semibold", 17f);
        title.ForeColor = Theme.Ink;
        title.AutoSize = false;
        title.Height = Theme.S(36);
        subtitle.Text = Hub.SelfName + " · ready to receive";
        subtitle.ForeColor = Theme.Sub;
        subtitle.AutoSize = false;
        subtitle.Height = Theme.S(22);
        col.Controls.Add(title);
        col.Controls.Add(subtitle);

        col.Controls.Add(new Cap("YOUR DEVICES"));
        foreach (var h in new[] { devHost, actHost, sendHost }) { h.FlowDirection = FlowDirection.TopDown; h.WrapContents = false; h.AutoSize = true; h.AutoSizeMode = AutoSizeMode.GrowAndShrink; h.BackColor = Theme.Bg; h.Margin = new Padding(0); }
        col.Controls.Add(devHost);
        addBtn.Height = Theme.S(46);
        addBtn.Margin = new Padding(0, Theme.S(8), 0, 0);
        addBtn.Click += (_, _) => ShowAdd();
        col.Controls.Add(addBtn);

        col.Controls.Add(new Cap("SEND"));
        drop.Height = Theme.S(150);
        drop.Margin = new Padding(0);
        drop.Click += (_, _) => PickFiles();
        drop.DragEnter += OnDragEnter;
        drop.DragLeave += (_, _) => { drop.Hot = false; drop.Invalidate(); };
        drop.DragDrop += OnDrop;
        col.Controls.Add(drop);
        clipBtn.Height = Theme.S(44);
        clipBtn.Margin = new Padding(0, Theme.S(10), 0, 0);
        clipBtn.Click += (_, _) => SendClipboard();
        col.Controls.Add(clipBtn);
        folderBtn.Height = Theme.S(44);
        folderBtn.Margin = new Padding(0, Theme.S(10), 0, 0);
        folderBtn.Click += (_, _) => OpenFolder();
        col.Controls.Add(folderBtn);

        col.Controls.Add(new Cap("ACTIVITY"));
        col.Controls.Add(actHost);

        DragEnter += OnDragEnter;
        DragDrop += OnDrop;
        Resize += (_, _) => Fit();

        // tray
        tray.Icon = Icon ?? SystemIcons.Application;
        tray.Text = "Ultimate Share";
        tray.Visible = true;
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => ShowWindow());
        menu.Items.Add("Send clipboard", null, (_, _) => SendClipboard());
        menu.Items.Add("Open received folder", null, (_, _) => OpenFolder());
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Change receive folder…", null, (_, _) => ChangeFolder());
        menu.Items.Add(miStart);
        menu.Items.Add(miSendTo);
        menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Exit", null, (_, _) => { exiting = true; tray.Visible = false; Application.Exit(); });
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) ShowWindow(); };
        tray.BalloonTipClicked += (_, _) => ShowWindow();

        if (Hub.Cfg.FirstRun)
        {
            Hub.Cfg.FirstRun = false;
            Hub.Save();
            SetAutostart(true);
            SetSendTo(true);
        }
        miStart.Checked = IsAutostart();
        miSendTo.Checked = File.Exists(SendToPath());
        miStart.Click += (_, _) => SetAutostart(miStart.Checked);
        miSendTo.Click += (_, _) => SetSendTo(miSendTo.Checked);

        Hub.Notice += (t, m) => BeginInvoke(() => tray.ShowBalloonTip(3000, t, m, ToolTipIcon.Info));
        Hub.TextReceived += txt => BeginInvoke(() => { try { Clipboard.SetText(txt); } catch { } });
        Hub.Changed += () => { };

        timer.Interval = 350;
        timer.Tick += (_, _) => Refresh2();
        timer.Start();
        Fit();
        Refresh2(true);

        if (startHidden) { ShowInTaskbar = false; Opacity = 0; Shown += (_, _) => { Hide(); Opacity = 1; ShowInTaskbar = true; }; }
    }

    protected override void OnFormClosing(FormClosingEventArgs e)
    {
        if (!exiting && e.CloseReason == CloseReason.UserClosing)
        {
            e.Cancel = true;
            Hide();
            return;
        }
        base.OnFormClosing(e);
    }

    public void ShowWindow()
    {
        Show();
        if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
        Activate();
    }

    public void SendFromOutside(List<string> files)
    {
        if (Hub.SelectedPaired().Count == 0)
        {
            ShowWindow();
            tray.ShowBalloonTip(3000, "Select a device first", "Turn on the devices you want to send to.", ToolTipIcon.Warning);
            return;
        }
        Hub.SendFiles(files);
        tray.ShowBalloonTip(1500, "Sending", files.Count + (files.Count == 1 ? " file" : " files"), ToolTipIcon.Info);
    }

    // ---------- layout ----------

    void Fit()
    {
        int w = col.ClientSize.Width - col.Padding.Horizontal;
        if (w < 100) return;
        col.SuspendLayout();
        foreach (Control c in col.Controls) c.Width = w;
        foreach (Control c in devHost.Controls) c.Width = w;
        foreach (Control c in actHost.Controls) c.Width = w;
        col.ResumeLayout(true);
    }

    void Refresh2(bool force = false)
    {
        var paired = Hub.PairedList();
        var sel = Hub.SelectedPaired().Select(p => p.Id).ToHashSet();
        List<Transfer> ts;
        lock (Hub.Lock) ts = Hub.Transfers.Take(25).ToList();
        var s = string.Join("|", paired.Select(p => p.Id + p.Name + (Hub.GetPeer(p.Id)?.Online == true) + sel.Contains(p.Id)))
                + "#" + string.Join("|", ts.Select(t => t.Title + t.State + (t.Total > 0 ? t.Done * 100 / t.Total : 0) + t.Msg));
        if (!force && s == sig) return;
        sig = s;
        SuspendLayout();
        col.SuspendLayout();
        foreach (Control c in devHost.Controls.Cast<Control>().ToList()) { devHost.Controls.Remove(c); c.Dispose(); }
        foreach (Control c in actHost.Controls.Cast<Control>().ToList()) { actHost.Controls.Remove(c); c.Dispose(); }

        if (paired.Count == 0)
        {
            var c = new Card { Title = "No devices yet", Sub = "Install Ultimate Share on your other devices, then pair them once.", Height = Theme.S(64), Margin = new Padding(0), Cursor = Cursors.Default };
            devHost.Controls.Add(c);
        }
        foreach (var p in paired.OrderBy(x => x.Name))
        {
            bool on = Hub.GetPeer(p.Id)?.Online == true;
            bool isSel = sel.Contains(p.Id);
            var c = new Card
            {
                Title = p.Name,
                Sub = (p.Os != "" ? p.Os + " · " : "") + (on ? "Online" : "Offline"),
                ShowDot = true,
                DotColor = on ? Theme.Green : Color.FromArgb(80, 86, 100),
                ShowSwitch = true,
                On = isSel,
                Outline = isSel,
                Height = Theme.S(64),
                Margin = new Padding(0, 0, 0, Theme.S(8))
            };
            var id = p.Id;
            c.Click += (_, _) => Hub.SetSelected(id, !Hub.SelectedPaired().Any(x => x.Id == id));
            var cm = new ContextMenuStrip();
            cm.Items.Add("Remove device", null, (_, _) =>
            {
                if (MessageBox.Show(this, $"Remove {p.Name}? You will need to pair it again.", "Ultimate Share", MessageBoxButtons.OKCancel, MessageBoxIcon.Question) == DialogResult.OK) Hub.Remove(id);
            });
            c.ContextMenuStrip = cm;
            devHost.Controls.Add(c);
        }

        if (ts.Count == 0)
            actHost.Controls.Add(new Label { Text = "Nothing yet. Sent and received files will show up here.", ForeColor = Theme.Sub, BackColor = Theme.Bg, AutoSize = false, Height = Theme.S(30), Margin = new Padding(0) });
        foreach (var t in ts)
        {
            var c = new Card
            {
                Title = t.Title,
                Sub = (t.Incoming ? "From " : "To ") + t.Peer + " · " + Theme.Size(t.Total) + (t.State == 2 ? " · " + t.Msg : ""),
                Height = Theme.S(64),
                Margin = new Padding(0, 0, 0, Theme.S(8)),
                Cursor = t.Incoming && t.State == 1 && t.Path != null ? Cursors.Hand : Cursors.Default
            };
            if (t.State == 0) { c.Right = t.Total > 0 ? Math.Min(100, t.Done * 100 / t.Total) + "%" : "…"; c.RightColor = Theme.Accent; c.Progress = t.Total > 0 ? (float)t.Done / t.Total : 0; }
            else if (t.State == 1) { c.Right = "✓"; c.RightColor = Theme.Green; }
            else { c.Right = "✕"; c.RightColor = Theme.Red; }
            if (t.Incoming && t.State == 1 && t.Path != null)
            {
                var path = t.Path;
                c.Click += (_, _) => { try { Process.Start("explorer.exe", "/select,\"" + path + "\""); } catch { } };
            }
            actHost.Controls.Add(c);
        }

        int n = sel.Count;
        drop.Line1 = paired.Count == 0 ? "Add a device to start" : n == 0 ? "Turn on a device above" : "Drop files here";
        drop.Line2 = paired.Count == 0 ? "" : n == 0 ? "Then drop or click to send" : $"or click to choose · sending to {n} device" + (n > 1 ? "s" : "");
        drop.Invalidate();
        Fit();
        col.ResumeLayout(true);
        ResumeLayout(true);
        Fit();
    }

    // ---------- actions ----------

    void OnDragEnter(object s, DragEventArgs e)
    {
        if (e.Data.GetDataPresent(DataFormats.FileDrop)) { e.Effect = DragDropEffects.Copy; drop.Hot = true; drop.Invalidate(); }
    }

    void OnDrop(object s, DragEventArgs e)
    {
        drop.Hot = false;
        drop.Invalidate();
        if (e.Data.GetData(DataFormats.FileDrop) is string[] files) SendFromOutside(files.ToList());
    }

    void PickFiles()
    {
        using var d = new OpenFileDialog { Multiselect = true, Title = "Choose files to send" };
        if (d.ShowDialog(this) == DialogResult.OK) SendFromOutside(d.FileNames.ToList());
    }

    void SendClipboard()
    {
        if (Hub.SelectedPaired().Count == 0) { tray.ShowBalloonTip(2000, "Select a device first", "Turn on the devices you want to send to.", ToolTipIcon.Warning); return; }
        if (Clipboard.ContainsFileDropList()) SendFromOutside(Clipboard.GetFileDropList().Cast<string>().ToList());
        else if (Clipboard.ContainsText()) Hub.SendText(Clipboard.GetText());
        else tray.ShowBalloonTip(2000, "Clipboard is empty", "Copy some text or files first.", ToolTipIcon.Info);
    }

    void OpenFolder()
    {
        try { Directory.CreateDirectory(Hub.RecvDir); Process.Start("explorer.exe", "\"" + Hub.RecvDir + "\""); } catch { }
    }

    void ChangeFolder()
    {
        using var d = new FolderBrowserDialog { Description = "Where should received files be saved?", SelectedPath = Hub.RecvDir };
        if (d.ShowDialog(this) == DialogResult.OK) { Hub.Cfg.RecvDir = d.SelectedPath; Hub.Save(); }
    }

    // ---------- system integration ----------

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    bool IsAutostart()
    {
        try { using var k = Registry.CurrentUser.OpenSubKey(RunKey); return k?.GetValue("UltimateShare") != null; } catch { return false; }
    }

    void SetAutostart(bool on)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(RunKey, true);
            if (on) k.SetValue("UltimateShare", "\"" + Environment.ProcessPath + "\" --tray");
            else k.DeleteValue("UltimateShare", false);
        }
        catch { }
        miStart.Checked = on;
    }

    static string SendToPath() => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\SendTo", "Ultimate Share.lnk");

    void SetSendTo(bool on)
    {
        try
        {
            var p = SendToPath();
            if (on)
            {
                var t = Type.GetTypeFromProgID("WScript.Shell");
                dynamic sh = Activator.CreateInstance(t);
                dynamic lnk = sh.CreateShortcut(p);
                lnk.TargetPath = Environment.ProcessPath;
                lnk.IconLocation = Environment.ProcessPath;
                lnk.Description = "Send with Ultimate Share";
                lnk.Save();
            }
            else if (File.Exists(p)) File.Delete(p);
        }
        catch { }
        miSendTo.Checked = File.Exists(SendToPath());
    }

    // ---------- pairing dialog ----------

    void ShowAdd()
    {
        using var f = new AddForm();
        f.ShowDialog(this);
    }
}

class AddForm : Form
{
    readonly FlowLayoutPanel nearby = new();
    readonly Label codeLbl = new();
    readonly Label hint = new();
    readonly Btn showBtn = new("Show code", false);
    readonly System.Windows.Forms.Timer t = new();
    readonly int startCount = Hub.PairedList().Count;
    string nsig = "";

    public AddForm()
    {
        Text = "Add a device";
        BackColor = Theme.Bg;
        ForeColor = Theme.Ink;
        Font = new Font("Segoe UI", 9.5f);
        ClientSize = new Size(Theme.S(440), Theme.S(560));
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = false;
        MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        int w = ClientSize.Width - Theme.S(48);
        int y = Theme.S(20);
        var h = new Label { Text = "Add a device", Font = new Font("Segoe UI Semibold", 16f), ForeColor = Theme.Ink, Left = Theme.S(24), Top = y, Width = w, Height = Theme.S(34) };
        Controls.Add(h);
        y += Theme.S(38);
        Controls.Add(new Label { Text = "Open Ultimate Share on the other device (same Wi-Fi). Pair once, never again.", ForeColor = Theme.Sub, Left = Theme.S(24), Top = y, Width = w, Height = Theme.S(40) });
        y += Theme.S(52);
        Controls.Add(new Label { Text = "OPTION 1 · ENTER A CODE", Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = Theme.Accent, Left = Theme.S(24), Top = y, Width = w, Height = Theme.S(20) });
        y += Theme.S(24);
        Controls.Add(new Label { Text = "Click a nearby device that is showing a code:", ForeColor = Theme.Sub, Left = Theme.S(24), Top = y, Width = w, Height = Theme.S(22) });
        y += Theme.S(28);
        nearby.Left = Theme.S(24);
        nearby.Top = y;
        nearby.Width = w;
        nearby.Height = Theme.S(150);
        nearby.FlowDirection = FlowDirection.TopDown;
        nearby.WrapContents = false;
        nearby.AutoScroll = true;
        nearby.BackColor = Theme.Bg;
        Controls.Add(nearby);
        y += Theme.S(162);
        Controls.Add(new Label { Text = "OPTION 2 · SHOW A CODE HERE", Font = new Font("Segoe UI Semibold", 8.5f), ForeColor = Theme.Accent, Left = Theme.S(24), Top = y, Width = w, Height = Theme.S(20) });
        y += Theme.S(26);
        showBtn.Left = Theme.S(24);
        showBtn.Top = y;
        showBtn.Width = w;
        showBtn.Height = Theme.S(44);
        showBtn.Click += (_, _) => Hub.StartPairing();
        Controls.Add(showBtn);
        codeLbl.Left = Theme.S(24);
        codeLbl.Top = y;
        codeLbl.Width = w;
        codeLbl.Height = Theme.S(72);
        codeLbl.Font = new Font("Segoe UI Semibold", 30f);
        codeLbl.TextAlign = ContentAlignment.MiddleCenter;
        codeLbl.BackColor = Theme.Panel2;
        codeLbl.ForeColor = Theme.Ink;
        codeLbl.Visible = false;
        Controls.Add(codeLbl);
        hint.Left = Theme.S(24);
        hint.Top = y + Theme.S(78);
        hint.Width = w;
        hint.Height = Theme.S(24);
        hint.ForeColor = Theme.Sub;
        hint.TextAlign = ContentAlignment.MiddleCenter;
        hint.Text = "Valid for 2 minutes. Enter it on the other device.";
        hint.Visible = false;
        Controls.Add(hint);

        t.Interval = 800;
        t.Tick += (_, _) => Tick();
        t.Start();
        Tick();
        FormClosed += (_, _) => { t.Stop(); Hub.StopPairing(); };
    }

    void Tick()
    {
        if (Hub.PairedList().Count != startCount) { Close(); return; }
        var code = Hub.CurrentCode;
        showBtn.Visible = code == null;
        codeLbl.Visible = hint.Visible = code != null;
        if (code != null) codeLbl.Text = code[..3] + " " + code[3..];
        List<Peer> list;
        lock (Hub.Lock) list = Hub.Peers.Values.Where(p => p.Online && p.Pairing && !Hub.PairedList().Any(x => x.Id == p.Id)).ToList();
        var s = string.Join("|", list.Select(p => p.Id));
        if (s == nsig) return;
        nsig = s;
        foreach (Control c in nearby.Controls.Cast<Control>().ToList()) { nearby.Controls.Remove(c); c.Dispose(); }
        if (list.Count == 0) nearby.Controls.Add(new Label { Text = "Searching…", ForeColor = Theme.Sub, AutoSize = true });
        foreach (var p in list)
        {
            var b = new Btn(p.Name + "  ·  " + p.Os, false) { Width = nearby.ClientSize.Width - Theme.S(4), Height = Theme.S(44), Margin = new Padding(0, 0, 0, Theme.S(8)) };
            var peer = p;
            b.Click += async (_, _) =>
            {
                var code2 = Prompt.Ask(this, "Code shown on " + peer.Name);
                if (code2 == null) return;
                var err = await Hub.PairWith(peer, code2);
                if (err != null) MessageBox.Show(this, err, "Pairing failed", MessageBoxButtons.OK, MessageBoxIcon.Warning);
            };
            nearby.Controls.Add(b);
        }
    }
}

static class Prompt
{
    public static string Ask(IWin32Window owner, string title)
    {
        using var f = new Form
        {
            Text = title,
            ClientSize = new Size(Theme.S(340), Theme.S(150)),
            FormBorderStyle = FormBorderStyle.FixedDialog,
            StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false,
            MinimizeBox = false,
            BackColor = Theme.Bg,
            ForeColor = Theme.Ink
        };
        var tb = new TextBox { Left = Theme.S(20), Top = Theme.S(24), Width = Theme.S(300), Font = new Font("Segoe UI", 20f), TextAlign = HorizontalAlignment.Center, MaxLength = 7, BackColor = Theme.Panel2, ForeColor = Theme.Ink, BorderStyle = BorderStyle.FixedSingle };
        var ok = new Button { Text = "Pair", Left = Theme.S(20), Top = Theme.S(94), Width = Theme.S(300), Height = Theme.S(38), DialogResult = DialogResult.OK, FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = Color.White };
        ok.FlatAppearance.BorderSize = 0;
        f.Controls.Add(tb);
        f.Controls.Add(ok);
        f.AcceptButton = ok;
        if (f.ShowDialog(owner) != DialogResult.OK) return null;
        var digits = new string(tb.Text.Where(char.IsDigit).ToArray());
        return digits.Length == 6 ? digits : null;
    }
}
