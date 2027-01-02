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
        var cancel = new Button { Text = Loc.T("Cancel"), Dock = DockStyle.Bottom, Height = 44 };
        var timer = new System.Windows.Forms.Timer { Interval = 1000 };
        void Show() => label.Text = Loc.T((s.Sleep ? "PC will sleep in " : "PC will shut down in ") + left + " seconds");
        timer.Tick += (_, _) => { left--; Show(); if (left <= 0) { fire = true; form.Close(); } };
        cancel.Click += (_, _) => form.Close();
        form.FormClosed += (_, _) =>
        {
            timer.Dispose();
            warning = null;
            if (!fire) { Run(s.CancelFile); return; }
            if (s.Sleep) { Application.SetSuspendState(PowerState.Suspend, false, false); return; }
            // S02: the UPS output goes off after 2 minutes and returns with mains.
            if (s.UpsOff)
            {
                try { Ups.Query("S02"); }
                catch (Exception e) { Program.Log(e); } // the PC still shuts down
            }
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

// Settings only a PC has. Every change is saved at once.
static class PcSettingsSection
{
    // Returns what to run after a language change.
    public static Action Build(Page shutdown, Page advanced, Action saved)
    {
        var s = PcSettings.Load();
        var refresh = () => { };
        void Store() { s.Save(); refresh(); saved(); }

        Row Add(Page page, string name, Control c, string note = "")
        {
            var row = new Row(name, c, note);
            page.Controls.Add(row);
            return row;
        }
        Row Check(string name, bool value, Action<bool> set, string note = "")
        {
            var c = new Toggle { On = value };
            c.Click += (_, _) => { set(c.On = !c.On); Store(); };
            return Add(shutdown, name, c, note);
        }
        Row Number(Page page, string name, int value, int max, Action<int> set, string note = "")
        {
            var c = new Num { Maximum = max, Value = value };
            c.Changed += () => { set((int)c.Value); Store(); };
            return Add(page, name, c, note);
        }
        void Input(string name, string value, Action<string> set, string hint = "", bool date = false)
        {
            var c = new TextBox { Text = value, PlaceholderText = Loc.T(hint), Tag = hint };
            var field = new Field(c);
            Add(advanced, name, field);
            c.TextChanged += (_, _) =>
            {
                var text = c.Text.Trim();
                // A half typed or wrong date is not saved: it would silently turn the reminder off.
                if (date && text != "" && !DateTime.TryParseExact(text, "yyyy-MM-dd",
                        System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _))
                {
                    c.ForeColor = Color.FromArgb(251, 113, 133);
                    return;
                }
                c.ForeColor = Theme.Ink;
                set(text);
                Store();
            };
        }

        shutdown.Heading("PC shutdown on power cut");
        var summary = new Label { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 0, 0, 8) };
        shutdown.Controls.Add(summary);
        Check("Shut down after a time", s.AfterOn, v => s.AfterOn = v, "Counts from the moment mains is lost.");
        var minutes = Number(shutdown, "Minutes", s.AfterMinutes, 999, v => s.AfterMinutes = v, "Default: 10");
        Check("Shut down at charge level (BMS)", s.SocOn, v => s.SocOn = v, "Needs the battery Bluetooth.");
        var percent = Number(shutdown, "Percent", s.Soc, 100, v => s.Soc = v, "Default: 20");
        Check("Shut down on UPS low battery", s.OnLow, v => s.OnLow = v);
        shutdown.Heading("When shutting down");
        var sleep = Check("Sleep instead of shutdown", s.Sleep, v => s.Sleep = v);
        var upsOff = Check("Also turn the UPS off", s.UpsOff, v => s.UpsOff = v, "Power to everything on the UPS will stop.");
        var warning = Number(shutdown, "Warning seconds", s.WarnSeconds, 600, v => s.WarnSeconds = v, "Time to cancel. Default: 30");
        minutes.Child = percent.Child = true;

        advanced.Heading("Run a file");
        Input("Run file before shutdown", s.RunFile, v => s.RunFile = v, "Optional: full file path");
        Input("Run file on cancel", s.CancelFile, v => s.CancelFile = v, "Optional: full file path");
        advanced.Heading("Purchase info");
        Input("UPS alias", s.Alias, v => s.Alias = v, "Example: Office UPS");
        Input("UPS P/N", s.PartNumber, v => s.PartNumber = v);
        Input("UPS purchase date (yyyy-mm-dd)", s.UpsBought, v => s.UpsBought = v, "Example: 2026-01-31", true);
        Number(advanced, "UPS warranty (years)", s.UpsWarrantyYears, 50, v => s.UpsWarrantyYears = v, "0 = not set");
        Input("Battery purchase date (yyyy-mm-dd)", s.BatteryBought, v => s.BatteryBought = v, "Example: 2026-01-31", true);
        Number(advanced, "Battery warranty (years)", s.BatteryWarrantyYears, 50, v => s.BatteryWarrantyYears = v, "0 = not set");
        Number(advanced, "Battery lifecycle (months)", s.BatteryLifeMonths, 600, v => s.BatteryLifeMonths = v, "0 = no replacement reminder");

        refresh = () =>
        {
            minutes.Active = s.AfterOn;
            percent.Active = s.SocOn;
            bool any = s.AfterOn || s.SocOn || s.OnLow;
            sleep.Active = warning.Active = any;
            upsOff.Active = any && !s.Sleep; // sleeping never turns the UPS off
            string L(string en, string ar) => Loc.Arabic ? ar : en;
            var when = new List<string>();
            if (s.AfterOn) when.Add(L($"after {s.AfterMinutes} min", $"بعد {s.AfterMinutes} دقيقة"));
            if (s.SocOn) when.Add(L($"at {s.Soc}% charge", $"عند شحن {s.Soc}%"));
            if (s.OnLow) when.Add(L("on UPS low battery", "عند ضعف بطارية الـUPS"));
            summary.Text = any ? L("Automatic shutdown: on, ", "الإطفاء التلقائي: شغال، ") + string.Join(L(" or ", " أو "), when)
                : L("Automatic shutdown: off. The PC will not shut down by itself.", "الإطفاء التلقائي: متوقف. الحاسبة ما راح تطفي وحدها.");
        };
        refresh();
        return refresh;
    }
}
