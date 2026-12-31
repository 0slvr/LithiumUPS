using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HidSharp;

static class Program
{
    [STAThread] // needed for the clipboard
    static void Main(string[] args)
    {
        // A second copy would add a second tray icon and fight over the port:
        // it only asks the running one to open, then leaves.
        using var show = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\LithiumUPS.Show");
        using var one = new Mutex(true, @"Local\LithiumUPS", out bool first);
        if (!first) { show.Set(); return; }
        ApplicationConfiguration.Initialize();
        Application.Run(new MainForm(show, args.Contains("--tray")));
    }
}

static class Ups
{
    // Megatec/Q1 over USB HID. Read-only.
    static readonly object Gate = new();

    // Only: "Q" beeper toggle, "T" 10 s battery test, "CT" cancel test.
    public static void Send(string command)
    {
        lock (Gate)
        {
            var dev = DeviceList.Local.GetHidDeviceOrNull(0x0665, 0x5161) ?? throw new IOException("UPS not found");
            using var s = dev.Open();
            s.WriteTimeout = 1500;
            var data = new byte[dev.GetMaxOutputReportLength()];
            Encoding.ASCII.GetBytes(command + "\r").CopyTo(data, 1);
            s.Write(data);
        }
    }

    // Read-only queries (Voltronic/Megatec). None of them changes a setting.
    public static string Query(string command)
    {
        lock (Gate)
        {
            try
            {
                var dev = DeviceList.Local.GetHidDeviceOrNull(0x0665, 0x5161);
                if (dev == null) return "UPS not found";
                using var s = dev.Open();
                s.ReadTimeout = s.WriteTimeout = 1500;
                var cmd = new byte[dev.GetMaxOutputReportLength()];
                Encoding.ASCII.GetBytes(command + "\r").CopyTo(cmd, 1);
                s.Write(cmd);
                var text = new StringBuilder();
                var buf = new byte[dev.GetMaxInputReportLength()];
                for (int i = 0; i < 40; i++)
                {
                    int n = s.Read(buf, 0, buf.Length);
                    for (int j = 1; j < n; j++)
                    {
                        if (buf[j] == 13) return text.ToString();
                        if (buf[j] >= 32 && buf[j] <= 126) text.Append((char)buf[j]);
                    }
                }
                return text.ToString();
            }
            catch (Exception e) { return e.Message; }
        }
    }

    public static Dictionary<string, string>? Read() { lock (Gate) return ReadOnce(); }

    static Dictionary<string, string>? ReadOnce()
    {
        var dev = DeviceList.Local.GetHidDeviceOrNull(0x0665, 0x5161);
        if (dev == null) return null;
        using var s = dev.Open();
        s.ReadTimeout = s.WriteTimeout = 1500;
        var cmd = new byte[dev.GetMaxOutputReportLength()];
        Encoding.ASCII.GetBytes("Q1\r").CopyTo(cmd, 1);
        s.Write(cmd);
        var text = new StringBuilder();
        var buf = new byte[dev.GetMaxInputReportLength()];
        for (int i = 0; i < 20; i++)
        {
            int n = s.Read(buf, 0, buf.Length);
            for (int j = 1; j < n; j++)
            {
                if (buf[j] == 13) return Parse(text.ToString());
                if (buf[j] >= 32 && buf[j] <= 126) text.Append((char)buf[j]);
            }
        }
        return null;
    }

