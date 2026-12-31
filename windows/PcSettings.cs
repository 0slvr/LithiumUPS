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
    public event Action? Saved;

    public PcSettingsForm()
    {
        var s = PcSettings.Load();
        Text = Loc.T("PC settings");
        RightToLeft = Loc.Direction;
        Font = new Font(Loc.Face, 10);
        var list = new Page();
        var apply = new List<Action>();

        void Title(string t) => list.Heading(t);
        void Add(string name, Control c, string note = "") => list.Controls.Add(new Row(name, c, note));
        void Check(string name, bool value, Action<bool> set, string note = "")
        {
            var c = new Toggle { On = value };
            c.Click += (_, _) => c.On = !c.On;
            apply.Add(() => set(c.On));
            Add(name, c, note);
        }
        void Number(string name, int value, int max, Action<int> set, string note = "")
        {
            var c = new Num { Maximum = max, Value = value };
            apply.Add(() => set((int)c.Value));
            Add(name, c, note);
        }
        void Input(string name, string value, Action<string> set, string hint = "")
        {
            var c = new TextBox { Text = value, PlaceholderText = Loc.T(hint) };
            apply.Add(() => set(c.Text.Trim()));
            Add(name, new Field(c));
        }

        Title("PC shutdown on power cut");
        list.Controls.Add(new Label { AutoSize = true, MaximumSize = new Size(520, 0), Margin = new Padding(0, 0, 0, 8), Text = Loc.T("Choose when to shut down, then press Save at the bottom.") });
        Check("Shut down after a time", s.AfterOn, v => s.AfterOn = v, "Counts from the moment mains is lost.");
        Number("Minutes", s.AfterMinutes, 999, v => s.AfterMinutes = v, "Default: 10");
        Check("Shut down at charge level (BMS)", s.SocOn, v => s.SocOn = v, "Needs the battery Bluetooth.");
        Number("Percent", s.Soc, 100, v => s.Soc = v, "Default: 20");
        Check("Shut down on UPS low battery", s.OnLow, v => s.OnLow = v);
        Check("Sleep instead of shutdown", s.Sleep, v => s.Sleep = v);
        Check("Also turn the UPS off", s.UpsOff, v => s.UpsOff = v, "Power to everything on the UPS will stop.");
        Number("Warning seconds", s.WarnSeconds, 600, v => s.WarnSeconds = v, "Time to cancel. Default: 30");
        Input("Run file before shutdown", s.RunFile, v => s.RunFile = v, "Optional: full file path");
        Input("Run file on cancel", s.CancelFile, v => s.CancelFile = v, "Optional: full file path");
        var cloud = CloudConfig.Load();
        Title("Remote access");
        var email = new TextBox { Text = cloud.Email, PlaceholderText = "name@example.com" };
        var password = new TextBox { UseSystemPasswordChar = true };
        Add("Email", new Field(email));
        Add("Password", new Field(password), "At least 6 characters.");
        void Account(string name, Func<Task<string>> run)
        {
            var b = new Btn { Text = name, Width = 160 };
            b.Click += async (_, _) =>
            {
                b.Enabled = false;
                var error = await run();
                if (IsDisposed) return;
                b.Enabled = true;
                password.Text = "";
                Loc.Show(error == "" ? "Done" : error);
            };
            list.Controls.Add(b);
        }
        Account("Sign in", () => CloudSync.SignIn(email.Text.Trim(), password.Text, false));
        Account("Create account", () => CloudSync.SignIn(email.Text.Trim(), password.Text, true));
        Account("Sign in with Google", async () =>
        {
            using var stop = new CancellationTokenSource();
            FormClosed += (_, _) => { try { stop.Cancel(); } catch (ObjectDisposedException) { } };
            var error = await CloudSync.SignInGoogle(stop.Token);
            if (error == "" && !IsDisposed) email.Text = CloudConfig.Load().Email;
            return error;
        });
        Account("Sign out", () => { CloudSync.SignOut(); email.Text = ""; return Task.FromResult(""); });
        Title("Purchase info");
        Input("UPS alias", s.Alias, v => s.Alias = v, "Example: Office UPS");
        Input("UPS P/N", s.PartNumber, v => s.PartNumber = v);
        Input("UPS purchase date (yyyy-mm-dd)", s.UpsBought, v => s.UpsBought = v, "Example: 2026-01-31");
        Number("UPS warranty (years)", s.UpsWarrantyYears, 50, v => s.UpsWarrantyYears = v, "0 = not set");
        Input("Battery purchase date (yyyy-mm-dd)", s.BatteryBought, v => s.BatteryBought = v, "Example: 2026-01-31");
        Number("Battery warranty (years)", s.BatteryWarrantyYears, 50, v => s.BatteryWarrantyYears = v, "0 = not set");
        Number("Battery lifecycle (months)", s.BatteryLifeMonths, 600, v => s.BatteryLifeMonths = v, "0 = no replacement reminder");

        var save = new Btn { Text = "Save", Primary = true, Width = 160, Margin = new Padding(0, 16, 0, 0) };
        save.Click += (_, _) =>
        {
            apply.ForEach(a => a());
            // A mistyped date would silently turn the reminder off.
            if (new[] { s.UpsBought, s.BatteryBought }.Any(d => d != "" && !DateTime.TryParseExact(d, "yyyy-MM-dd",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out _)))
            {
                Loc.Show("Enter the date like this: 2026-12-31");
                return;
            }
            s.Save();
            save.Text = "Saved";
            save.Invalidate();
            _ = Task.Delay(2000).ContinueWith(_ => { if (!save.IsDisposed) { save.Text = "Save"; save.Invalidate(); } },
                TaskScheduler.FromCurrentSynchronizationContext());
            Saved?.Invoke();
        };
        list.Controls.Add(save);
        Controls.Add(list);
    }
}
