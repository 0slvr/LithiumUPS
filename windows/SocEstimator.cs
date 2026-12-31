using System.Globalization;
using System.Text.Json;

// Battery percentage without Bluetooth: energy counting from UPS load, corrected by voltage
// only where LiFePO4 voltage means something. Learns the capacity from deep discharges.
// Estimate only: never used for alerts or shutdown.
class SocEstimator
{
    const double IdleWatts = 30, Efficiency = 0.85; // assumed, not measured
    const double Resistance = 0.04;   // ohm, battery plus wiring (assumed)

    class State
    {
        public double Soc { get; set; } = -1;
        public double CapacityWh { get; set; } = 320;
        public DateTime Seen { get; set; }
        public double ChargeWatts { get; set; } = 55; // about 2 A until the BMS shows the real value
        public double UsedWh { get; set; } = -1; // counted only for a discharge that started full
    }

    readonly string file;
    State s = new();
    DateTime? fullSince;
    DateTime saved;
    double fromSoc = -1, lastSoc = -1, windowWh; // learning window while the BMS is connected

    public SocEstimator(string folder)
    {
        file = Path.Combine(folder, "soc.json");
        try { s = JsonSerializer.Deserialize<State>(File.ReadAllText(file)) ?? new(); }
        catch (Exception) { } // first run or damaged file
    }

    public int? Update(Dictionary<string, string> ups, Dictionary<string, string> bms)
    {
        double Num(string k) => ups.TryGetValue(k, out var t) && double.TryParse(t.Split(' ')[0],
            NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : double.NaN;
        double v = Num("batt"), load = Num("load");
        double bank = Num("bnom"), max = Num("watts");
        v *= 24 / bank; // work in 24 V terms for any bank size
        if (double.IsNaN(v) || double.IsNaN(load) || v < 18 || v > 31) return null;
        var status = ups.GetValueOrDefault("status") ?? "";
        bool onBattery = status.StartsWith("On battery"), low = status.Contains("LOW BATTERY");

        var now = DateTime.UtcNow;
        double gap = (now - s.Seen).TotalSeconds;
        double hours = Math.Clamp(gap, 0, 10) / 3600;
        double watts = IdleWatts + load / 100 * max / Efficiency;
        double rest = v + (onBattery ? watts / v * Resistance : 0); // remove the sag under load

        // Start, or the PC was off too long to trust the saved value.
        if (s.Soc < 0) s.CapacityWh = 320 * bank / 24;
        if (s.Soc < 0 || gap > 12 * 3600) { s.Soc = Curve(rest); s.UsedWh = -1; }
        else if (gap > 60) s.UsedWh = -1; // missed time: do not learn from this discharge
        s.Seen = now;

        double Bms(string k) => bms.TryGetValue(k, out var t) && double.TryParse(t.Split(' ')[0],
            NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : double.NaN;
        double real = Bms("bsoc");
        if (!onBattery || double.IsNaN(real) || gap > 60) { fromSoc = lastSoc = -1; windowWh = 0; }

        if (real >= 0 && real <= 100)
        {
            // The BMS is the reference: follow it and learn from it.
            s.Soc = real;
            s.UsedWh = -1;
            fullSince = null;
            if (onBattery)
            {
                windowWh += watts * hours;
                // The BMS reports whole percents: measure from one step to another.
                if (lastSoc >= 0 && real != lastSoc)
                {
                    if (fromSoc < 0) { fromSoc = real; windowWh = 0; }
                    else if (fromSoc - real >= 10)
                    {
                        double measured = windowWh / ((fromSoc - real) / 100);
                        s.CapacityWh = Math.Clamp((s.CapacityWh + measured) / 2, 100, 3000);
                        fromSoc = real;
                        windowWh = 0;
                    }
                }
                lastSoc = real;
            }
            else
            {
                double chargerWatts = Bms("bcur") * Bms("bvolt"); // positive current means charging
                if (real < 95 && chargerWatts > 5) s.ChargeWatts += (chargerWatts - s.ChargeWatts) * 0.01;
            }
        }
        else if (onBattery)
        {
            fullSince = null;
            s.Soc -= watts * hours / s.CapacityWh * 100;
            if (s.UsedWh >= 0) s.UsedWh += watts * hours;
            if (rest <= 25.6) s.Soc = Math.Min(s.Soc, Curve(rest)); // the knee: voltage is informative
            if (low || rest <= 24.8)
            {
                // Full to nearly empty is about 90 % of the capacity.
                if (s.UsedWh > 50) s.CapacityWh = Math.Clamp((s.CapacityWh + s.UsedWh / 0.9) / 2, 100, 3000);
                s.UsedWh = -1;
                s.Soc = Math.Min(s.Soc, 10);
            }
        }
        else
        {
            s.Soc = Math.Min(99, s.Soc + s.ChargeWatts * hours / s.CapacityWh * 100);
            // Charger voltage held high for 30 minutes means full.
            if (v >= 27.0) fullSince ??= now; else fullSince = null;
            if (fullSince != null && (now - fullSince.Value).TotalMinutes >= 30) { s.Soc = 100; s.UsedWh = 0; }
        }
        s.Soc = Math.Clamp(s.Soc, 0, 100);

        if ((now - saved).TotalSeconds >= 30)
        {
            saved = now;
            try
            {
                Directory.CreateDirectory(Path.GetDirectoryName(file)!);
                File.WriteAllText(file, JsonSerializer.Serialize(s));
            }
            catch (Exception) { }
        }
        return (int)Math.Round(s.Soc);
    }

    // Rough LiFePO4 8S resting curve, only for the first value and the low end.
    static double Curve(double v)
    {
        var c = new (double V, double P)[] { (24, 0), (25.6, 17), (26, 30), (26.4, 70), (26.8, 95), (27.2, 100) };
        if (v <= c[0].V) return 0;
        for (int i = 1; i < c.Length; i++)
            if (v <= c[i].V) return c[i - 1].P + (v - c[i - 1].V) / (c[i].V - c[i - 1].V) * (c[i].P - c[i - 1].P);
        return 100;
    }
}
