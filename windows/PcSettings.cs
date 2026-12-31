using System.Diagnostics;
using System.Text.Json;

// PC-side settings (like ViewPower "Local shutdown" and "Purchase information"). Everything is off by default.
class PcSettings
{
    public bool AfterOn { get; set; }
    public int AfterMinutes { get; set; } = 10;
    public bool SocOn { get; set; }
    public int Soc { get; set; } = 20;
    public bool OnLow { get; set; }
    public bool Sleep { get; set; }
    public bool UpsOff { get; set; }
    public int WarnSeconds { get; set; } = 30;
    public string RunFile { get; set; } = "";
    public string CancelFile { get; set; } = "";
    public string Alias { get; set; } = "";
    public string PartNumber { get; set; } = "";
    public string UpsBought { get; set; } = "";
    public int UpsWarrantyYears { get; set; }
    public string BatteryBought { get; set; } = "";
    public int BatteryWarrantyYears { get; set; }
    public int BatteryLifeMonths { get; set; }

    static readonly string Store = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "LithiumUPS", "pc.json");

    public static PcSettings Load()
    {
        try { return JsonSerializer.Deserialize<PcSettings>(File.ReadAllText(Store)) ?? new(); }
        catch (Exception) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Store)!);
        File.WriteAllText(Store, JsonSerializer.Serialize(this));
    }

    // Date is yyyy-MM-dd. Null when no reminder is set.
    public DateTime? BatteryDue() =>
        BatteryLifeMonths > 0 && DateTime.TryParse(BatteryBought, System.Globalization.CultureInfo.InvariantCulture, out var d)
            ? d.AddMonths(BatteryLifeMonths) : null;
}

// Shuts the PC down during an outage. Acts only on fresh UPS data, once per outage.
class ShutdownGuard
{
    DateTime? since;
    bool handled;
    Form? warning;

    static void Run(string file)
    {
        try { if (file != "") Process.Start(new ProcessStartInfo(file) { UseShellExecute = true }); }
        catch (Exception) { }
    }

    public void Check(Dictionary<string, string>? ups, Dictionary<string, string> battery)
    {
        if (ups == null) return;
        var flags = ups["flags"];
        if (flags[0] != '1')
        {
            since = null;
            handled = false;
            warning?.Close();
            return;
        }
        since ??= DateTime.UtcNow;
        if (handled) return;
        var s = PcSettings.Load();
        bool time = s.AfterOn && DateTime.UtcNow - since >= TimeSpan.FromMinutes(s.AfterMinutes);
        // The percentage comes from the BMS only; without it this rule does nothing.
        bool soc = s.SocOn && battery.TryGetValue("bsoc", out var v) && int.TryParse(v.Split(' ')[0], out var p) && p <= s.Soc;
        if (time || soc || (s.OnLow && flags[1] == '1')) Warn(s);
    }

    void Warn(PcSettings s)
    {
        handled = true;
        Run(s.RunFile);
        int left = Math.Max(10, s.WarnSeconds);
        bool fire = false;
        var form = new Form { Text = "LithiumUPS", ClientSize = new Size(440, 150), StartPosition = FormStartPosition.CenterScreen, TopMost = true, FormBorderStyle = FormBorderStyle.FixedDialog, MaximizeBox = false, MinimizeBox = false };
        var label = new Label { Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter, Font = new Font("Segoe UI", 12) };
        var cancel = new Button { Text = "Cancel | إلغاء", Dock = DockStyle.Bottom, Height = 44 };
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        void Show() => label.Text = (s.Sleep ? "الحاسبة راح تنام بعد " : "الحاسبة راح تطفي بعد ") + left + " ثانية";
        timer.Tick += (_, _) => { left--; Show(); if (left <= 0) { fire = true; form.Close(); } };
        cancel.Click += (_, _) => form.Close();
        form.FormClosed += (_, _) =>
        {
            timer.Dispose();
            warning = null;
            if (!fire) { Run(s.CancelFile); return; }
            if (s.Sleep) { Application.SetSuspendState(PowerState.Suspend, false, false); return; }
            // S02: the UPS output goes off after 2 minutes and returns with mains.
            if (s.UpsOff && !Ups.Query("S02").Contains("ACK")) { /* older models send no reply; the PC still shuts down */ }
            Process.Start("shutdown", "/s /t 0");
        };
        form.Controls.Add(label);
        form.Controls.Add(cancel);
        warning = form;
        Show();
        form.Show();
        timer.Start();
    }
}