    static Dictionary<string, string>? Parse(string raw)
    {
        int at = raw.IndexOf('(');
        if (at < 0) return null;
        var p = raw[(at + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 8 || p[7].Length < 8) return null;
        var c = CultureInfo.InvariantCulture;
        if (!double.TryParse(p[5], NumberStyles.Float, c, out var bv)) return null;
        if (bv < 5) bv *= 12; // per-cell value; 24 V bank (QRI reports 024.0)
        var b = p[7];
        var status = b[0] == '1' ? "On battery" : "On mains";
        if (b[1] == '1') status += ", LOW BATTERY";
        if (b[3] == '1') status += ", UPS FAULT";
        return new()
        {
            ["in"] = p[0] + " V", ["out"] = p[2] + " V", ["load"] = p[3].TrimStart('0').PadLeft(1, '0') + " %",
            ["freq"] = p[4] + " Hz", ["temp"] = p[6] + " °C", ["status"] = status,
            ["flags"] = b, ["batt"] = bv.ToString("0.00", c) + " V"
        };
    }
}

partial class MainForm : Form
{
    Board board = null!;
    readonly Label footer = new() { AutoSize = true };
    volatile string json = "{}";
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "LithiumUPS", Visible = true };
    readonly FlowLayoutPanel options = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(20, 8, 20, 20), Visible = false };
    string flags = "";
    DateTime lastLog;
    bool exiting, startHidden, started;
    readonly EventWaitHandle showRequest;
    static string StartCommand => "\"" + Application.ExecutablePath + "\" --tray";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    readonly TextBox macBox = new() { Width = 260, PlaceholderText = "Searching for the battery…", Margin = new Padding(0, 9, 8, 8) };

    Button Action(string text, EventHandler click)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(160, 48), Margin = new Padding(0, 0, 8, 8) };
        b.Click += click;
        return b;
    }

    Button UpsButton(string text, string command) => Action(text, async (_, _) =>
    {
        if (MessageBox.Show(text + "?", "LithiumUPS", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        try { await Task.Run(() => Ups.Send(command)); }
        catch (Exception e) { MessageBox.Show(e.Message); }
    });

    void Section(string title, params Control[] items)
    {
        options.Controls.Add(new Label { Text = title, AutoSize = true, Font = new Font(Font, FontStyle.Bold), Margin = new Padding(0, 12, 0, 6) });
        var row = new FlowLayoutPanel { AutoSize = true, MaximumSize = new Size(640, 0) };
        row.Controls.AddRange(items);
        options.Controls.Add(row);
    }

    void Setup()
    {
        var probe = Action("Probe support", async (sender, _) =>
        {
            var button = (Button)sender!;
            button.Enabled = false;
            var report = await Task.Run(() => string.Join("\n",
                new[] { "QPI", "QFLAG", "QMOD", "QRI", "QMD", "QBV", "F", "I", "Q1" }.Select(c => c + ": " + Ups.Query(c))));
            button.Enabled = true;
            Clipboard.SetText(report);
            MessageBox.Show(report + "\n\nCopied to clipboard", "LithiumUPS");
        });
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
        var auto = new CheckBox { Text = "Start with Windows", AutoSize = true, MinimumSize = new Size(0, 44), Checked = key.GetValue("LithiumUPS") != null };
        auto.CheckedChanged += (_, _) =>
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (auto.Checked) k.SetValue("LithiumUPS", StartCommand);
            else k.DeleteValue("LithiumUPS", false);
        };
        // Also updates an older entry (moved file, or one that opened the window at boot).
        if (auto.Checked) key.SetValue("LithiumUPS", StartCommand);
        var number = new CheckBox { Text = "Show percentage inside tray icon", AutoSize = true, MinimumSize = new Size(0, 44), Checked = showPercent };
        number.CheckedChanged += (_, _) =>
        {
            showPercent = number.Checked;
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
            k.SetValue("ShowPercent", showPercent ? 1 : 0);
            trayState = ""; // redraw on the next poll
        };
        var mac = macBox;
        mac.Text = LoadMac();
        mac.TextChanged += (_, _) =>
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
            k.SetValue("Mac", mac.Text.Trim());
        };
        Section("General", auto, number);
        Section("Battery Bluetooth (found automatically)", mac, Action("Search again", (_, _) => mac.Text = ""));
        Section("UPS", UpsButton("Toggle beeper", "Q"), UpsButton("10-second test", "T"), UpsButton("Cancel test", "CT"), probe);
        Section("Settings",
            Action("UPS settings", (_, _) => { using var form = new SettingsForm(); Theme.Apply(form); form.ShowDialog(this); }),
            Action("PC settings", (_, _) => { using var form = new PcSettingsForm(); Theme.Apply(form); form.ShowDialog(this); Text = Title(); }));
        Section("Phone connection", footer);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => Restore());
        menu.Items.Add("History files", null, (_, _) =>
        {
            Directory.CreateDirectory(DataFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DataFolder) { UseShellExecute = true });
        });
        menu.Items.Add("Exit", null, (_, _) => { exiting = true; tray.Visible = false; Close(); Application.Exit(); });
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Restore(); };
        FormClosing += (_, e) =>
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            else tray.Visible = false;
        };
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")]
    static extern bool DestroyIcon(IntPtr handle);

    string trayState = "";
    IntPtr trayHandle;
    bool showPercent = LoadShowPercent();

    static bool LoadShowPercent()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
        return k.GetValue("ShowPercent") is 1;
    }

    static void SetIcon(NotifyIcon icon, Bitmap bmp, ref IntPtr handle)
    {
        var old = handle;
        handle = bmp.GetHicon();
        icon.Icon = Icon.FromHandle(handle);
        if (old != IntPtr.Zero) DestroyIcon(old);
    }

    static System.Drawing.Drawing2D.GraphicsPath Rounded(float x, float y, float w, float h, float r)
    {
        var path = new System.Drawing.Drawing2D.GraphicsPath();
        path.AddArc(x, y, 2 * r, 2 * r, 180, 90);
        path.AddArc(x + w - 2 * r, y, 2 * r, 2 * r, 270, 90);
        path.AddArc(x + w - 2 * r, y + h - 2 * r, 2 * r, 2 * r, 0, 90);
        path.AddArc(x, y + h - 2 * r, 2 * r, 2 * r, 90, 90);
        path.CloseFigure();
        return path;
    }

    // Battery icon next to the clock: percentage and state colour.
    void UpdateTray(Dictionary<string, string> b, Dictionary<string, string>? ups)
    {
        var c = CultureInfo.InvariantCulture;
        float? Num(string k) => b.TryGetValue(k, out var v) && float.TryParse(v.Split(' ')[0], NumberStyles.Float, c, out var x) ? x : null;
        var soc = Num("bsoc") ?? Num("usoc"); // BMS first, else the UPS voltage estimate
        string? status = null, flags = null;
        ups?.TryGetValue("status", out status);
        ups?.TryGetValue("flags", out flags);
        var look = Power.Look(b, ups);
        bool onBattery = status?.StartsWith("On battery") == true;
        bool charging = look.Charging;
        bool low = look.Low;
        bool fault = look.Fault;
        bool bypass = look.Bypass;
        bool test = flags?.Length > 5 && flags[5] == '1';

        var tip = !b.ContainsKey("bsoc")
            ? "UPS estimate" + (soc == null ? " —" : $": about {soc:0}%")
            : "External battery: " + (soc == null ? "—" : $"{soc:0}%") + (charging ? " - charging" : "");
        tip += "\n" + (ups == null ? "UPS not connected" : onBattery ? "On battery" : "On mains");
        if (low) tip += " | Battery low";
        if (fault) tip += " | Fault";
        if (bypass) tip += " | Bypass";
        if (test) tip += " | Test";
        if (ups != null) tip += $"\nIn {ups["in"]} | Load {ups["load"]}";
        if (b.TryGetValue("bcur", out var current)) tip += "\nCurrent " + current;
        if (b.TryGetValue("brem", out var left)) tip += " | " + left;
        tray.Text = tip.Length > 127 ? tip[..127] : tip;

        using var theme = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool lightBar = theme?.GetValue("SystemUsesLightTheme") is 1;
        var ink = lightBar ? Color.FromArgb(17, 24, 39) : Color.White;
        var fill = look.Fill(ink);
        char mark = look.Mark;

        var state = $"{soc:0}|{fill.ToArgb()}|{mark}|{lightBar}|{showPercent}";
        if (state == trayState) return;
        trayState = state;

        // One icon only: a battery, with the percentage inside it when the user asks for it.
        using var bmp = new Bitmap(32, 32);
        using (var g = Graphics.FromImage(bmp))
        {
            g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
            DrawBattery(g, soc, mark, fill, ink, lightBar, showPercent);
        }
        SetIcon(tray, bmp, ref trayHandle);
    }

    // Windows 11 (2025) style battery: solid pill, coloured level, symbol over the middle.
    // Without a BMS there is no level, so the body is only tinted with the state colour.
    internal static void DrawBattery(Graphics g, float? soc, char mark, Color fill, Color ink, bool lightBar, bool number)
    {
        using var body = Rounded(0, 7, 29, 18, 5.5f);
        bool tinted = soc == null && fill != ink;
        using (var track = new SolidBrush(Color.FromArgb(tinted ? 150 : lightBar ? 70 : 95, tinted ? fill : ink)))
            g.FillPath(track, body);
        using (var cap = new SolidBrush(Color.FromArgb(150, ink)))
        using (var nub = Rounded(30, 12, 2, 8, 1))
            g.FillPath(cap, nub);
        var level = new RectangleF(0, 7, soc > 0 ? Math.Max(4, 29 * Math.Min(soc.Value, 100) / 100) : 0, 18);
        if (level.Width > 0)
        {
            var saved = g.Save();
            g.SetClip(level);
            using (var brush = new SolidBrush(fill)) g.FillPath(brush, body);
            g.Restore(saved);
        }
        if (number && soc != null)
        {
            DrawNumber(g, soc, fill, ink, level);
            if (mark is not ('!' or '?')) return; // the colour already shows the rest
            using var ring = new SolidBrush(lightBar ? Color.White : Color.Black);
            using var dot = new SolidBrush(mark == '?' ? Color.Gray : Color.FromArgb(232, 72, 72));
            g.FillEllipse(ring, 21, 20, 11, 11);
            g.FillEllipse(dot, 22.5f, 21.5f, 8, 8);
            return;
        }
        if (mark != ' ') DrawMark(g, mark, ink, lightBar);
    }

    static void DrawMark(Graphics g, char mark, Color ink, bool lightBar)
    {
        using var shape = new System.Drawing.Drawing2D.GraphicsPath(System.Drawing.Drawing2D.FillMode.Winding);
        if (mark == 'c')
            shape.AddPolygon(new PointF[] { new(17, 3), new(7, 18), new(13.5f, 18), new(11.5f, 29), new(22, 13.5f), new(15.5f, 13.5f) });
        else if (mark == 'p')
            shape.AddPolygon(new PointF[] { new(10, 9), new(12, 9), new(12, 4), new(15, 4), new(15, 9), new(17, 9), new(17, 4), new(20, 4),
                new(20, 9), new(22, 9), new(22, 17), new(18, 22), new(18, 28), new(14, 28), new(14, 22), new(10, 17) });
        else
        {
            using var family = new FontFamily("Segoe UI");
            shape.AddString(mark.ToString(), family, (int)FontStyle.Bold, 30, new PointF(15, 16),
                new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center });
        }
        using var edge = new Pen(lightBar ? Color.White : Color.Black, 3) { LineJoin = System.Drawing.Drawing2D.LineJoin.Round };
        g.DrawPath(edge, shape);
        using var brush = new SolidBrush(ink);
        g.FillPath(brush, shape);
    }

    // Percentage inside the body: the digits change colour where the fill passes under them.
    static void DrawNumber(Graphics g, float? soc, Color fill, Color ink, RectangleF level)
    {
        using var digits = new System.Drawing.Drawing2D.GraphicsPath();
        using var family = new FontFamily("Segoe UI");
        digits.AddString(soc == null ? "–" : $"{soc:0}", family, (int)FontStyle.Bold, 24, PointF.Empty, StringFormat.GenericTypographic);
        var box = digits.GetBounds();
        float scale = Math.Min(25 / box.Width, 13 / box.Height);
        using var move = new System.Drawing.Drawing2D.Matrix();
        move.Translate(14.5f, 16);
        move.Scale(scale, scale);
        move.Translate(-(box.X + box.Width / 2), -(box.Y + box.Height / 2));
        digits.Transform(move);

        var saved = g.Save();
        g.ExcludeClip(new Region(level));
        using (var brush = new SolidBrush(ink)) g.FillPath(brush, digits);
        g.Restore(saved);
        if (level.Width <= 0) return;
        saved = g.Save();
        g.SetClip(level);
        using (var brush = new SolidBrush(fill.GetBrightness() > 0.45f ? Color.Black : Color.White)) g.FillPath(brush, digits);
        g.Restore(saved);
    }

    readonly HashSet<string> warned = new();
    DateTime lastBatteryLog;

    // Battery alerts (once per event) and a CSV row per minute.
    void TrackBattery(Dictionary<string, string> b)
    {
        if (b.Count == 0) return;
        var c = CultureInfo.InvariantCulture;
        float? Num(string k) => b.TryGetValue(k, out var v) && float.TryParse(v.Split(' ')[0], NumberStyles.Float, c, out var x) ? x : null;
        void Check(bool on, string text)
        {
            if (!on) warned.Remove(text);
            else if (warned.Add(text)) Alert(text);
        }
        Check(Num("bsoc") <= 20, "Battery charge low");
        Check(CellDiffHigh(Num("bdiff")), "High cell voltage difference");
        Check(Num("btemp") >= 45, "Battery temperature high");
        Check(Num("berr") > 0, "BMS reports a fault, open the JK app");
        if (DateTime.Now - lastBatteryLog < TimeSpan.FromMinutes(1)) return;
        lastBatteryLog = DateTime.Now;
        try
        {
            var dir = DataFolder;
            Directory.CreateDirectory(dir);
            var file = Path.Combine(dir, $"battery-{DateTime.Now:yyyy-MM}.csv");
            if (!File.Exists(file)) File.WriteAllText(file, "time,soc,volt,amp,cell_diff,temp,remaining_ah\n");
            var values = new[] { "bsoc", "bvolt", "bcur", "bdiff", "btemp", "brem" }.Select(k => Num(k)?.ToString(c) ?? "");
            File.AppendAllText(file, $"{DateTime.Now.ToString("s", c)},{string.Join(",", values)}\n");
        }
        catch (IOException) { }
    }

    DateTime? diffSince;
    bool diffAlarm;

    // Power cuts make cells differ for a moment: warn only above 0.10 V for 2 minutes,
    // and clear only below 0.07 V so it does not repeat around the limit.
    bool CellDiffHigh(float? diff)
    {
        if (diff == null || diff < 0.07f) { diffSince = null; diffAlarm = false; }
        else if (diff <= 0.10f) diffSince = null;
        else
        {
            diffSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - diffSince >= TimeSpan.FromMinutes(2)) diffAlarm = true;
        }
        return diffAlarm;
    }

    static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "LithiumUPS");

    void Restore() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    void Alert(string text) => tray.ShowBalloonTip(5000, "LithiumUPS", text, ToolTipIcon.Warning);

    DateTime lastPoint, lastDraw;

    void Track(Dictionary<string, string>? d)
    {
        var now = d?["flags"] ?? "";
        if (flags != "" && now == "") Alert("UPS connection lost");
        if (d == null) { flags = ""; return; }
        bool Turned(int i) => now[i] == '1' && (flags == "" || flags[i] != '1');
        if (Turned(0)) Alert("Mains lost");
        if (flags != "" && flags[0] == '1' && now[0] == '0') Alert("Mains back");
        if (Turned(1)) Alert("Battery low");
        if (Turned(3)) Alert("UPS fault");
        flags = now;
        var c = CultureInfo.InvariantCulture;
        float Num(string k) => float.TryParse(d[k].Split(' ')[0], NumberStyles.Float, c, out var x) ? x : 0;
        if (DateTime.UtcNow - lastPoint >= TimeSpan.FromSeconds(2)) // keeps the chart at 1 h
        {
            lastPoint = DateTime.UtcNow;
            board.History.Add((Num("in"), Num("load")));
            if (board.History.Count > 1800) board.History.RemoveAt(0);
        }
        if (DateTime.Now - lastLog < TimeSpan.FromMinutes(1)) return;
        lastLog = DateTime.Now;
        try
        {
            var dir = DataFolder;
            Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, $"history-{DateTime.Now:yyyy-MM}.csv"),
                string.Create(c, $"{DateTime.Now:s},{Num("in")},{Num("out")},{Num("load")},{Num("temp")},{Num("batt")},{now}\n"));
        }
        catch (IOException) { }
    }

    public MainForm(EventWaitHandle show, bool hidden)
    {
        showRequest = show;
        startHidden = hidden;
        Text = Title();
        ClientSize = new Size(920, 720);
        MinimumSize = new Size(760, 660);
        Font = new Font("Segoe UI Variable Text", 10);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)!;
        tray.Icon = Icon;
        board = new Board { Dock = DockStyle.Fill };
        var nav = new FlowLayoutPanel { Dock = DockStyle.Left, Width = 180, FlowDirection = FlowDirection.TopDown, Padding = new Padding(8, 16, 8, 8), Tag = "nav" };
        foreach (var (name, home) in new[] { ("Home", true), ("Settings", false) })
        {
            var item = new Button { Text = name, Width = 164, Height = 52, TextAlign = ContentAlignment.MiddleLeft, Tag = "nav" };
            item.Click += (_, _) => { board.Visible = home; options.Visible = !home; };
            nav.Controls.Add(item);
        }
        Controls.Add(board);
        Controls.Add(options);
        Controls.Add(nav);
        Setup();
        Theme.Apply(this);
        Shown += (_, _) => Start();
    }

    static string Title()
    {
        var alias = PcSettings.Load().Alias;
        return alias == "" ? "LithiumUPS" : "LithiumUPS - " + alias;
    }

    // Started with Windows: stay in the tray, but still run everything.
    protected override void SetVisibleCore(bool value)
    {
        if (startHidden)
        {
            startHidden = false;
            CreateHandle();
            Start();
            value = false;
        }
        base.SetVisibleCore(value);
    }

    void Start()
    {
        if (started) return;
        started = true;
        ThreadPool.RegisterWaitForSingleObject(showRequest, (_, _) => BeginInvoke(Restore), null, -1, false);
        _ = Task.Run(Serve);
        _ = Task.Run(Discover);
        _ = Poll();
        _ = PollBms();
        if (PcSettings.Load().BatteryDue() <= DateTime.Today) Alert("Time to replace the battery");
    }

    readonly ShutdownGuard guard = new();

    async Task Poll()
    {
        while (!IsDisposed)
        {
            Dictionary<string, string>? data = null;
            try { data = await Task.Run(Ups.Read); } catch (Exception) { }
            if (IsDisposed) return;
            var battery = FreshBms();
            var sources = Sources(data);
            var previous = board.Data;
            board.Data = (data ?? new()).Concat(battery).Concat(sources).ToDictionary(x => x.Key, x => x.Value);
            Track(data);
            // Redraw only when something changed, so the page does not flicker or stutter.
            if (previous.Count != board.Data.Count || previous.Except(board.Data).Any() || DateTime.UtcNow - lastDraw > TimeSpan.FromSeconds(2))
            {
                lastDraw = DateTime.UtcNow;
                board.Invalidate();
            }
            guard.Check(data, battery);
            UpdateTray(battery.Concat(sources).ToDictionary(x => x.Key, x => x.Value), data);
            TrackBattery(battery);
            json = JsonSerializer.Serialize((data ?? new()).Concat(battery).Concat(sources).ToDictionary(x => x.Key, x => x.Value));
            var ip = Dns.GetHostAddresses(Dns.GetHostName()).Where(a => a.AddressFamily == AddressFamily.InterNetwork);
            footer.Text = (data == null ? "UPS not connected" : "UPS connected") + "  |  PIN: " + pin + "\nPC IP: " + string.Join(" , ", ip);
            await Task.Delay(500);
        }
    }

    static string LoadMac()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
        return k.GetValue("Mac") as string ?? "";
    }

    // The main battery source. The phone is only a backup.
    async Task PollBms()
    {
        while (!IsDisposed)
        {
            var text = LoadMac().Replace(":", "").Replace("-", "");
            if (text == "")
            {
                // No address yet: find the battery and keep the first one that answers with valid data.
                try
                {
                    foreach (var candidate in await Task.Run(() => BmsBle.Scan()))
                    {
                        Dictionary<string, string>? data = null;
                        try { data = await Task.Run(() => BmsBle.ReadOnce(candidate)); } catch (Exception) { }
                        if (data == null || IsDisposed || LoadMac() != "") continue;
                        pcBms = data; pcAt = DateTime.UtcNow;
                        macBox.Text = string.Join(":", Enumerable.Range(0, 6).Select(i => candidate.ToString("X12").Substring(i * 2, 2)));
                        break;
                    }
                }
                catch (Exception) { } // Bluetooth off or missing
            }
            else if (text.Length == 12 && ulong.TryParse(text, NumberStyles.HexNumber, null, out var address))
            {
                try
                {
                    var data = await Task.Run(() => BmsBle.ReadOnce(address));
                    if (data != null) { pcBms = data; pcAt = DateTime.UtcNow; }
                }
                catch (Exception) { }
            }
            await Task.Delay(3000);
        }
    }

    // Tiny read-only HTTP server for the phone (port 8765).
    static string LoadPin()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
        if (k.GetValue("Pin") is string saved) return saved;
        var pin = System.Security.Cryptography.RandomNumberGenerator.GetInt32(100000, 1000000).ToString();
        k.SetValue("Pin", pin);
        return pin;
    }

    readonly string pin = LoadPin();
    int wrong;

    // Lets the phone find this PC on the LAN (UDP 8766).
    async Task Discover()
    {
        try
        {
            using var udp = new UdpClient(8766);
            while (true)
            {
                var r = await udp.ReceiveAsync();
                if (Encoding.ASCII.GetString(r.Buffer) == "LITHIUMUPS?")
                    await udp.SendAsync(Encoding.ASCII.GetBytes("LITHIUMUPS"), r.RemoteEndPoint);
            }
        }
        catch (SocketException) { }
    }

    volatile Dictionary<string, string> pcBms = new(), phoneBms = new();
    DateTime pcAt, phoneAt;

    static Dictionary<string, string> Query(string text)
    {
        var q = new Dictionary<string, string>();
        foreach (var pair in text.Split('&'))
        {
            var x = pair.Split('=');
            if (x.Length == 2) q[x[0]] = x[1];
        }
        return q;
    }

    DateTime lastWrong, lockedUntil;

    // 10 wrong PINs lock it for 5 minutes (not until restart).
    bool PinOk(string? given)
    {
        var now = DateTime.UtcNow;
        if (now < lockedUntil) return false;
        if (given == pin) return true;
        if (now - lastWrong > TimeSpan.FromMinutes(5)) wrong = 0;
        lastWrong = now;
        if (++wrong >= 10) { lockedUntil = now.AddMinutes(5); wrong = 0; }
        return false;
    }

    string ReceiveBms(string query)
    {
        var q = Query(query);
        if (!PinOk(q.GetValueOrDefault("pin"))) return "{\"result\":\"bad pin\"}";
        var next = new Dictionary<string, string>();
        foreach (var (from, to, unit) in new[] { ("soc", "bsoc", " %"), ("v", "bvolt", " V"), ("a", "bcur", " A"),
            ("d", "bdiff", " V"), ("t", "btemp", " °C"), ("r", "brem", " Ah"), ("e", "berr", "") })
            if (q.TryGetValue(from, out var value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                next[to] = value + unit;
        phoneAt = DateTime.UtcNow;
        phoneBms = next;
        return "{}";
    }

    bool PcFresh => (DateTime.UtcNow - pcAt).TotalSeconds < 30;
    bool PhoneFresh => (DateTime.UtcNow - phoneAt).TotalSeconds < 15;

    // PC Bluetooth first, then the phone. Never mix the two.
    Dictionary<string, string> FreshBms() => PcFresh ? pcBms : PhoneFresh ? phoneBms : new();

    // Each source's percentage, kept apart so the user can compare them.
    // The UPS estimate never goes into bsoc, so it cannot trigger alerts or PC shutdown.
    Dictionary<string, string> Sources(Dictionary<string, string>? ups)
    {
        var s = new Dictionary<string, string>();
        if (PcFresh && pcBms.TryGetValue("bsoc", out var pc)) s["psoc"] = pc;
        if (PhoneFresh && phoneBms.TryGetValue("bsoc", out var phone)) s["msoc"] = phone;
        if (ups != null && Estimate(ups["batt"]) is int e) s["usoc"] = e + " %";
        s["bsrc"] = s.ContainsKey("psoc") ? "pc" : s.ContainsKey("msoc") ? "phone" : s.ContainsKey("usoc") ? "ups" : "";
        return s;
    }

    // Rough LiFePO4 8S (24 V) curve. Reads high while charging.
    static int? Estimate(string text)
    {
        if (!double.TryParse(text.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var v) || v < 18 || v > 31) return null;
        var curve = new (double V, double P)[] { (24, 0), (25.6, 17), (26, 30), (26.4, 70), (26.8, 95), (27.2, 100) };
        if (v <= curve[0].V) return 0;
        for (int i = 1; i < curve.Length; i++)
            if (v <= curve[i].V)
                return (int)Math.Round(curve[i - 1].P + (v - curve[i - 1].V) / (curve[i].V - curve[i - 1].V) * (curve[i].P - curve[i - 1].P));
        return 100;
    }

    // "/" returns readings; "/cmd?c=T&pin=123456" sends an allowed command.
    string Handle(string request)
    {
        var parts = request.Split(' ');
        if (parts.Length > 1 && parts[1].StartsWith("/bms?")) return ReceiveBms(parts[1][5..]);
        if (parts.Length < 2 || !parts[1].StartsWith("/cmd?")) return json;
        var q = Query(parts[1][5..]);
        var c = q.GetValueOrDefault("c");
        if (!PinOk(q.GetValueOrDefault("pin")) || c is not ("Q" or "T" or "CT"))
            return "{\"result\":\"rejected: check PIN\"}";
        try { Ups.Send(c); return "{\"result\":\"sent\"}"; }
        catch (Exception) { return "{\"result\":\"UPS error\"}"; }
    }

    async Task Serve()
    {
        try
        {
            var server = new TcpListener(IPAddress.Any, 8765);
            server.Start();
            while (true)
            {
                using var client = await server.AcceptTcpClientAsync();
                try
                {
                    var stream = client.GetStream();
                    stream.ReadTimeout = stream.WriteTimeout = 2000;
                    var request = new byte[2048];
                    int n = stream.Read(request);
                    var body = Encoding.UTF8.GetBytes(Handle(Encoding.ASCII.GetString(request, 0, n)));
                    stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                    stream.Write(body);
                }
                catch (Exception) { } // one bad request must not stop the server
            }
        }
        catch (SocketException e) { BeginInvoke(() => MessageBox.Show("Server error: " + e.Message)); }
    }
}

