using System.Globalization;

// UPS settings (Voltronic PI01). Values come from the UPS; every change is confirmed,
// answered by the UPS (ACK/NAK) and read back. The phone has the same settings (Program.cs).
class SettingsForm : Form
{
    static readonly (char Code, string Name, string Warning)[] Options =
    {
        ('E', "ECO mode", "Output comes straight from mains."),
        ('N', "Advanced ECO", "Inverter turns off; switching to battery is slower."),
        ('A', "Buzzer", ""),
        ('B', "Alarm on battery", ""),
        ('P', "Alarm on bypass", ""),
        ('R', "Auto restart", ""),
        ('C', "Cold start", ""),
        ('D', "Battery check", ""),
        ('S', "Deep discharge protection", "Turning it off can damage the battery."),
        ('O', "Bypass when off", "Output stays live while the UPS is off."),
        ('F', "Forbid bypass", "Output cuts on overload or fault."),
        ('G', "Green mode", "May cut output when load is low."),
        ('V', "Converter mode", "Changes output frequency."),
        ('L', "Site fault detection", ""),
        ('J', "Programmable outlets", "May turn outlets off on battery."),
        ('W', "Limited runtime on battery", "May cut output after a set time."),
    };

    // Query, label, command for minimum, command for maximum, format, allowed range.
    static readonly (string Query, string Name, string Min, string Max, string Format, decimal Low, decimal High)[] Limits =
    {
        ("QHE", "ECO voltage", "HEL", "HEH", "000", 110, 300),
        ("QFRE", "ECO frequency", "FREL", "FREH", "00.0", 40, 70),
        ("QBYV", "Bypass voltage", "PLV", "PHV", "000", 110, 300),
        ("QBYF", "Bypass frequency", "PSF", "PGF", "00.0", 40, 70),
    };

    readonly Page list = new();

    public SettingsForm()
    {
        Text = Loc.T("UPS settings");
        RightToLeft = Loc.Direction;
        Font = new Font(Loc.Face, 10);
        Controls.Add(list);
        list.Controls.Add(new Label { AutoSize = true, Text = Loc.T("Reading from the UPS…") });
        Load += async (_, _) => await Reload();
    }

    static FlowLayoutPanel Inline(params Control[] items)
    {
        var p = new FlowLayoutPanel { AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, WrapContents = false };
        p.Controls.AddRange(items);
        p.Size = p.PreferredSize;
        return p;
    }

    static Btn Set() => new() { Text = "Set", Size = new Size(72, 36), MinimumSize = new Size(72, 36) };

    async Task Reload()
    {
        list.Enabled = false;
        var replies = await Task.Run(() => new[] { "QFLAG", "QBV" }.Concat(Limits.Select(l => l.Query)).ToDictionary(q => q, q => Ups.Query(q)));
        if (IsDisposed) return;
        list.SuspendLayout(); // lay out once, not after every row
        foreach (var old in list.Controls.Cast<Control>().ToArray()) old.Dispose();
        var scan = new Btn { Text = Loc.T("Scan UPS"), Size = new Size(160, 36) };
        scan.Click += async (_, _) => await Scan();
        list.Controls.Add(scan);
        list.Heading("Options");

        var flags = replies["QFLAG"];
        int split = flags.IndexOf('D');
        if (!flags.StartsWith("(E") || split < 0)
            list.Controls.Add(new Label { AutoSize = true, Text = Loc.T("Could not read settings:") + " " + flags });
        else
            foreach (var (code, name, warning) in Options)
            {
                char letter = char.ToLowerInvariant(code);
                bool on = flags[2..split].Contains(letter);
                bool listed = on || flags[(split + 1)..].Contains(letter);
                var toggle = new Toggle { On = on, Visible = listed };
                toggle.Click += async (_, _) => await Apply(name, warning, (on ? "PD" : "PE") + code);
                list.Controls.Add(new Row(name, toggle, listed ? warning : "Not reported by the UPS"));
            }

        foreach (var limit in Limits)
        {
            // Reply is "(maximum minimum".
            var p = replies[limit.Query].TrimStart('(').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var c = CultureInfo.InvariantCulture;
            if (p.Length != 2 || !decimal.TryParse(p[0], NumberStyles.Number, c, out var max) || !decimal.TryParse(p[1], NumberStyles.Number, c, out var min)) continue;
            void Edit(string title, decimal value, string command)
            {
                var box = new Num { Width = 90, Minimum = 0, Maximum = 999, DecimalPlaces = limit.Format.Contains('.') ? 1 : 0, Value = Math.Clamp(value, 0, 999) };
                var save = Set();
                save.Click += async (_, _) =>
                {
                    bool isMin = command == limit.Min;
                    if (box.Value < limit.Low || box.Value > limit.High || (isMin ? box.Value >= max : box.Value <= min))
                    {
                        Loc.Show("Invalid value");
                        return;
                    }
                    await Apply($"{limit.Name}: {box.Value}", "Check the value; it affects equipment protection.", command + box.Value.ToString(limit.Format, c));
                };
                box.Margin = new Padding(3, 7, 3, 3);
                // One row per value: two on one row covered the setting's name in narrow windows.
                list.Controls.Add(new Row(Loc.T(limit.Name) + " - " + Loc.T(title), Inline(box, save)));
            }
            Edit("Min", min, limit.Min);
            Edit("Max", max, limit.Max);
        }
        // QBV reply: "(voltage count groups percent minutes".
        var qbv = replies["QBV"].TrimStart('(').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (qbv.Length >= 3 && int.TryParse(qbv[1], out var count) && int.TryParse(qbv[2], out var groups))
        {
            void Battery(string name, int value, int max, Func<int, string> command)
            {
                var box = new Num { Width = 80, Minimum = 1, Maximum = max, Value = Math.Clamp(value, 1, max) };
                box.Margin = new Padding(3, 7, 3, 3);
                var save = Set();
                save.Click += async (_, _) => await Apply($"{name}: {box.Value}", "Changes charge and runtime estimates. Your 24 V unit = 2 batteries.", command((int)box.Value));
                list.Controls.Add(new Row(name, Inline(box, save)));
            }
            Battery("Batteries in series", count, 9, n => "BATN" + n);
            Battery("Parallel groups", groups, 99, n => "BATGN" + n.ToString("00"));
        }

        list.ResumeLayout(true);
        list.Enabled = true;
    }

    // Asks the UPS every known read-only question and saves the answers. Nothing is changed.
    static readonly string[] ReadCommands =
        { "QPI", "QMD", "QRI", "QMF", "QVFW", "QGS", "QMOD", "QWS", "QBV", "QFLAG", "Q1", "QS", "F", "I", "QHE", "QFRE", "QBYV", "QBYF" };

    async Task Scan()
    {
        list.Enabled = false;
        var lines = await Task.Run(() => ReadCommands.Select(q => q + ": " + Ups.Query(q)).ToArray());
        if (IsDisposed) return;
        list.Enabled = true;
        try
        {
            var file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "ups-scan.txt");
            File.WriteAllLines(file, lines);
            Loc.Show(Loc.T("Saved to the desktop:") + " ups-scan.txt");
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            Loc.Show(string.Join("\n", lines));
        }
    }

    async Task Apply(string name, string warning, string command)
    {
        if (Loc.Show($"{name}\n{warning}\n\nChange this setting?", "LithiumUPS", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        list.Enabled = false;
        var reply = await Task.Run(() => Ups.Query(command));
        if (IsDisposed) return;
        if (!reply.Contains("ACK")) Loc.Show("The UPS rejected the change: " + reply);
        await Reload();
    }
}