class PcSettingsForm : Form
{
    public PcSettingsForm()
    {
        var s = PcSettings.Load();
        Text = "PC settings | إعدادات الحاسبة";
        ClientSize = new Size(620, 680);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(18, 24, 38);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        var list = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, AutoScroll = true, Padding = new Padding(16) };
        var apply = new List<Action>();

        void Title(string t)
        {
            var label = new Label { Text = t, AutoSize = true, ForeColor = Color.FromArgb(56, 189, 248), Margin = new Padding(3, 14, 3, 6) };
            list.Controls.Add(label);
            list.SetColumnSpan(label, 2);
        }
        void Row(string name, Control c)
        {
            list.Controls.Add(new Label { Text = name, Width = 320, Height = 28, TextAlign = ContentAlignment.MiddleLeft });
            list.Controls.Add(c);
        }
        void Check(string name, bool value, Action<bool> set)
        {
            var c = new CheckBox { Checked = value };
            apply.Add(() => set(c.Checked));
            Row(name, c);
        }
        void Number(string name, int value, int max, Action<int> set)
        {
            var c = new NumericUpDown { Maximum = max, Value = Math.Clamp(value, 0, max), Width = 100 };
            apply.Add(() => set((int)c.Value));
            Row(name, c);
        }
        void Input(string name, string value, Action<string> set)
        {
            var c = new TextBox { Text = value, Width = 220 };
            apply.Add(() => set(c.Text.Trim()));
            Row(name, c);
        }

        Title("إطفاء الحاسبة وقت انقطاع الكهرباء");
        Check("Shut down after a time | بعد مدة", s.AfterOn, v => s.AfterOn = v);
        Number("Minutes | دقائق", s.AfterMinutes, 999, v => s.AfterMinutes = v);
        Check("Shut down at charge level (BMS) | عند نسبة", s.SocOn, v => s.SocOn = v);
        Number("Percent | النسبة", s.Soc, 100, v => s.Soc = v);
        Check("Shut down on UPS low battery | بطارية واطية", s.OnLow, v => s.OnLow = v);
        Check("Sleep instead of shutdown | نوم بدل الإطفاء", s.Sleep, v => s.Sleep = v);
        Check("Also turn the UPS off | طفي اليو بي اس هم", s.UpsOff, v => s.UpsOff = v);
        Number("Warning seconds | مدة التنبيه", s.WarnSeconds, 600, v => s.WarnSeconds = v);
        Input("Run file before shutdown | ملف يتشغل", s.RunFile, v => s.RunFile = v);
        Input("Run file on cancel | ملف عند الإلغاء", s.CancelFile, v => s.CancelFile = v);
        Title("معلومات الشراء");
        Input("UPS alias | اسم الجهاز", s.Alias, v => s.Alias = v);
        Input("UPS P/N", s.PartNumber, v => s.PartNumber = v);
        Input("UPS purchase date (yyyy-mm-dd)", s.UpsBought, v => s.UpsBought = v);
        Number("UPS warranty (years)", s.UpsWarrantyYears, 50, v => s.UpsWarrantyYears = v);
        Input("Battery purchase date (yyyy-mm-dd)", s.BatteryBought, v => s.BatteryBought = v);
        Number("Battery warranty (years)", s.BatteryWarrantyYears, 50, v => s.BatteryWarrantyYears = v);
        Number("Battery lifecycle (months) | عمر البطارية", s.BatteryLifeMonths, 600, v => s.BatteryLifeMonths = v);

        var save = new Button { Text = "Save | حفظ", Dock = DockStyle.Bottom, Height = 44, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 99, 235) };
        save.FlatAppearance.BorderSize = 0;
        save.Click += (_, _) =>
        {
            apply.ForEach(a => a());
            // A mistyped date would silently turn the reminder off.
            if (new[] { s.UpsBought, s.BatteryBought }.Any(d => d != "" && !DateTime.TryParseExact(d, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)))
            {
                MessageBox.Show("اكتب التاريخ هيچ: 2026-12-31");
                return;
            }
            s.Save();
            Close();
        };
        Controls.Add(list);
        Controls.Add(save);
    }
}
