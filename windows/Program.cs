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

class MainForm : Form
{
    static readonly (string Key, string Name)[] Fields =
    {
        ("in", "Input | الدخول"), ("out", "Output | الخروج"), ("load", "Load | الحمل"),
        ("freq", "Frequency | التردد"), ("temp", "Temperature | الحرارة"),
        ("batt", "Battery voltage | فولتية البطارية"), ("status", "Status | الحالة"),
        ("bsoc", "Charge | نسبة البطارية"), ("bvolt", "BMS voltage | فولتية"), ("bcur", "Current | التيار"),
        ("bdiff", "Cell diff | فرق الخلايا"), ("btemp", "Battery temp | حرارة البطارية"), ("brem", "Remaining | المتبقي")
    };
    Board board = null!;
    readonly Label footer = new() { Dock = DockStyle.Bottom, Height = 90, TextAlign = ContentAlignment.MiddleCenter };
    volatile string json = "{}";
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "LithiumUPS", Visible = true };
    readonly Panel chart = new() { Dock = DockStyle.Bottom, Height = 80 };
    readonly List<(float V, float Load)> history = new();
    readonly FlowLayoutPanel buttons = new() { Dock = DockStyle.Bottom, AutoSize = true, Padding = new Padding(8) };
    string flags = "";
    DateTime lastLog;
    bool exiting, startHidden, started;
    readonly EventWaitHandle showRequest;
    static string StartCommand => "\"" + Application.ExecutablePath + "\" --tray";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    void Button(string text, string command)
    {
        var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, ForeColor = Color.White, BackColor = Color.FromArgb(37, 99, 235), Padding = new Padding(6), Margin = new Padding(5) };
        b.FlatAppearance.BorderSize = 0;
        b.Click += async (_, _) =>
        {
            if (MessageBox.Show(text + "?", "LithiumUPS", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
            try { await Task.Run(() => Ups.Send(command)); }
            catch (Exception e) { MessageBox.Show(e.Message); }
        };
        buttons.Controls.Add(b);
    }

    void Setup()
    {
        Button("Beeper | الصافرة", "Q");
        Button("Test 10s | فحص", "T");
        Button("Cancel test | إلغاء", "CT");
        var probe = new Button { Text = "Probe | فحص الدعم", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(28, 36, 52), Padding = new Padding(6), Margin = new Padding(5) };
        probe.FlatAppearance.BorderSize = 0;
        probe.Click += async (_, _) =>
        {
            probe.Enabled = false;
            var report = await Task.Run(() => string.Join("\n",
                new[] { "QPI", "QFLAG", "QMOD", "QRI", "QMD", "QBV", "F", "I", "Q1" }.Select(c => c + ": " + Ups.Query(c))));
            probe.Enabled = true;
            Clipboard.SetText(report);
            MessageBox.Show(report + "\n\nCopied | تم النسخ", "LithiumUPS");
        };
        buttons.Controls.Add(probe);
        var settings = new Button { Text = "Settings | الإعدادات", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 99, 235), Padding = new Padding(6), Margin = new Padding(5) };
        settings.FlatAppearance.BorderSize = 0;
        settings.Click += (_, _) => { using var form = new SettingsForm(); form.ShowDialog(this); };
        buttons.Controls.Add(settings);
        var pc = new Button { Text = "PC settings | إعدادات الحاسبة", AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 99, 235), Padding = new Padding(6), Margin = new Padding(5) };
        pc.FlatAppearance.BorderSize = 0;
        pc.Click += (_, _) => { using var form = new PcSettingsForm(); form.ShowDialog(this); Text = Title(); };
        buttons.Controls.Add(pc);
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
        var auto = new CheckBox { Text = "Start with Windows | تشغيل ويا الويندوز", AutoSize = true, Checked = key.GetValue("LithiumUPS") != null };
        auto.CheckedChanged += (_, _) =>
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (auto.Checked) k.SetValue("LithiumUPS", StartCommand);
            else k.DeleteValue("LithiumUPS", false);
        };
        // Also updates an older entry (moved file, or one that opened the window at boot).
        if (auto.Checked) key.SetValue("LithiumUPS", StartCommand);
        buttons.Controls.Add(auto);
        var number = new CheckBox { Text = "Percentage inside icon | الرقم داخل الأيقونة", AutoSize = true, Checked = showPercent };
        number.CheckedChanged += (_, _) =>
        {
            showPercent = number.Checked;
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
            k.SetValue("ShowPercent", showPercent ? 1 : 0);
            trayState = ""; // redraw on the next poll
        };
        buttons.Controls.Add(number);
        var mac = new TextBox { Width = 190, PlaceholderText = "BMS MAC", Text = LoadMac(), BorderStyle = BorderStyle.FixedSingle, BackColor = Color.FromArgb(28, 36, 52), ForeColor = Color.White, Margin = new Padding(5) };
        mac.TextChanged += (_, _) =>
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
            k.SetValue("Mac", mac.Text.Trim());
        };
        buttons.Controls.Add(mac);
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open | فتح", null, (_, _) => Restore());
        menu.Items.Add("History files | ملفات السجل", null, (_, _) =>
        {
            Directory.CreateDirectory(DataFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DataFolder) { UseShellExecute = true });
        });
        menu.Items.Add("Exit | خروج", null, (_, _) => { exiting = true; tray.Visible = false; Close(); Application.Exit(); });
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Restore(); };
        FormClosing += (_, e) =>
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            else tray.Visible = false;
        };
        chart.Paint += (_, e) =>
        {
            e.Graphics.DrawString("آخر ساعة: فولتية الدخول (أزرق)، الحمل (برتقالي)", Font, Brushes.Gray, new RectangleF(8, 4, chart.Width - 16, 26), new StringFormat(StringFormatFlags.DirectionRightToLeft));
            Line(e.Graphics, Pens.DeepSkyBlue, h => h.V / 260);
            Line(e.Graphics, Pens.Orange, h => h.Load / 100);
        };
    }

    void Line(Graphics g, Pen pen, Func<(float V, float Load), float> value)
    {
        for (int i = 1; i < history.Count; i++)
        {
            float X(int n) => 8 + n * (chart.Width - 16) / (float)Math.Max(history.Count - 1, 1);
            float Y(int n) => chart.Height - 4 - Math.Clamp(value(history[n]), 0, 1) * (chart.Height - 30);
            g.DrawLine(pen, X(i - 1), Y(i - 1), X(i), Y(i));
        }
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
        var soc = Num("bsoc"); // only a BMS gives a percentage; the UPS alone never does
        string? status = null, flags = null;
        ups?.TryGetValue("status", out status);
        ups?.TryGetValue("flags", out flags);
        bool onBattery = status?.StartsWith("On battery") == true;
        // The UPS reports a mains cut before the BMS current catches up.
        bool charging = !onBattery && Num("bcur") > 0.05f;
        bool low = status?.Contains("LOW BATTERY") == true || soc <= 20;
        bool fault = status?.Contains("UPS FAULT") == true || Num("berr") > 0;
        bool bypass = !onBattery && flags?[2] == '1';
        bool test = flags?[5] == '1';

        var tip = b.Count == 0
            ? "بطارية UPS" + (ups == null ? " —" : ": " + ups["batt"])
            : "بطارية خارجية: " + (soc == null ? "—" : $"{soc:0}%") + (charging ? " - تشحن" : "");
        tip += "\n" + (ups == null ? "UPS غير متصل" : onBattery ? "على البطارية" : "على الكهرباء");
        if (low) tip += " | البطارية ضعيفة";
        if (fault) tip += " | خطأ";
        if (bypass) tip += " | Bypass";
        if (test) tip += " | فحص";
        if (ups != null) tip += $"\nIn {ups["in"]} | Load {ups["load"]}";
        if (b.TryGetValue("bcur", out var current)) tip += "\nCurrent " + current;
        if (b.TryGetValue("brem", out var left)) tip += " | " + left;
        tray.Text = tip.Length > 127 ? tip[..127] : tip;

        using var theme = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize");
        bool lightBar = theme?.GetValue("SystemUsesLightTheme") is 1;
        var ink = lightBar ? Color.FromArgb(17, 24, 39) : Color.White;
        var fill = fault ? Color.FromArgb(232, 72, 72)
            : charging ? Color.FromArgb(108, 203, 95)
            : low ? Color.FromArgb(232, 72, 72)
            : onBattery || bypass ? Color.FromArgb(252, 185, 0)
            : ink;
        // '!' problem, '?' no UPS, 'c' charging, 'p' on mains and not charging, ' ' on battery.
        char mark = fault ? '!' : ups == null ? '?' : bypass ? '!' : charging ? 'c'
            : low && soc == null ? '!' : onBattery ? ' ' : 'p';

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
    static void DrawBattery(Graphics g, float? soc, char mark, Color fill, Color ink, bool lightBar, bool number)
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
        Check(Num("bsoc") <= 20, "شحن البطارية واطي");
        Check(Num("bdiff") > 0.05f, "فرق الخلايا عالي");
        Check(Num("btemp") >= 45, "حرارة البطارية عالية");
        Check(Num("berr") > 0, "الـBMS يبلغ عن خطأ، افتح تطبيق JK");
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

    static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "LithiumUPS");

    void Restore() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    void Alert(string text) => tray.ShowBalloonTip(5000, "LithiumUPS", text, ToolTipIcon.Warning);

    DateTime lastPoint;

    void Track(Dictionary<string, string>? d)
    {
        var now = d?["flags"] ?? "";
        if (flags != "" && now == "") Alert("UPS connection lost | انقطع الاتصال");
        if (d == null) { flags = ""; return; }
        bool Turned(int i) => now[i] == '1' && (flags == "" || flags[i] != '1');
        if (Turned(0)) Alert("Mains lost | انقطعت الكهرباء");
        if (flags != "" && flags[0] == '1' && now[0] == '0') Alert("Mains back | رجعت الكهرباء");
        if (Turned(1)) Alert("Battery low | البطارية ضعيفة");
        if (Turned(3)) Alert("UPS fault | عطل باليو بي اس");
        flags = now;
        var c = CultureInfo.InvariantCulture;
        float Num(string k) => float.TryParse(d[k].Split(' ')[0], NumberStyles.Float, c, out var x) ? x : 0;
        if (DateTime.UtcNow - lastPoint >= TimeSpan.FromSeconds(2)) // keeps the chart at 1 h
        {
            lastPoint = DateTime.UtcNow;
            history.Add((Num("in"), Num("load")));
            if (history.Count > 1800) history.RemoveAt(0);
        }
        chart.Invalidate();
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
        ClientSize = new Size(900, 660);
        MinimumSize = new Size(700, 560);
        BackColor = Color.FromArgb(18, 24, 38);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 11);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)!;
        tray.Icon = Icon;
        var board = new Board { Dock = DockStyle.Fill };
        this.board = board;
        Controls.Add(board);
        Controls.Add(chart);
        Controls.Add(buttons);
        Controls.Add(footer);
        Setup();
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
        if (PcSettings.Load().BatteryDue() <= DateTime.Today) Alert("حان وقت تبديل البطارية");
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
            board.Data = (data ?? new()).Concat(battery).ToDictionary(x => x.Key, x => x.Value);
            board.Invalidate();
            Track(data);
            guard.Check(data, battery);
            UpdateTray(battery, data);
            TrackBattery(battery);
            json = JsonSerializer.Serialize((data ?? new()).Concat(battery).ToDictionary(x => x.Key, x => x.Value));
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

    // Reads the BMS from this PC when the phone is not sending data.
    async Task PollBms()
    {
        while (!IsDisposed)
        {
            var text = LoadMac().Replace(":", "").Replace("-", "");
            bool phone = (DateTime.UtcNow - phoneAt).TotalSeconds < 30;
            if (!phone && text.Length == 12 && ulong.TryParse(text, NumberStyles.HexNumber, null, out var address))
            {
                try
                {
                    var data = await Task.Run(() => BmsBle.ReadOnce(address));
                    if (data != null) { bms = data; bmsAt = DateTime.UtcNow; }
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

    volatile Dictionary<string, string> bms = new();
    DateTime bmsAt, phoneAt;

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
        bmsAt = phoneAt = DateTime.UtcNow;
        bms = next;
        return "{}";
    }

    Dictionary<string, string> FreshBms() => (DateTime.UtcNow - bmsAt).TotalSeconds < 15 ? bms : new();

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

// Draws the dashboard scaled to the window, so nothing gets clipped.
class Board : Panel
{
    public Dictionary<string, string> Data = new();
    public Board() { DoubleBuffered = true; ResizeRedraw = true; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        string V(string k) => Data.GetValueOrDefault(k, "—");
        float w = Width, h = Height, left = w * 0.34f;
        var center = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
        void Text(string t, float size, Color c, RectangleF r)
        {
            if (size < 1 || r.Width < 1) return;
            using var font = new Font("Segoe UI Semibold", size, GraphicsUnit.Pixel);
            using var brush = new SolidBrush(c);
            g.DrawString(t, font, brush, r, center);
        }
        float d = Math.Max(20, Math.Min(left, h) * 0.82f), x = (left - d) / 2, y = (h - d) / 2;
        float.TryParse(V("bsoc").Split(' ')[0], out var soc);
        using var back = new Pen(Color.FromArgb(40, 50, 70), d * 0.08f);
        using var fill = new Pen(soc <= 20 ? Color.OrangeRed : Color.FromArgb(163, 230, 53), d * 0.08f);
        g.DrawArc(back, x, y, d, d, 135, 270);
        if (soc > 0) g.DrawArc(fill, x, y, d, d, 135, 270 * Math.Min(soc, 100) / 100);
        Text(V("bsoc"), d * 0.2f, Color.White, new RectangleF(x, y + d * 0.22f, d, d * 0.3f));
        Text(V("bvolt") + "   " + V("bcur"), d * 0.07f, Color.Silver, new RectangleF(x, y + d * 0.55f, d, d * 0.12f));
        Text(V("status"), d * 0.07f, Color.FromArgb(34, 211, 238), new RectangleF(x, y + d * 0.7f, d, d * 0.12f));
        var tiles = new (string K, string N)[] { ("in", "الدخول"), ("out", "الخروج"), ("load", "الحمل"),
            ("freq", "التردد"), ("temp", "حرارة UPS"), ("batt", "بطارية UPS"), ("bdiff", "فرق الخلايا"),
            ("btemp", "حرارة البطارية"), ("brem", "المتبقي") };
        float cw = (w - left - 8) / 3, ch = (h - 8) / 3;
        using var card = new SolidBrush(Color.FromArgb(28, 36, 52));
        for (int i = 0; i < tiles.Length; i++)
        {
            var r = new RectangleF(left + i % 3 * cw + 4, i / 3 * ch + 8, cw - 8, ch - 8);
            g.FillRectangle(card, r);
            Text(tiles[i].N, Math.Min(ch * 0.14f, cw * 0.09f), Color.Silver, new RectangleF(r.X, r.Y, r.Width, r.Height * 0.4f));
            Text(V(tiles[i].K), Math.Min(ch * 0.28f, cw * 0.17f), Color.FromArgb(34, 211, 238),
                new RectangleF(r.X, r.Y + r.Height * 0.35f, r.Width, r.Height * 0.6f));
        }
    }
}
