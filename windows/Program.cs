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
        // An unexpected error is written to a log and the app keeps running, with no crash window.
        Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
        Application.ThreadException += (_, e) => Log(e.Exception);
        TaskScheduler.UnobservedTaskException += (_, e) => { Log(e.Exception); e.SetObserved(); };
        AppDomain.CurrentDomain.UnhandledException += (_, e) => Log(e.ExceptionObject); // records only
        Application.Run(new MainForm(show, args.Contains("--tray")));
    }

    public static void Log(object error)
    {
        try
        {
            var path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LithiumUPS.log");
            if (File.Exists(path) && new FileInfo(path).Length > 1_000_000) File.Delete(path);
            File.AppendAllText(path, $"{DateTime.Now:s} {error}{Environment.NewLine}");
        }
        catch (Exception) { } // logging must never cause another error
    }
}

static partial class Ups
{
    static Dictionary<string, string>? Parse(string raw)
    {
        int at = raw.IndexOf('(');
        if (at < 0) return null;
        var p = raw[(at + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 8 || p[7].Length < 8) return null;
        var c = CultureInfo.InvariantCulture;
        if (!double.TryParse(p[5], NumberStyles.Float, c, out var bv)) return null;
        double bank = nominal > 0 ? nominal : 24; // 24 V when the UPS does not say
        // A damaged reply must not show as a reading.
        bool Within(string t, double max) => double.TryParse(t, NumberStyles.Float, c, out var x) && x >= 0 && x <= max;
        if (!Within(p[0], 320) || !Within(p[2], 320) || !Within(p[3], 200) || !Within(p[4], 80)) return null;
        if (p[7].Take(8).Any(x => x is not ('0' or '1'))) return null;
        if (bv < 5) bv *= bank / 2; // per-cell value
        var b = p[7];
        var status = b[0] == '1' ? "On battery" : "On mains";
        if (b[1] == '1') status += ", LOW BATTERY";
        if (b[3] == '1') status += ", UPS FAULT";
        return new()
        {
            ["in"] = p[0] + " V", ["out"] = p[2] + " V", ["load"] = p[3].TrimStart('0').PadLeft(1, '0') + " %",
            ["freq"] = p[4] + " Hz", ["temp"] = p[6] + " °C", ["status"] = status,
            ["bnom"] = bank.ToString(c), ["watts"] = (watts > 0 ? watts : 800).ToString(c),
            ["infault"] = p[1] + " V",
            ["flags"] = b, ["batt"] = bv.ToString("0.00", c) + " V"
        };
    }
}

partial class MainForm : Form
{
    Board board = null!;
    volatile string json = "{}";
    readonly NotifyIcon tray = new() { Icon = SystemIcons.Application, Text = "LithiumUPS", Visible = true };
    readonly SettingsView options = new() { Visible = false };
    Action refreshPc = null!;
    readonly Label bleStatus = new() { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 0, 0, 8) };
    string bleState = "Searching for the battery…";
    volatile bool btOn = LoadBtOn();
    readonly UpsPanel upsSettings = new();
    DetailsBoard details = null!;
    readonly List<Btn> tabs = new();
    FlowLayoutPanel nav = null!;
    DateTime lastMode;
    string mode = "";
    string flags = "";
    DateTime lastLog;
    bool exiting, startHidden, started;
    readonly EventWaitHandle showRequest;
    static string StartCommand => "\"" + Application.ExecutablePath + "\" --tray";
    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";

    readonly TextBox nutBox = new() { Width = 260, PlaceholderText = "name@192.168.1.5", Margin = new Padding(0, 9, 8, 8) };
    readonly TextBox macBox = new() { Width = 260, PlaceholderText = Loc.T("Searching for the battery…"), Margin = new Padding(0, 9, 8, 8) };

    Button Action(string text, EventHandler click)
    {
        var b = new Btn { Text = text, Size = new Size(170, 42), Margin = new Padding(0, 0, 8, 8) };
        b.Click += click;
        return b;
    }

