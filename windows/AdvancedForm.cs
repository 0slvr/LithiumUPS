using System.Globalization;

// Decodes what the UPS and the BMS report; DetailsBoard draws it. Read-only.
static class AdvancedForm
{
    // A reply without its "(" or "#"; refused or missing replies show as "—".
    public static string Clean(string? reply)
    {
        if (reply == null || reply == "no reply" || reply.StartsWith("(NAK")) return "—";
        var t = reply.TrimStart('(', '#').Trim();
        return t.StartsWith("VERFW:") ? t[6..] : t == "" ? "—" : t;
    }

    // Field layouts follow the published Voltronic protocol. A reply with another shape stays "—".
    public static void Decode(Dictionary<string, string> r, Dictionary<string, string> d)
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

    public static void Estimate(Dictionary<string, string> d)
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
