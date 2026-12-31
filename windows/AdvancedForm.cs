using System.Globalization;

// Everything the UPS and the BMS report, as reported. Missing values show "—". Read-only.
class AdvancedForm : Form
{
    readonly Page list = new();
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
        Group("Battery (BMS)", ("bsoc", "Charge"), ("bvolt", "BMS voltage"), ("bcur", "Current"), ("x_power", "Power"),
            ("brem", "Remaining capacity"), ("x_capacity", "Rated capacity"), ("x_health", "Battery health"),
            ("x_cycles", "Charge cycles"), ("x_cycled", "Total cycled capacity"), ("x_runtime", "BMS running time"),
            ("btemp", "Battery temperature"), ("x_t1", "Sensor 1"), ("x_t2", "Sensor 2"), ("x_mos", "MOSFET temperature"),
            ("x_charge", "Charge switch"), ("x_discharge", "Discharge switch"), ("x_balance", "Balance current"),
            ("x_errors", "Error bits"));
        Group("Cells (voltage, wire resistance)", new[] { ("bdiff", "Cell difference"), ("x_avg", "Average cell"), ("x_high", "Highest cell"), ("x_low", "Lowest cell") }
            .Concat(Enumerable.Range(1, 32).Select(i => ("x_cell" + i, "Cell " + i))).ToArray());
        Group("Estimates (not measured)", ("e_watts", "Output power (estimate)"), ("e_va", "Output apparent power (estimate)"), ("e_runtime", "Runtime (estimate)"));
        Group("UPS limits and firmware", ("QHE", "ECO voltage limits"), ("QFRE", "ECO frequency limits"), ("QBYV", "Bypass voltage limits"), ("QBYF", "Bypass frequency limits"));
        Group("Raw replies (for diagnosis)", ("QGS", "QGS"), ("QMOD", "Mode code"), ("F", "Rating"), ("QRI", "Rated information"),
            ("QMD", "Model data"), ("QBV", "Battery data"), ("QFLAG", "Option flags"), ("QWS", "QWS"), ("QFS", "QFS"));
        Group("BMS information", ("i_model", "BMS model"), ("i_hw", "Hardware version"), ("i_sw", "Software version"));
        Group("BMS protection settings (read only)", ("s_uvp", "Cell undervoltage cutoff"), ("s_uvpr", "Undervoltage recovery"), ("s_ovp", "Cell overvoltage cutoff"), ("s_ovpr", "Overvoltage recovery"), ("s_baltrig", "Balance trigger difference"), ("s_off", "Power off voltage"), ("s_chg", "Max charge current"), ("s_dis", "Max discharge current"), ("s_bal", "Max balance current"), ("s_cot", "Charge high temperature cutoff"), ("s_dot", "Discharge high temperature cutoff"), ("s_cut", "Charge low temperature cutoff"), ("s_mot", "MOSFET temperature cutoff"), ("s_cells", "Cell count"), ("s_start", "Balance start voltage"));
        Controls.Add(list);
        timer.Tick += async (_, _) => await Tick();
        timer.Start();
        Disposed += (_, _) => timer.Dispose();
    }

    void Group(string title, params (string Key, string Name)[] rows)
    {
        list.Heading(title);
        foreach (var (key, name) in rows)
        {
            if (Graphed.Contains(key))
            {
                var chart = new Chart(key, name);
                charts[key] = chart;
                list.Controls.Add(chart);
                continue;
            }
            var value = new Label { Size = new Size(330, 36), Text = "—" };
            Show(value, "—");
            values[key] = value;
            list.Controls.Add(new Row(name, value));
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
        foreach (var (key, chart) in charts)
            chart.Add(live.GetValueOrDefault(key) ?? "—");
        foreach (var (key, label) in values)
        {
            var text = live.GetValueOrDefault(key) ?? Clean(replies.GetValueOrDefault(key));
            if (key is "status" or "q_mode" or "w_list" or "f_last" or "x_charge" or "x_discharge") text = Loc.T(text);
            Show(label, text);
        }
        // Only what has a reading is listed, so the page is no longer than it needs to be.
        bool any = false;
        for (int i = list.Controls.Count - 1; i >= 0; i--)
        {
            var item = list.Controls[i];
            if (item is Label heading) { heading.Visible = any; any = false; continue; }
            bool has = item is Chart chart ? live.ContainsKey(charts.First(p => p.Value == chart).Key)
                : values.Values.Any(v => v.Parent == item && v.Text != "—");
            item.Visible = has;
            any |= has;
        }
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
            var names = new Dictionary<int, string> { [0] = "Battery disconnected", [2] = "Line and neutral reversed", [5] = "Unstable input frequency",
                [6] = "Battery overcharged", [7] = "Battery low", [8] = "Overload", [10] = "EPO active", [12] = "Over temperature",
                [13] = "Charger fault", [55] = "Replace battery", [61] = "EEPROM error" };
            var on = Enumerable.Range(0, w.Length).Where(i => w[i] == '1').Select(i => names.GetValueOrDefault(i) ?? "Warning code " + i).ToArray();
            d["w_list"] = on.Length == 0 ? "None" : string.Join(" / ", on);
        }

        var f = Parts("QFS");
        if (f.Length > 0) d["f_last"] = f[0] == "OK" ? "None" : "Fault code " + f[0];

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
