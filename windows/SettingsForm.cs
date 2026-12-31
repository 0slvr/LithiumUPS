using System.Globalization;

// UPS settings (Voltronic PI01). Values come from the UPS; every change is confirmed,
// answered by the UPS (ACK/NAK) and read back. Not reachable from the phone.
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

    readonly FlowLayoutPanel list = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16) };

    public SettingsForm()
    {
        Text = "UPS settings";
        ClientSize = new Size(640, 640);
        StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(18, 24, 38);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 10);
        Controls.Add(list);
        Shown += async (_, _) => await Reload();
    }

    static Button Flat(string text)
    {
        var b = new Button { Text = text, AutoSize = true, MinimumSize = new Size(72, 44), FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 99, 235), ForeColor = Color.White };
        b.FlatAppearance.BorderSize = 0;
        return b;
    }

    async Task Reload()
    {
        list.Enabled = false;
        var replies = await Task.Run(() => new[] { "QFLAG", "QBV" }.Concat(Limits.Select(l => l.Query)).ToDictionary(q => q, q => Ups.Query(q)));
        if (IsDisposed) return;
        list.Controls.Clear();

        var flags = replies["QFLAG"];
        int split = flags.IndexOf('D');
        if (!flags.StartsWith("(E") || split < 0)
            list.Controls.Add(new Label { AutoSize = true, Text = "Could not read settings: " + flags });
        else
            foreach (var (code, name, warning) in Options)
            {
                char letter = char.ToLowerInvariant(code);
                bool on = flags[2..split].Contains(letter);
                bool listed = on || flags[(split + 1)..].Contains(letter);
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                row.Controls.Add(new Label { Text = listed ? name : name + " (not reported)", Width = 360, Height = 44, TextAlign = ContentAlignment.MiddleLeft });
                var button = Flat(on ? "On" : "Off");
                if (!on) button.BackColor = Color.FromArgb(55, 65, 81);
                button.Click += async (_, _) => await Apply(name, warning, (on ? "PD" : "PE") + code);
                row.Controls.Add(button);
                list.Controls.Add(row);
            }

        foreach (var limit in Limits)
        {
            // Reply is "(maximum minimum".
            var p = replies[limit.Query].TrimStart('(').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            var c = CultureInfo.InvariantCulture;
            if (p.Length != 2 || !decimal.TryParse(p[0], NumberStyles.Number, c, out var max) || !decimal.TryParse(p[1], NumberStyles.Number, c, out var min)) continue;
            list.Controls.Add(new Label { AutoSize = true, Text = limit.Name, Margin = new Padding(3, 14, 3, 3) });
            var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
            void Edit(string title, decimal value, string command)
            {
                var box = new NumericUpDown { Width = 90, Minimum = 0, Maximum = 999, DecimalPlaces = limit.Format.Contains('.') ? 1 : 0, Value = Math.Clamp(value, 0, 999) };
                var save = Flat("Set");
                save.Click += async (_, _) =>
                {
                    bool isMin = command == limit.Min;
                    if (box.Value < limit.Low || box.Value > limit.High || (isMin ? box.Value >= max : box.Value <= min))
                    {
                        MessageBox.Show("Invalid value");
                        return;
                    }
                    await Apply($"{limit.Name}: {box.Value}", "Check the value; it affects equipment protection.", command + box.Value.ToString(limit.Format, c));
                };
                row.Controls.Add(new Label { Text = title, AutoSize = true, Margin = new Padding(8, 8, 3, 3) });
                row.Controls.Add(box);
                row.Controls.Add(save);
            }
            Edit("Min", min, limit.Min);
            Edit("Max", max, limit.Max);
            list.Controls.Add(row);
        }
        // QBV reply: "(voltage count groups percent minutes".
        var qbv = replies["QBV"].TrimStart('(').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (qbv.Length >= 3 && int.TryParse(qbv[1], out var count) && int.TryParse(qbv[2], out var groups))
        {
            void Battery(string name, int value, int max, Func<int, string> command)
            {
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                row.Controls.Add(new Label { Text = name, Width = 250, Height = 44, TextAlign = ContentAlignment.MiddleLeft });
                var box = new NumericUpDown { Width = 80, Minimum = 1, Maximum = max, Value = Math.Clamp(value, 1, max) };
                var save = Flat("Set");
                save.Click += async (_, _) => await Apply($"{name}: {box.Value}", "Changes charge and runtime estimates. Your 24 V unit = 2 batteries.", command((int)box.Value));
                row.Controls.Add(box);
                row.Controls.Add(save);
                list.Controls.Add(row);
            }
            Battery("Batteries in series", count, 9, n => "BATN" + n);
            Battery("Parallel groups", groups, 99, n => "BATGN" + n.ToString("00"));
        }

        var defaults = Flat("Defaults");
        defaults.Click += async (_, _) => await Apply("Defaults", "Restores all options and limits. Works only in Standby mode.", "PF");
        list.Controls.Add(defaults);
        list.Enabled = true;
    }

    async Task Apply(string name, string warning, string command)
    {
        if (MessageBox.Show($"{name}\n{warning}\n\nChange this setting?", "LithiumUPS", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        list.Enabled = false;
        var reply = await Task.Run(() => Ups.Query(command));
        if (IsDisposed) return;
        if (!reply.Contains("ACK")) MessageBox.Show("The UPS rejected the change: " + reply);
        await Reload();
    }
}
