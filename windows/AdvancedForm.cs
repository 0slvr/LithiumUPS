using System.Globalization;

// Everything the UPS and the BMS report, as reported. Missing values show "—". Read-only.
class AdvancedForm : Form
{
    readonly Page list = new();
    readonly Dictionary<string, Label> values = new();
    readonly Func<Dictionary<string, string>> data;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    Dictionary<string, string> replies = new();
    DateTime asked;
    bool asking;

    public AdvancedForm(Func<Dictionary<string, string>> data)
    {
        this.data = data;
        Text = Loc.T("Advanced");
        Font = new Font("Segoe UI Variable Text", 10);
        Group("UPS (live)", ("status", "Status"), ("in", "Input"), ("infault", "Input fault voltage"), ("out", "Output"),
            ("load", "Load"), ("freq", "Frequency"), ("temp", "UPS temperature"), ("batt", "UPS battery"), ("flags", "Status bits"));
        Group("UPS (device replies)", ("QPI", "Protocol"), ("QMOD", "Mode code"), ("F", "Rating"), ("QRI", "Rated information"),
            ("QMD", "Model data"), ("QBV", "Battery data"), ("QFLAG", "Option flags"));
        Group("Battery (BMS)", ("bsoc", "Charge"), ("bvolt", "BMS voltage"), ("bcur", "Current"), ("x_power", "Power"),
            ("brem", "Remaining capacity"), ("x_capacity", "Rated capacity"), ("x_health", "Battery health"),
            ("x_cycles", "Charge cycles"), ("x_cycled", "Total cycled capacity"), ("x_runtime", "BMS running time"),
            ("btemp", "Battery temperature"), ("x_t1", "Sensor 1"), ("x_t2", "Sensor 2"), ("x_mos", "MOSFET temperature"),
            ("x_charge", "Charge switch"), ("x_discharge", "Discharge switch"), ("x_balance", "Balance current"),
            ("x_errors", "Error bits"));
        Group("Cells (voltage, wire resistance)", new[] { ("bdiff", "Cell difference"), ("x_avg", "Average cell"), ("x_high", "Highest cell"), ("x_low", "Lowest cell") }
            .Concat(Enumerable.Range(1, 32).Select(i => ("x_cell" + i, "Cell " + i))).ToArray());
        Group("Estimates (not measured)", ("e_watts", "Output power (estimate)"), ("e_runtime", "Runtime (estimate)"));
        Group("UPS limits and firmware", ("QVFW", "UPS firmware"), ("QHE", "ECO voltage limits"), ("QFRE", "ECO frequency limits"), ("QBYV", "Bypass voltage limits"), ("QBYF", "Bypass frequency limits"));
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
            var value = new Label { Size = new Size(300, 36), TextAlign = ContentAlignment.MiddleRight, Text = "—", RightToLeft = RightToLeft.No };
            values[key] = value;
            list.Controls.Add(new Row(name, value));
        }
    }

    async Task Tick()
    {
        if (!asking && DateTime.UtcNow - asked > TimeSpan.FromSeconds(10))
        {
            asking = true;
            var fresh = await Task.Run(() => new[] { "QPI", "QMOD", "F", "QRI", "QMD", "QBV", "QFLAG", "QVFW", "QHE", "QFRE", "QBYV", "QBYF" }.ToDictionary(q => q, q => Ups.Query(q)));
            asked = DateTime.UtcNow;
            asking = false;
            if (IsDisposed) return;
            replies = fresh;
        }
        var live = new Dictionary<string, string>(data());
        Estimate(live);
        foreach (var (key, label) in values)
        {
            label.Text = live.GetValueOrDefault(key) ?? replies.GetValueOrDefault(key) ?? "—";
            // Cells the pack does not have are hidden.
            if (key.StartsWith("x_cell") && label.Parent is Row row) row.Visible = live.ContainsKey(key);
        }
    }

    static void Estimate(Dictionary<string, string> d)
    {
        var c = CultureInfo.InvariantCulture;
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
