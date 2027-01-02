using System.Globalization;

// Guesses the input source (grid or generator) from input voltage and frequency.
// A generator's speed follows its load, so its frequency drifts more than the grid's.
// The owner can teach it the real sources; until then fixed limits are used.
// The result is an estimate: never use it for shutdown or UPS commands.
class SourceDetector
{
    record Profile(double F, double Fs, double V, double Vs);

    const int Window = 30, Confirm = 5; // 30 samples, 2 s apart = 1 minute
    const string Key = @"Software\LithiumUPS";
    static readonly CultureInfo C = CultureInfo.InvariantCulture;

    readonly Queue<(double V, double F)> samples = new();
    DateTime last;
    Profile? current;
    string candidate = "";
    int same;

    public string Source { get; private set; } = "";
    public string Stats => current is { } p
        ? string.Format(C, "{0:0.0} ±{1:0.00} Hz, {2:0} ±{3:0.0} V", p.F, p.Fs, p.V, p.Vs) : "";

    // Returns true when the source changed between Grid and Generator (also across a power cut).
    string known = "";
    public bool Add(Dictionary<string, string>? ups)
    {
        double Num(string k) => double.TryParse(ups![k].Split(' ')[0], NumberStyles.Float, C, out var x) ? x : 0;
        // One missed read must not restart the minute of samples.
        if (ups == null && DateTime.UtcNow - last < TimeSpan.FromSeconds(10)) return false;
        if (ups == null || ups["flags"][0] == '1' || Num("in") < 90 || Num("freq") < 40)
        {
            // A power cut usually comes before a changeover: start again.
            samples.Clear(); current = null; Source = ""; candidate = ""; same = 0;
            return false;
        }
        if (DateTime.UtcNow - last < TimeSpan.FromSeconds(2)) return false;
        last = DateTime.UtcNow;
        samples.Enqueue((Num("in"), Num("freq")));
        if (samples.Count > Window) samples.Dequeue();
        if (samples.Count < Window) { Source = "Checking…"; return false; }

        double f = samples.Average(s => s.F), v = samples.Average(s => s.V);
        current = new(f, Math.Sqrt(samples.Average(s => (s.F - f) * (s.F - f))),
            v, Math.Sqrt(samples.Average(s => (s.V - v) * (s.V - v))));

        var guess = Classify(current);
        if (guess != candidate) { candidate = guess; same = 0; }
        if (++same < Confirm) return false;
        Source = guess;
        if (guess == "Unsure") return false;
        bool changed = known != "" && known != guess;
        known = guess;
        return changed;
    }

    static double Distance(Profile a, Profile b)
    {
        static double Sq(double x) => x * x;
        return Sq((a.F - b.F) / 0.5) + Sq((a.Fs - b.Fs) / 0.15) + Sq((a.V - b.V) / 15) + Sq((a.Vs - b.Vs) / 3);
    }

    static string Classify(Profile p)
    {
        Profile? grid = Load("Grid"), gen = Load("Generator");
        if (grid != null && gen != null)
        {
            double a = Distance(p, grid), b = Distance(p, gen);
            if (Math.Min(a, b) > 0.7 * Math.Max(a, b)) return "Unsure";
            return a < b ? "Grid" : "Generator";
        }
        if (grid != null && Distance(p, grid) < 4) return "Grid";
        if (gen != null && Distance(p, gen) < 4) return "Generator";
        if (p.Fs >= 0.25 || Math.Abs(p.F - 50) >= 1) return "Generator";
        if (p.Fs <= 0.12 && Math.Abs(p.F - 50) <= 0.4) return "Grid";
        return "Unsure";
    }

    static Profile? Load(string name)
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
        var p = (k.GetValue("Line" + name) as string)?.Split(';');
        if (p?.Length != 4) return null;
        var n = p.Select(x => double.TryParse(x, NumberStyles.Float, C, out var d) ? d : double.NaN).ToArray();
        return n.Any(double.IsNaN) ? null : new(n[0], n[1], n[2], n[3]);
    }

    // Saves the last minute as this source. Teaching again averages with the old values.
    public bool Learn(string name)
    {
        if (current is not { } p) return false;
        if (Load(name) is { } o) p = new((p.F + o.F) / 2, (p.Fs + o.Fs) / 2, (p.V + o.V) / 2, (p.Vs + o.Vs) / 2);
        using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
        k.SetValue("Line" + name, string.Join(";", new[] { p.F, p.Fs, p.V, p.Vs }.Select(x => x.ToString(C))));
        return true;
    }

    public static void Forget()
    {
        using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(Key);
        k.DeleteValue("LineGrid", false);
        k.DeleteValue("LineGenerator", false);
    }
}
