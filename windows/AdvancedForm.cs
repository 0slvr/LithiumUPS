using System.Globalization;

// Everything the UPS and the BMS report, as reported. Missing values show "—". Read-only.
class AdvancedForm : Form
{
    readonly Page list = new();
    readonly Dictionary<Control, int> tabOf = new();
    Dictionary<string, string> shown = new();
    int tab, building;
    readonly Dictionary<string, Label> values = new();
    readonly Func<Dictionary<string, string>> data;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    readonly Dictionary<string, Chart> charts = new();
    static readonly HashSet<string> Graphed = new() { "in", "out", "g_infreq", "g_outfreq", "g_current", "load", "temp", "batt",
        "g_pbus", "g_nbus", "g_pbat", "g_nbat", "g_temp", "bsoc", "bvolt", "bcur", "x_power", "btemp" };
    Dictionary<string, string> replies = new();
    DateTime asked;
    bool asking;

    public AdvancedForm(Func<Dictionary<string, string>> data)
    {
        this.data = data;
        Text = Loc.T("Advanced");
        Font = new Font(Loc.Face, 10);
        RightToLeft = Loc.Direction;
        Group("UPS (live)", ("status", "Status"), ("q_mode", "Operating mode"), ("in", "Input voltage"), ("infault", "Input fault voltage"),
            ("g_infreq", "Input frequency"), ("out", "Output voltage"), ("g_outfreq", "Output frequency"), ("g_current", "Output current"),
            ("load", "Load"), ("temp", "UPS temperature"), ("batt", "UPS battery"), ("flags", "Status bits"));
        Group("UPS readings", ("g_pbus", "Positive bus voltage"), ("g_nbus", "Negative bus voltage"), ("g_pbat", "Positive battery voltage"),
            ("g_nbat", "Negative battery voltage"), ("g_temp", "Max temperature"), ("v_capacity", "Battery capacity (UPS)"),
            ("v_remain", "Remaining time (UPS)"), ("v_series", "Batteries in series"), ("v_groups", "Parallel groups"));
        Group("UPS information", ("m_model", "UPS model"), ("QID", "Serial number"), ("QPI", "Protocol"), ("QVFW", "UPS firmware"),
            ("m_va", "Rated power"), ("m_pf", "Power factor"), ("m_phase", "Phases (in/out)"), ("m_in", "Rated input voltage"),
            ("m_out", "Rated output voltage"), ("r_current", "Rated output current"), ("r_freq", "Rated output frequency"), ("r_batt", "Rated battery voltage"));
        Group("Warnings and faults", ("w_list", "Active warnings"), ("f_last", "Last fault"));
        building = 1;
        Group("Battery (BMS)", ("bsoc", "Charge"), ("bvolt", "BMS voltage"), ("bcur", "Current"), ("x_power", "Power"),
            ("brem", "Remaining capacity"), ("x_capacity", "Rated capacity"), ("x_health", "Battery health"),
            ("x_cycles", "Charge cycles"), ("x_cycled", "Total cycled capacity"), ("x_runtime", "BMS running time"),
            ("btemp", "Battery temperature"), ("x_t1", "Sensor 1"), ("x_t2", "Sensor 2"), ("x_mos", "MOSFET temperature"),
            ("x_charge", "Charge switch"), ("x_discharge", "Discharge switch"), ("x_balance", "Balance current"),
            ("x_errors", "Error bits"));
        Group("Cells (voltage, wire resistance)", new[] { ("bdiff", "Cell difference"), ("x_avg", "Average cell"), ("x_high", "Highest cell"), ("x_low", "Lowest cell") }
            .Concat(Enumerable.Range(1, 32).Select(i => ("x_cell" + i, "Cell " + i))).ToArray());
        building = 0;
        Group("Estimates (not measured)", ("e_watts", "Output power (estimate)"), ("e_va", "Output apparent power (estimate)"), ("e_runtime", "Runtime (estimate)"));
        Group("UPS limits and firmware", ("QHE", "ECO voltage limits"), ("QFRE", "ECO frequency limits"), ("QBYV", "Bypass voltage limits"), ("QBYF", "Bypass frequency limits"));
        Group("Raw replies (for diagnosis)", ("QGS", "QGS"), ("QMOD", "Mode code"), ("F", "Rating"), ("QRI", "Rated information"),
            ("QMD", "Model data"), ("QBV", "Battery data"), ("QFLAG", "Option flags"), ("QWS", "QWS"), ("QFS", "QFS"));
        building = 2;
        Group("BMS information", ("i_model", "BMS model"), ("i_hw", "Hardware version"), ("i_sw", "Software version"), ("i_uptime", "Device uptime"), ("i_poweron", "Power on count"), ("i_date", "Manufacturing date"), ("i_serial", "Serial number"), ("i_uart1", "UART1 protocol"), ("i_can", "CAN protocol"), ("i_lcdtrig", "Buzzer trigger (code)"), ("i_lcdon", "Buzzer trigger value"), ("i_lcdoff", "Buzzer release value"), ("i_period", "Data store period"));
        Group("BMS protection settings (read only)", ("s_uvp", "Cell undervoltage cutoff"), ("s_uvpr", "Undervoltage recovery"), ("s_ovp", "Cell overvoltage cutoff"), ("s_ovpr", "Overvoltage recovery"), ("s_baltrig", "Balance trigger difference"), ("s_off", "Power off voltage"), ("s_chg", "Max charge current"), ("s_dis", "Max discharge current"), ("s_bal", "Max balance current"), ("s_cot", "Charge high temperature cutoff"), ("s_dot", "Discharge high temperature cutoff"), ("s_cut", "Charge low temperature cutoff"), ("s_mot", "MOSFET temperature cutoff"), ("s_cells", "Cell count"), ("s_start", "Balance start voltage"), ("s_soc100", "SOC 100% voltage"), ("s_soc0", "SOC 0% voltage"), ("s_rcv", "Charge request voltage (RCV)"), ("s_chgdelay", "Charge overcurrent delay"), ("s_chgrec", "Charge overcurrent recovery"), ("s_disdelay", "Discharge overcurrent delay"), ("s_disrec", "Discharge overcurrent recovery"), ("s_scprec", "Short circuit recovery"), ("s_cotr", "Charge high temperature recovery"), ("s_dotr", "Discharge high temperature recovery"), ("s_cutr", "Charge low temperature recovery"), ("s_motr", "MOSFET temperature recovery"), ("s_swchg", "Charging allowed"), ("s_swdis", "Discharging allowed"), ("s_swbal", "Balancer"), ("s_capset", "Set capacity"), ("s_scpdelay", "Short circuit delay"), ("s_sleepv", "Smart sleep voltage"), ("s_rfv", "Float voltage (RFV)"), ("s_dutp", "Discharge low temperature cutoff"), ("s_dutpr", "Discharge low temperature recovery"), ("s_addr", "Device address"), ("s_precharge", "Precharge time"), ("s_heaton", "Heating start temperature"), ("s_heatoff", "Heating stop temperature"), ("s_sleeph", "Smart sleep time"), ("s_heat", "Heating enabled"), ("s_notemp", "Temperature sensors disabled"), ("s_lcd", "Display always on"), ("s_spchg", "Special charger"), ("s_sleep", "Smart sleep"), ("s_store", "Timed stored data"), ("s_float", "Charging float mode"), ("s_wr1", "Set wire resistance 1"), ("s_wr2", "Set wire resistance 2"), ("s_wr3", "Set wire resistance 3"), ("s_wr4", "Set wire resistance 4"), ("s_wr5", "Set wire resistance 5"), ("s_wr6", "Set wire resistance 6"), ("s_wr7", "Set wire resistance 7"), ("s_wr8", "Set wire resistance 8"), ("s_wr9", "Set wire resistance 9"), ("s_wr10", "Set wire resistance 10"), ("s_wr11", "Set wire resistance 11"), ("s_wr12", "Set wire resistance 12"), ("s_wr13", "Set wire resistance 13"), ("s_wr14", "Set wire resistance 14"), ("s_wr15", "Set wire resistance 15"), ("s_wr16", "Set wire resistance 16"), ("s_wr17", "Set wire resistance 17"), ("s_wr18", "Set wire resistance 18"), ("s_wr19", "Set wire resistance 19"), ("s_wr20", "Set wire resistance 20"), ("s_wr21", "Set wire resistance 21"), ("s_wr22", "Set wire resistance 22"), ("s_wr23", "Set wire resistance 23"), ("s_wr24", "Set wire resistance 24"), ("s_wr25", "Set wire resistance 25"), ("s_wr26", "Set wire resistance 26"), ("s_wr27", "Set wire resistance 27"), ("s_wr28", "Set wire resistance 28"), ("s_wr29", "Set wire resistance 29"), ("s_wr30", "Set wire resistance 30"), ("s_wr31", "Set wire resistance 31"), ("s_wr32", "Set wire resistance 32"));
        Group("Live status", ("x_alarms", "Active alarms"), ("x_balaction", "Balancing now"), ("x_precharging", "Precharging"), ("x_heating", "Heating"), ("x_emergency", "Emergency time left"), ("x_chgstate", "Charge stage"), ("x_chgtime", "Time in charge stage"));
        Controls.Add(list);
        // The same three tabs as the phone.
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 52, Padding = new Padding(20, 8, 20, 0), WrapContents = false };
        var chips = new[] { "UPS", "Battery", "BMS" }.Select(t => new Btn { Text = t, Size = new Size(140, 40), Margin = new Padding(0, 0, 8, 0) }).ToArray();
        chips[0].Primary = true;
        for (int i = 0; i < chips.Length; i++)
        {
            int index = i;
            chips[i].Click += (_, _) =>
            {
                tab = index;
                foreach (var chip in chips) { chip.Primary = chip == chips[index]; chip.Invalidate(); }
                list.SuspendLayout();
                Filter();
                list.ResumeLayout(true);
                list.AutoScrollPosition = Point.Empty;
            };
            bar.Controls.Add(chips[i]);
        }
        Controls.Add(bar);
        timer.Tick += async (_, _) => await Tick();
        timer.Start();
        Disposed += (_, _) => timer.Dispose();
    }

    void Group(string title, params (string Key, string Name)[] rows)
    {
        list.Heading(title);
        tabOf[list.Controls[^1]] = building;
        foreach (var (key, name) in rows)
        {
            if (Graphed.Contains(key))
            {
                var chart = new Chart(key, name);
                charts[key] = chart;
                list.Controls.Add(chart);
                tabOf[chart] = building;
                continue;
            }
            var value = new Label { Size = new Size(330, 36), Text = "—" };
            Show(value, "—");
            values[key] = value;
            list.Controls.Add(new Row(name, value));
            tabOf[list.Controls[^1]] = building;
        }
    }

    static readonly HashSet<string> Internal = new() { "flags", "bnom", "watts", "bsrc", "mode", "berr", "freq" };
    bool otherAdded;
    static readonly Dictionary<string, string> OtherNames = new()
    {
        ["line"] = "Input source (estimate)", ["linestat"] = "Last minute", ["usoc"] = "UPS estimate",
        ["psoc"] = "PC Bluetooth", ["msoc"] = "Phone (backup)"
    };

    // A reading nobody listed yet (a new device type) still shows, under its own key. "u_" repeats the queries above.
    void AddUnknown(Dictionary<string, string> live)
    {
        foreach (var key in live.Keys.Where(k => !values.ContainsKey(k) && !charts.ContainsKey(k) && !Internal.Contains(k)
            && !k.StartsWith("u_") && !k.StartsWith('_')).OrderBy(k => k).ToArray())
        {
            building = 0;
            if (!otherAdded) { Group("Other readings"); otherAdded = true; }
            var value = new Label { Size = new Size(330, 36) };
            values[key] = value;
            list.Controls.Add(new Row(live.GetValueOrDefault("_n_" + key) ?? OtherNames.GetValueOrDefault(key) ?? key, value));
            tabOf[list.Controls[^1]] = building;
        }
    }

    // Only the chosen tab, and only what has a reading.
    void Filter()
    {
        bool any = false;
        for (int i = list.Controls.Count - 1; i >= 0; i--)
        {
            var item = list.Controls[i];
            if (item is Label heading) { heading.Visible = any; any = false; continue; }
            bool has = tabOf[item] == tab && (item is Chart chart ? shown.ContainsKey(charts.First(p => p.Value == chart).Key)
                : values.Values.Any(v => v.Parent == item && v.Text != "—"));
            item.Visible = has;
            any |= has;
        }
    }

    async Task Tick()
    {
        if (!asking && DateTime.UtcNow - asked > TimeSpan.FromSeconds(10))
        {
            asking = true;
            var fresh = await Task.Run(() => new[] { "QPI", "QMOD", "F", "QRI", "QMD", "QBV", "QFLAG", "QVFW", "QGS", "QWS", "QFS", "QID", "QHE", "QFRE", "QBYV", "QBYF" }.ToDictionary(q => q, q => Ups.Query(q)));
            asked = DateTime.UtcNow;
            asking = false;
            if (IsDisposed) return;
            replies = fresh;
        }
        var live = new Dictionary<string, string>(data());
        Decode(replies, live);
        Estimate(live);
        list.SuspendLayout(); // apply all readings, then lay out once
        shown = live;
        AddUnknown(live);
        foreach (var (key, chart) in charts)
            chart.Add(live.GetValueOrDefault(key) ?? "—");
        foreach (var (key, label) in values)
        {
            var text = live.GetValueOrDefault(key) ?? Clean(replies.GetValueOrDefault(key));
            if (key is "status" or "q_mode" or "w_list" or "f_last" || key.StartsWith("x_") || key.StartsWith("s_")) text = Loc.T(text);
            Show(label, text);
        }
        Filter();
        list.ResumeLayout(true);
    }

    // In Arabic the value sits on the left of its row. A right-to-left label mirrors its alignment.
    static void Show(Label label, string text)
    {
        bool rtl = Loc.HasArabic(text);
        label.RightToLeft = rtl ? RightToLeft.Yes : RightToLeft.No;
        label.TextAlign = Loc.Arabic && !rtl ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleRight;
        label.Text = text;
    }

    // A reply without its "(" or "#"; refused or missing replies show as "—".
    static string Clean(string? reply)
    {
        if (reply == null || reply == "no reply" || reply.StartsWith("(NAK")) return "—";
        var t = reply.TrimStart('(', '#').Trim();
        return t.StartsWith("VERFW:") ? t[6..] : t == "" ? "—" : t;
    }

    // Field layouts follow the published Voltronic protocol. A reply with another shape stays "—".
    static void Decode(Dictionary<string, string> r, Dictionary<string, string> d)
    {
        var c = CultureInfo.InvariantCulture;
        string[] Parts(string q) => Clean(r.GetValueOrDefault(q)) is var t && t != "—" ? t.Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
        void Number(string key, string raw, string unit)
        {
            if (double.TryParse(raw.TrimStart('#'), NumberStyles.Float, c, out var x)) d[key] = x.ToString("0.##", c) + unit;
        }

        var g = Parts("QGS");
        if (g.Length >= 11)
            foreach (var (i, key, unit) in new[] { (1, "g_infreq", " Hz"), (3, "g_outfreq", " Hz"), (4, "g_current", " A"), (6, "g_pbus", " V"),
                (7, "g_nbus", " V"), (8, "g_pbat", " V"), (9, "g_nbat", " V"), (10, "g_temp", " °C") })
                Number(key, g[i], unit);

        var v = Parts("QBV");
        if (v.Length >= 5)
        {
            Number("v_series", v[1], "");
            Number("v_groups", v[2], "");
            Number("v_capacity", v[3], " %");
            Number("v_remain", v[4], " min");
        }

        var m = Parts("QMD");
        if (m.Length >= 8)
        {
            d["m_model"] = m[0].TrimStart('#');
            Number("m_va", m[1], " VA");
            Number("m_pf", m[2], " %");
            d["m_phase"] = m[3];
            Number("m_in", m[4], " V");
            Number("m_out", m[5], " V");
        }

        var i2 = Parts("QRI");
        if (i2.Length >= 4)
        {
            Number("r_current", i2[1], " A");
            Number("r_batt", i2[2], " V");
            Number("r_freq", i2[3], " Hz");
        }

        var mode = Clean(r.GetValueOrDefault("QMOD")) switch
        {
            "P" => "Power on", "S" => "Standby", "Y" => "Bypass", "L" => "Line mode", "B" => "Battery mode",
            "T" => "Battery test", "F" => "Fault mode", "E" => "ECO mode", "C" => "Converter mode", "D" => "Shutdown mode", _ => null
        };
        if (mode != null) d["q_mode"] = mode;

        var w = Clean(r.GetValueOrDefault("QWS"));
        if (w.Length >= 32 && w.All(x => x is '0' or '1'))
        {
            var on = Enumerable.Range(0, w.Length).Where(i => w[i] == '1').Select(i => Ups.WarningNames.GetValueOrDefault(i) ?? "Warning code " + i).ToArray();
            d["w_list"] = on.Length == 0 ? "None" : string.Join(" / ", on);
        }

        // QFS answers rubbish without a fault: trust it only when QGS bit 6 is set.
        var f = Parts("QFS");
        if (g.Length >= 12 && g[11].Length == 12)
        {
            if (g[11][5] != '1') d["f_last"] = "None";
            else if (f.Length > 0) d["f_last"] = f[0] == "OK" ? "None" : "Fault code " + f[0];
        }

        foreach (var (query, key) in new[] { ("QHE", "V"), ("QFRE", "Hz"), ("QBYV", "V"), ("QBYF", "Hz") })
        {
            var p = Parts(query); // "maximum minimum"
            if (p.Length == 2 && double.TryParse(p[0], NumberStyles.Float, c, out var max) && double.TryParse(p[1], NumberStyles.Float, c, out var min))
                d[query] = $"{min.ToString("0.#", c)} – {max.ToString("0.#", c)} {key}";
        }
    }

    static void Estimate(Dictionary<string, string> d)
    {
        var c = CultureInfo.InvariantCulture;
        if (d.TryGetValue("m_va", out var rated) && d.TryGetValue("load", out var percent)
            && double.TryParse(rated.Split(' ')[0], NumberStyles.Float, c, out var va) && double.TryParse(percent.Split(' ')[0], NumberStyles.Float, c, out var pc))
            d["e_va"] = "≈ " + (va * pc / 100).ToString("0", c) + " VA";
        double Num(string k) => d.TryGetValue(k, out var t) && double.TryParse(t.Split(' ')[0], NumberStyles.Float, c, out var x) ? x : double.NaN;
        double watts = Num("load") / 100 * Num("watts");
        if (double.IsNaN(watts)) return;
        d["e_watts"] = "≈ " + watts.ToString("0", c) + " W";
        // Runtime only from BMS readings; 30 W idle and 85 % efficiency are assumed.
        double hours = Num("brem") * Num("bvolt") / (30 + watts / 0.85);
        if (!double.IsNaN(hours)) d["e_runtime"] = "≈ " + (hours * 60).ToString("0", c) + " min";
    }

    // Extra fields of the JK02_32S cell frame.
    public static void AddBms(Dictionary<string, string> d, byte[] f)
    {
        var c = CultureInfo.InvariantCulture;
        string N(double x, string unit, string format = "0.###") => x.ToString(format, c) + unit;
        double volt = BitConverter.ToInt32(f, 150) / 1000.0, amp = BitConverter.ToInt32(f, 158) / 1000.0;
        d["x_power"] = N(volt * amp, " W", "0.0");
        d["x_capacity"] = N(BitConverter.ToUInt32(f, 178) / 1000.0, " Ah");
        d["x_health"] = f[190] + " %";
        d["x_cycles"] = BitConverter.ToUInt32(f, 182).ToString(c);
        d["x_cycled"] = N(BitConverter.ToUInt32(f, 186) / 1000.0, " Ah");
        var run = TimeSpan.FromSeconds(BitConverter.ToUInt32(f, 194));
        d["x_runtime"] = $"{run.Days} d {run.Hours} h";
        d["x_t1"] = N(BitConverter.ToInt16(f, 162) / 10.0, " °C");
        d["x_t2"] = N(BitConverter.ToInt16(f, 164) / 10.0, " °C");
        d["x_mos"] = N(BitConverter.ToInt16(f, 144) / 10.0, " °C");
        d["x_charge"] = f[198] != 0 ? "On" : "Off";
        d["x_discharge"] = f[199] != 0 ? "On" : "Off";
        d["x_balance"] = N(BitConverter.ToInt16(f, 170) / 1000.0, " A", "0.000");
        d["x_errors"] = "0x" + BitConverter.ToUInt32(f, 166).ToString("X8");
        string?[] alarms = { "Wire resistance", "MOSFET overtemperature", "Cell count mismatch", null, null, "Pack overvoltage", "Charge overcurrent", "Charge short circuit", "Charge overtemperature", "Charge undertemperature", "Coprocessor communication error", "Cell undervoltage", "Pack undervoltage", "Discharge overcurrent", "Discharge short circuit", "Discharge overtemperature", "Charge MOSFET fault", "Discharge MOSFET fault", "GPS disconnected", null, "Discharge could not start", "Battery overtemperature", "Temperature sensor fault", "PL module fault", "Short circuit release failed", "Discharge overcurrent II", "Discharge overcurrent III", "Discharge low temperature", "GPS remote lock" };
        uint errors = BitConverter.ToUInt32(f, 166);
        var on = Enumerable.Range(0, alarms.Length).Where(i => (errors & (1u << i)) != 0 && alarms[i] != null).Select(i => alarms[i]!).ToArray();
        d["x_alarms"] = on.Length == 0 ? "None" : string.Join(" / ", on);
        d["x_balaction"] = f[172] switch { 1 => "Charging balance", 2 => "Discharging balance", _ => "Off" };
        d["x_precharging"] = f[200] != 0 ? "On" : "Off";
        d["x_heating"] = f[215] != 0 ? "On" : "Off";
        d["x_emergency"] = BitConverter.ToUInt16(f, 218) + " s";
        d["x_chgstate"] = f[280] switch { 0 => "Bulk", 1 => "Absorption", 2 => "Float", _ => "—" };
        d["x_chgtime"] = BitConverter.ToUInt16(f, 278) + " s";
        uint mask = BitConverter.ToUInt32(f, 70);
        d["x_avg"] = N(BitConverter.ToUInt16(f, 74) / 1000.0, " V", "0.000");
        double high = 0, low = 99;
        int highAt = 0, lowAt = 0;
        for (int i = 0; i < 32; i++)
        {
            if ((mask & (1u << i)) == 0) continue;
            double v = BitConverter.ToUInt16(f, 6 + i * 2) / 1000.0;
            d["x_cell" + (i + 1)] = N(v, " V", "0.000") + "   |   " + N(BitConverter.ToUInt16(f, 80 + i * 2), " mΩ");
            if (v > high) (high, highAt) = (v, i + 1);
            if (v < low) (low, lowAt) = (v, i + 1);
        }
        if (highAt == 0) return;
        d["x_high"] = $"#{highAt}   {N(high, " V", "0.000")}";
        d["x_low"] = $"#{lowAt}   {N(low, " V", "0.000")}";
    }
}