    Button UpsButton(string text, string command) => Action(text, async (_, _) =>
    {
        if (Loc.Show(text + "?", "LithiumUPS", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
        try { await Task.Run(() => Ups.Send(command)); }
        catch (Exception e) { Loc.Show(e.Message); }
    });

    void Section(Page page, string title, params Control[] items)
    {
        page.Heading(title);
        var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Tag = "split" };
        row.Controls.AddRange(items);
        page.Controls.Add(row);
    }

    void Setup()
    {
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
        var auto = new Toggle { On = key.GetValue("LithiumUPS") != null };
        auto.Click += (_, _) =>
        {
            auto.On = !auto.On;
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunKey);
            if (auto.On) k.SetValue("LithiumUPS", StartCommand);
            else k.DeleteValue("LithiumUPS", false);
        };
        // Also updates an older entry (moved file, or one that opened the window at boot).
        if (auto.On) key.SetValue("LithiumUPS", StartCommand);
        var number = new Toggle { On = showPercent };
        number.Click += (_, _) =>
        {
            showPercent = number.On = !number.On;
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
            k.SetValue("ShowPercent", showPercent ? 1 : 0);
            trayState = ""; // redraw on the next poll
        };
        using (var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS"))
            nutBox.Text = k.GetValue("Nut") as string ?? "";
        nutBox.TextChanged += (_, _) =>
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
            k.SetValue("Nut", nutBox.Text.Trim());
        };
        var mac = macBox;
        mac.Text = LoadMac();
        mac.TextChanged += (_, _) =>
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
            k.SetValue("Mac", mac.Text.Trim());
        };
        var general = options.General;
        var battery = options.Battery;
        var advanced = options.Advanced;
        general.Heading("General");
        general.Controls.Add(new Row("Start with Windows", auto));
        // Two buttons side by side, as on the phone. Both names stay visible in either language.
        general.Controls.Add(new Label { AutoSize = true, Text = "Language / اللغة" });
        var languages = new[] { "English", "العربية" }.Select((name, index) =>
            new Btn { Text = name, Primary = Loc.Arabic == (index == 1), Margin = new Padding(0, 0, 8, 0) }).ToArray();
        for (int i = 0; i < languages.Length; i++)
        {
            bool arabic = i == 1;
            languages[i].Click += (_, _) =>
            {
                if (Loc.Arabic == arabic) return;
                using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
                k.SetValue("Arabic", arabic ? 1 : 0);
                Loc.Arabic = arabic;
                foreach (var b in languages) { b.Primary = (b == languages[1]) == arabic; b.Invalidate(); }
                // After this event returns: changing direction recreates controls.
                BeginInvoke(SwitchLanguage);
            };
        }
        var choice = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Tag = "split", Margin = new Padding(0, 0, 0, 8) };
        choice.Controls.AddRange(languages);
        general.Controls.Add(choice);
        var alerts = new Toggle { On = Prefs.Alerts };
        alerts.Click += (_, _) => Prefs.Alerts = alerts.On = !alerts.On;
        general.Controls.Add(new Row("Alerts", alerts));
        general.Controls.Add(new Row("Show percentage inside tray icon", number));
        AccountSection.Build(general);
        general.Heading("Log");
        var log = new Btn { Text = "Open log", Tag = "wide" };
        log.Click += (_, _) => OpenLog();
        general.Controls.Add(log);

        options.UpsPage.Heading("UPS control");
        options.UpsPage.Controls.Add(upsSettings);
        Section(options.UpsPage, "Battery test", UpsButton("10-second test", "T"), UpsButton("Cancel test", "CT"));

        // The same as the phone: a switch, the state, and a list to change the device.
        battery.Heading("Bluetooth settings");
        var bluetooth = new Toggle { On = btOn };
        bluetooth.Click += (_, _) =>
        {
            btOn = bluetooth.On = !bluetooth.On;
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\LithiumUPS");
            k.SetValue("PcBt", btOn ? 1 : 0);
            bleState = btOn ? "Searching for the battery…" : "PC Bluetooth is off";
            if (!btOn) pcAt = default;
            bleStatus.Text = Loc.T(bleState);
            if (btOn) PickDevice(); // as on the phone
        };
        battery.Controls.Add(new Row("PC Bluetooth", bluetooth));
        battery.Controls.Add(bleStatus);
        var change = new Btn { Text = "Change device", Tag = "wide" };
        change.Click += (_, _) => PickDevice();
        battery.Controls.Add(change);
        battery.Heading("Alert limits");
        battery.Controls.Add(new Slider("Low battery alert", "%", 5, 50, Prefs.SocLimit, v => Prefs.SocLimit = v));
        battery.Controls.Add(new Slider("Cell difference limit", "mV", 50, 200, Prefs.DiffLimit, v => Prefs.DiffLimit = v));

        refreshPc = PcSettingsSection.Build(options.Shutdown, advanced, () => Text = Title());
        advanced.Heading("UPS hardware");
        advanced.Controls.Add(upsSettings.Extra);
        Section(advanced, "Input source (teach while it is running)", Teach("Grid"), Teach("Generator"),
            Action("Forget", (_, _) => SourceDetector.Forget()));
        Section(advanced, "NUT server (experimental, used when no UPS is connected)", new Field(nutBox, 260));
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open", null, (_, _) => Restore());
        menu.Items.Add("History files", null, (_, _) =>
        {
            Directory.CreateDirectory(DataFolder);
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(DataFolder) { UseShellExecute = true });
        });
        menu.Items.Add("Exit", null, (_, _) => { exiting = true; tray.Visible = false; Close(); Application.Exit(); });
        foreach (ToolStripItem item in menu.Items) item.Tag = item.Text;
        tray.ContextMenuStrip = menu;
        tray.MouseClick += (_, e) => { if (e.Button == MouseButtons.Left) Restore(); };
        FormClosing += (_, e) =>
        {
            if (!exiting && e.CloseReason == CloseReason.UserClosing) { e.Cancel = true; Hide(); }
            else tray.Visible = false;
        };
    }

    // The events file, or its folder while nothing has happened yet.
    static void OpenLog()
    {
        try
        {
            Directory.CreateDirectory(DataFolder);
            var file = Path.Combine(DataFolder, "events.csv");
            System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(File.Exists(file) ? file : DataFolder) { UseShellExecute = true });
        }
        catch (Exception e) { Loc.Show(e.Message); }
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
        if (ups != null && ups.TryGetValue("line", out var source)) tip += " | " + source;
        if (low) tip += " | Battery low";
        if (fault) tip += " | Fault";
        if (bypass) tip += " | Bypass";
        if (test) tip += " | Test";
        if (ups != null) tip += $"\nIn {ups["in"]} | Load {ups["load"]}";
        if (b.TryGetValue("bcur", out var current)) tip += "\nCurrent " + current;
        if (b.TryGetValue("brem", out var left)) tip += " | " + left;
        tip = Loc.T(tip);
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
        using (var cut = new Region(level)) g.ExcludeClip(cut); // was never released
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
        Check(Num("bsoc") <= Prefs.SocLimit, "Battery charge low");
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
        float limit = Prefs.DiffLimit / 1000f; // the slider in Settings
        if (diff == null || diff < limit * 0.7f) { diffSince = null; diffAlarm = false; }
        else if (diff <= limit) diffSince = null;
        else
        {
            diffSince ??= DateTime.UtcNow;
            if (DateTime.UtcNow - diffSince >= TimeSpan.FromMinutes(2)) diffAlarm = true;
        }
        return diffAlarm;
    }

    static string DataFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "LithiumUPS");

    void Restore() { Show(); WindowState = FormWindowState.Normal; Activate(); }

    // Shows the alert and keeps it in events.csv.
    void Alert(string text)
    {
        if (Prefs.Alerts) tray.ShowBalloonTip(5000, "LithiumUPS", Loc.T(text), ToolTipIcon.Warning); // the log is kept either way
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.AppendAllText(Path.Combine(DataFolder, "events.csv"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss},{text}\n");
        }
        catch (Exception) { } // the log must never stop monitoring
    }

    DateTime lastPoint, lastDraw;

    void Track(Dictionary<string, string>? d)
    {
        var now = d?["flags"] ?? "";
        if (flags != "" && now == "") Alert("UPS connection lost");
        if (d == null) { flags = ""; board.Hz.Clear(); return; }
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
            board.Hz.Add(Num("freq"));
            if (board.Hz.Count > 30) board.Hz.RemoveAt(0);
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
        MinimumSize = new Size(800, 480);
        // Never taller or wider than the screen, so nothing hides behind the taskbar.
        Load += (_, _) =>
        {
            var area = Screen.FromControl(this).WorkingArea;
            Size = new Size(Math.Min(Width, area.Width), Math.Min(Height, area.Height));
            Location = new Point(area.X + (area.Width - Width) / 2, area.Y + (area.Height - Height) / 2);
        };
        Font = new Font(Loc.Face, 10);
        Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath)!;
        tray.Icon = Icon;
        board = new Board { Dock = DockStyle.Fill };
        details = new DetailsBoard(() => board.Data) { Dock = DockStyle.Fill, Visible = false };
        nav = new FlowLayoutPanel { Dock = DockStyle.Bottom, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Tag = "nav" };
        // The same three tabs as the phone, in a column no wider than the pages.
        foreach (var name in new[] { "Home", "Details", "Settings" })
        {
            var item = new Btn { Text = name, Nav = true, Selected = name == "Home" };
            item.Click += (_, _) => Open(name);
            tabs.Add(item);
            nav.Controls.Add(item);
        }
        float scale = DeviceDpi / 96f;
        nav.Height = (int)(60 * scale);
        foreach (var item in tabs) { item.Height = (int)(40 * scale); item.Margin = new Padding(0, 0, 8, 0); }
        void Spread()
        {
            int side = Math.Max(8, (nav.ClientSize.Width - (int)(600 * scale)) / 2);
            nav.Padding = new Padding(side, 8, side, 8);
            int width = Math.Max(96, (nav.ClientSize.Width - side * 2) / 3 - 8);
            foreach (var item in tabs) item.Width = width;
        }
        nav.SizeChanged += (_, _) => Spread();
        Spread();
        // The Bluetooth chip on Home opens its setting.
        board.BluetoothClicked += () => { Open("Settings"); options.Pick(options.Battery); };
        // "Needs review" opens Details, as on the phone.
        board.ReviewClicked += () => Open("Details");
        Controls.Add(board);
        Controls.Add(details);
        Controls.Add(options);
        Controls.Add(nav);
        Setup();
        Theme.Apply(this);
        ApplyLanguage();
        Shown += (_, _) => Start();
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);

    // Freezes the window while every control is rebuilt, then paints the result once.
    void SwitchLanguage()
    {
        const int WM_SETREDRAW = 0x000B;
        if (!Visible) { ApplyLanguage(); return; }
        SendMessage(base.Handle, WM_SETREDRAW, IntPtr.Zero, IntPtr.Zero);
        try { ApplyLanguage(); }
        finally
        {
            SendMessage(base.Handle, WM_SETREDRAW, (IntPtr)1, IntPtr.Zero);
            Refresh();
        }
    }

    // Switches language and direction in place, without restarting.
    void ApplyLanguage()
    {
        SuspendLayout();
        Font = new Font(Loc.Face, 10);
        nav.RightToLeft = options.RightToLeft = board.RightToLeft = details.RightToLeft = Loc.Direction;
        Retext(options);
        upsSettings.Build();
        macBox.PlaceholderText = Loc.T("Searching for the battery…");
        // A MAC address always reads left to right.
        macBox.RightToLeft = macBox.Text == "" ? Loc.Direction : RightToLeft.No;
        refreshPc();
        bleStatus.Text = Loc.T(bleState);
        foreach (var page in options.Controls.OfType<Page>())
            foreach (var row in page.Controls.OfType<Row>()) row.PerformLayout();
        if (tray.ContextMenuStrip is { } menu)
        {
            menu.RightToLeft = Loc.Direction;
            foreach (ToolStripItem item in menu.Items) item.Text = Loc.T((string)item.Tag!);
        }
        trayState = "";
        ResumeLayout(true);
        options.PerformLayout();
        Invalidate(true);
    }

    // Texts built once keep their English key in Tag.
    static void Retext(Control parent)
    {
        foreach (Control c in parent.Controls)
        {
            if (c is Label { Tag: string key } label)
            {
                label.Text = Loc.T(key);
                if (label.Font.Bold) label.Font = new Font(Loc.Face, 10.5f, FontStyle.Bold);
            }
            if (c is TextBox { Tag: string hint } box) box.PlaceholderText = Loc.T(hint);
            c.Invalidate();
            Retext(c);
        }
    }

    void Open(string name)
    {
        foreach (var tab in tabs) { tab.Selected = tab.Text == name; tab.Invalidate(); }
        board.Visible = name == "Home";
        details.Visible = name == "Details";
        options.Visible = name == "Settings";
        if (name == "Settings") _ = upsSettings.Reload();
    }

    // Reads which operating mode is enabled. "" means unknown.
    static string ReadMode()
    {
        var f = Ups.Query("QFLAG");
        int split = f.IndexOf('D');
        if (!f.StartsWith("(E") || split < 2) return "";
        var on = f[2..split];
        return on.Contains('v') ? "Converter" : on.Contains('e') ? "ECO" : "Normal";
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
    readonly SourceDetector line = new();

    Button Teach(string name) => Action("This is " + name.ToLowerInvariant(), (_, _) =>
        Loc.Show(line.Learn(name) ? name + " saved" : "Wait for one minute of steady input, then try again", "LithiumUPS"));


    readonly List<(DateTime At, float Amps)> drawSamples = new();

    // Only a discharge lasting 30 s counts (its median), not the current while mains switches back.
    void MeasureDraw(float amps)
    {
        if (amps >= -0.3f) { drawSamples.Clear(); return; }
        drawSamples.Add((DateTime.UtcNow, -amps));
        if (DateTime.UtcNow - drawSamples[0].At < TimeSpan.FromSeconds(30)) return;
        Prefs.LastDraw = drawSamples.Select(x => x.Amps).OrderBy(x => x).ElementAt(drawSamples.Count / 2);
        drawSamples.Clear();
    }

    async Task Poll()
    {
        while (!IsDisposed)
        {
            try
            {
                Dictionary<string, string>? data = null;
                try { data = await Task.Run(Ups.Read); } catch (Exception) { }
                // No UPS on this PC: read a NUT server, when one is set.
                var nut = nutBox.Text.Trim();
                if (data == null && nut != "") data = await Task.Run(() => NutClient.Read(nut));
                if (IsDisposed) return;
                var battery = FreshBms();
                var sources = Sources(data);
                if (line.Add(data)) Alert("Now on " + line.Source.ToLowerInvariant());
                if (data != null && line.Source != "")
                {
                    data["line"] = line.Source;
                    if (line.Stats != "") data["linestat"] = line.Stats;
                }
                if (data != null && DateTime.UtcNow - lastMode > TimeSpan.FromSeconds(10))
                {
                    mode = await Task.Run(ReadMode);
                    lastMode = DateTime.UtcNow;
                    if (IsDisposed) return;
                }
                if (data != null && mode != "") data["mode"] = mode;
                var previous = board.Data;
                board.Data = (data ?? new()).Concat(battery).Concat(sources).ToDictionary(x => x.Key, x => x.Value);
                Track(data);
                board.TrackOutage(data == null ? null : Power.Look(battery, data).OnBattery);
                // Kept here, not in the drawing code: the window may be hidden during the outage.
                if (data != null && Power.Look(battery, data).OnBattery && battery.TryGetValue("bcur", out var bcur)
                    && float.TryParse(bcur.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var amps))
                    MeasureDraw(amps);
                else drawSamples.Clear();
                // Redraw only when something changed, so the page does not flicker or stutter.
                if (previous.Count != board.Data.Count || previous.Except(board.Data).Any() || DateTime.UtcNow - lastDraw > TimeSpan.FromSeconds(2))
                {
                    lastDraw = DateTime.UtcNow;
                    if (Visible && board.Visible) board.Invalidate(); // nothing to draw when hidden
                }
                guard.Check(data, battery);
                UpdateTray(battery.Concat(sources).ToDictionary(x => x.Key, x => x.Value), data);
                TrackBattery(battery);
                json = JsonSerializer.Serialize((data ?? new()).Concat(battery).Concat(sources).ToDictionary(x => x.Key, x => x.Value));
                CloudSync.Push(board.Data, pin);
                bleStatus.Text = Loc.T(PcFresh ? "Battery connected" : PhoneFresh ? "Reading the battery from the phone" : bleState);
            }
            catch (Exception e) { Program.Log(e); } // skip this round, keep updating
            await Task.Delay(500);
        }
    }

    static string AddressText(ulong address) =>
        string.Join(":", Enumerable.Range(0, 6).Select(i => address.ToString("X12").Substring(i * 2, 2)));

    static bool LoadBtOn() => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\LithiumUPS", "PcBt", 1) is not 0;

    // Lists nearby Bluetooth devices; likely batteries are marked and listed first.
    void PickDevice()
    {
        float s = DeviceDpi / 96f;
        using var box = new Form { Text = Loc.T("Choose the battery"), ClientSize = new Size((int)(380 * s), (int)(420 * s)),
            StartPosition = FormStartPosition.CenterParent, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false,
            MinimizeBox = false, ShowInTaskbar = false, RightToLeft = Loc.Direction, Font = new Font(Loc.Face, 10.5f), Padding = new Padding(12) };
        var list = new ListBox { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false };
        var state = new Label { Dock = DockStyle.Top, Height = (int)(32 * s) };
        var again = new Btn { Text = "Search again", Dock = DockStyle.Bottom };
        var automatic = new Btn { Text = "Automatic", Dock = DockStyle.Bottom, DialogResult = DialogResult.Retry };
        var use = new Btn { Text = "Use this device", Primary = true, Dock = DockStyle.Bottom, DialogResult = DialogResult.OK };
        var found = new List<(ulong Address, string Name, bool Likely)>();
        void Fill(List<(ulong Address, string Name, bool Likely)> next)
        {
            if (box.IsDisposed) return;
            // The chosen device stays selected when the list is refreshed.
            ulong? chosen = list.SelectedIndex >= 0 && list.SelectedIndex < found.Count ? found[list.SelectedIndex].Address : null;
            found = next;
            list.BeginUpdate();
            list.Items.Clear();
            foreach (var d in found)
                list.Items.Add((d.Name == "" ? AddressText(d.Address) : d.Name) + (d.Likely ? "  ● BMS" : ""));
            list.SelectedIndex = found.FindIndex(d => d.Address == chosen);
            list.EndUpdate();
        }
        async Task Search()
        {
            again.Enabled = false;
            state.Text = Loc.T("Searching for the battery…");
            list.Items.Clear();
            found.Clear();
            var live = new Progress<List<(ulong Address, string Name, bool Likely)>>(Fill);
            try { var all = await Task.Run(() => BmsBle.Scan(live)); Fill(all); }
            catch (Exception) { }
            if (box.IsDisposed) return;
            state.Text = found.Count == 0 ? Loc.T("Bluetooth is off or missing") : "";
            again.Enabled = true;
        }
        again.Click += async (_, _) => await Search();
        list.DoubleClick += (_, _) => { if (list.SelectedIndex >= 0) box.DialogResult = DialogResult.OK; };
        // The last control added docks first.
        box.Controls.AddRange(new Control[] { list, state, use, automatic, again });
        Theme.Apply(box);
        box.Shown += async (_, _) => await Search();
        var result = box.ShowDialog(this);
        if (result == DialogResult.Retry) macBox.Text = "";
        else if (result == DialogResult.OK && list.SelectedIndex >= 0 && list.SelectedIndex < found.Count)
            macBox.Text = AddressText(found[list.SelectedIndex].Address);
        else return;
        pcAt = default; // readings of the previous device no longer count
        bleState = "Searching for the battery…";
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
            try
            {
                if (!btOn)
                {
                    pcAt = default;
                    bleState = "PC Bluetooth is off";
                    await Task.Delay(1000);
                    continue;
                }
                var text = LoadMac().Replace(":", "").Replace("-", "");
                if (text == "")
                {
                    // No address yet: find the battery and keep the first one that answers with valid data.
                    try
                    {
                        var found = await Task.Run(() => BmsBle.Scan());
                        foreach (var candidate in found.Where(d => d.Likely).Select(d => d.Address))
                        {
                            Dictionary<string, string>? data = null;
                            try { data = await Task.Run(() => BmsBle.ReadOnce(candidate)); } catch (Exception) { }
                            if (data == null || IsDisposed || !btOn || LoadMac() != "") continue;
                            pcBms = data; pcAt = DateTime.UtcNow;
                            macBox.Text = AddressText(candidate);
                            break;
                        }
                        if (LoadMac() == "") bleState = "Battery not found. Keep it near and close the JK app.";
                    }
                    catch (Exception) { bleState = "Bluetooth is off or missing"; }
                                    }
                else if (text.Length == 12 && ulong.TryParse(text, NumberStyles.HexNumber, null, out var address))
                {
                    try
                    {
                        var data = await Task.Run(() => BmsBle.ReadOnce(address));
                        if (data != null && btOn && LoadMac().Replace(":", "").Replace("-", "") == text) { pcBms = data; pcAt = DateTime.UtcNow; }
                        else if (data == null) bleState = "Battery not answering. Keep it near and close the JK app.";
                    }
                    catch (Exception) { bleState = "Battery not answering. Keep it near and close the JK app."; }
                }
            }
            catch (Exception e) { Program.Log(e); } // skip this round, keep updating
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
                try
                {
                    var r = await udp.ReceiveAsync();
                    if (Encoding.ASCII.GetString(r.Buffer) == "LITHIUMUPS?")
                        await udp.SendAsync(Encoding.ASCII.GetBytes("LITHIUMUPS"), r.RemoteEndPoint);
                }
                catch (SocketException) { await Task.Delay(1000); }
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

    string ReceiveBms(string query, string body)
    {
        var q = Query(query);
        if (!PinOk(q.GetValueOrDefault("pin"))) return "{\"result\":\"bad pin\"}";
        var next = new Dictionary<string, string>();
        foreach (var (from, to, unit) in new[] { ("soc", "bsoc", " %"), ("v", "bvolt", " V"), ("a", "bcur", " A"),
            ("d", "bdiff", " V"), ("t", "btemp", " °C"), ("r", "brem", " Ah"), ("e", "berr", "") })
            if (q.TryGetValue(from, out var value) && double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                next[to] = value + unit;
        // Cells, protection settings and BMS information, as the phone read them.
        try
        {
            if (body.Length > 0 && JsonSerializer.Deserialize<Dictionary<string, string>>(body) is { } more)
                foreach (var (key, value) in more)
                    if (value is { Length: <= 100 } && System.Text.RegularExpressions.Regex.IsMatch(key, @"^[xsi]_[a-z0-9_]{1,20}\z"))
                        next[key] = value;
        }
        catch (JsonException) { } // the basic values still count
        phoneAt = DateTime.UtcNow;
        phoneBms = next;
        return "{}";
    }

    bool PcFresh => (DateTime.UtcNow - pcAt).TotalSeconds < 30;
    bool PhoneFresh => (DateTime.UtcNow - phoneAt).TotalSeconds < 15;

    // PC Bluetooth first, then the phone. Never mix the two.
    Dictionary<string, string> FreshBms() => PcFresh ? pcBms : PhoneFresh ? phoneBms : new();

    SocEstimator? soc;

    // Each source's percentage, kept apart so the user can compare them.
    // The UPS estimate never goes into bsoc, so it cannot trigger alerts or PC shutdown.
    Dictionary<string, string> Sources(Dictionary<string, string>? ups)
    {
        var s = new Dictionary<string, string>();
        if (PcFresh && pcBms.TryGetValue("bsoc", out var pc)) s["psoc"] = pc;
        if (PhoneFresh && phoneBms.TryGetValue("bsoc", out var phone)) s["msoc"] = phone;
        if (ups != null && (soc ??= new SocEstimator(DataFolder)).Update(ups, FreshBms()) is int e) s["usoc"] = e + " %";
        s["bsrc"] = s.ContainsKey("psoc") ? "pc" : s.ContainsKey("msoc") ? "phone" : s.ContainsKey("usoc") ? "ups" : "";
        return s;
    }

    // "/" returns readings; "/cmd?c=T&pin=123456" sends an allowed command.
    string HandleRequest(string request)
    {
        var parts = request.Split(' ');
        if (parts.Length > 1 && parts[1].StartsWith("/bms?")) 
        {
            int body = request.IndexOf("\r\n\r\n", StringComparison.Ordinal);
            return ReceiveBms(parts[1][5..], body < 0 ? "" : request[(body + 4)..]);
        }
        if (parts.Length > 1 && (parts[1].StartsWith("/opt?") || parts[1].StartsWith("/set?"))) return PhoneOptions(parts[1]);
        if (parts.Length < 2 || !parts[1].StartsWith("/cmd?")) return json;
        var q = Query(parts[1][5..]);
        var c = q.GetValueOrDefault("c");
        if (!PinOk(q.GetValueOrDefault("pin")) || c is not ("Q" or "T" or "CT"))
            return "{\"result\":\"rejected: check PIN\"}";
        try { Ups.Send(c); return "{\"result\":\"sent\"}"; }
        catch (IOException e) { return JsonSerializer.Serialize(new { result = e.Message }); } // says why it was refused
        catch (Exception) { return "{\"result\":\"UPS error\"}"; }
    }

    // All UPS settings, as on the PC. Needs the key; the phone confirms every change.
    const string PhoneCodes = "ENABPRCDSOFGVLJW";

    static readonly (string Query, string Min, string Max, string Format, decimal Low, decimal High)[] PhoneLimits =
    {
        ("QHE", "HEL", "HEH", "000", 110, 300),
        ("QFRE", "FREL", "FREH", "00.0", 40, 70),
        ("QBYV", "PLV", "PHV", "000", 110, 300),
        ("QBYF", "PSF", "PGF", "00.0", 40, 70),
    };

    static string[] Words(string reply) => reply.TrimStart('(').Split(' ', StringSplitOptions.RemoveEmptyEntries);

    // Returns (min, max), or null. The UPS replies "(maximum minimum".
    static (decimal Min, decimal Max)? ReadLimit(string query)
    {
        var p = Words(Ups.Query(query));
        var c = CultureInfo.InvariantCulture;
        return p.Length == 2 && decimal.TryParse(p[0], NumberStyles.Number, c, out var max) && decimal.TryParse(p[1], NumberStyles.Number, c, out var min)
            ? (min, max) : null;
    }

    static bool SettingAllowed(string c)
    {
        if (c == "PF") return true;
        if (c.Length == 3 && c[..2] is "PE" or "PD") return PhoneCodes.Contains(c[2]);
        if (System.Text.RegularExpressions.Regex.IsMatch(c, @"^(BATN[1-9]|BATGN\d\d)\z")) return c != "BATGN00";
        foreach (var l in PhoneLimits)
            foreach (var (command, isMin) in new[] { (l.Min, true), (l.Max, false) })
            {
                if (!c.StartsWith(command) || !decimal.TryParse(c[command.Length..], NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out var v)) continue;
                return v >= l.Low && v <= l.High && ReadLimit(l.Query) is var (min, max) && (isMin ? v < max : v > min);
            }
        return false;
    }

    // "/opt?pin=" lists the settings; "/set?c=PEA&pin=" changes one.
    string PhoneOptions(string url)
    {
        var q = Query(url[5..]);
        if (!PinOk(q.GetValueOrDefault("pin"))) return "{\"result\":\"rejected: check PIN\"}";
        if (url.StartsWith("/set?"))
        {
            var c = q.GetValueOrDefault("c") ?? "";
            if (!SettingAllowed(c)) return "{\"result\":\"Invalid value\"}";
            var reply = Ups.Query(c);
            return JsonSerializer.Serialize(new { result = reply.Contains("ACK") ? "done" : "The UPS rejected the change" });
        }
        // QFLAG reply: "(E<enabled>D<disabled>".
        var flags = Ups.Query("QFLAG");
        int split = flags.IndexOf('D');
        if (!flags.StartsWith("(E") || split < 0) return "{\"result\":\"UPS settings not available\"}";
        var options = new Dictionary<string, bool>();
        foreach (var code in PhoneCodes)
        {
            char letter = char.ToLowerInvariant(code);
            if (flags[2..split].Contains(letter)) options[code.ToString()] = true;
            else if (flags[(split + 1)..].Contains(letter)) options[code.ToString()] = false;
        }
        var limits = new Dictionary<string, decimal>();
        foreach (var l in PhoneLimits)
            if (ReadLimit(l.Query) is var (min, max)) { limits[l.Min] = min; limits[l.Max] = max; }
        // QBV reply: "(voltage count groups percent minutes".
        var qbv = Words(Ups.Query("QBV"));
        if (qbv.Length >= 3 && int.TryParse(qbv[1], out var count) && int.TryParse(qbv[2], out var groups))
        {
            limits["BATN"] = count;
            limits["BATGN"] = groups;
        }
        return JsonSerializer.Serialize(new { result = "ok", options, limits });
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
                    // A POST from the phone carries the whole BMS reading, so read until the body is complete.
                    var request = new byte[16384];
                    int n = 0, need = -1;
                    while (n < request.Length)
                    {
                        int got = stream.Read(request, n, request.Length - n);
                        if (got <= 0) break;
                        n += got;
                        int end = request.AsSpan(0, n).IndexOf("\r\n\r\n"u8);
                        if (end < 0) continue;
                        if (need < 0)
                        {
                            var length = System.Text.RegularExpressions.Regex.Match(Encoding.ASCII.GetString(request, 0, end), @"(?i)content-length:\s*(\d{1,5})");
                            need = end + 4 + (length.Success ? int.Parse(length.Groups[1].Value) : 0);
                        }
                        if (n >= need) break;
                    }
                    var body = Encoding.UTF8.GetBytes(HandleRequest(Encoding.UTF8.GetString(request, 0, n)));
                    stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                    stream.Write(body);
                }
                catch (Exception) { } // one bad request must not stop the server
            }
        }
        catch (SocketException e) { BeginInvoke(() => Loc.Show("Server error: " + e.Message)); }
    }
}

