using System.Globalization;

// UPS settings (Voltronic PI01), two tiles in a line as on the phone. Values come from the UPS; every change
// is confirmed, answered by the UPS (ACK/NAK) and read back. The phone has the same settings (Program.cs).
// A column of headings and two-per-line tiles.
class TilePanel : FlowLayoutPanel
{
    public TilePanel()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty;
        Fit(560);
    }

    public void Fit(int width)
    {
        if (MaximumSize.Width == width) return;
        SuspendLayout();
        MinimumSize = MaximumSize = Size.Empty;
        MaximumSize = new Size(width, 0);
        MinimumSize = new Size(width, 0);
        foreach (Control child in Controls) StretchChild(child, width);
        ResumeLayout(true);
    }

    protected static void StretchChild(Control c, int width)
    {
        if (c is Tile) c.Width = width / 2 - 6;
        else if (c is Label) c.MinimumSize = c.MaximumSize = new Size(width - 6, 0);
    }
}

class UpsPanel : TilePanel
{
    // Battery setup and the scan, shown under Advanced.
    public readonly TilePanel Extra = new();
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

    // The last replies, kept so a language change redraws without asking the UPS again.
    Dictionary<string, string>? replies;
    bool loading;

    public async Task Reload()
    {
        if (loading) return;
        loading = true;
        Enabled = Extra.Enabled = false;
        if (replies == null) Build();
        var fresh = await Task.Run(() => new[] { "QFLAG", "QBV" }.Concat(Limits.Select(l => l.Query)).ToDictionary(q => q, q => Ups.Query(q)));
        loading = false;
        if (IsDisposed) return;
        replies = fresh;
        Build();
        Enabled = Extra.Enabled = true;
    }

    public void Build()
    {
        SuspendLayout(); // lay out once, not after every tile
        Extra.SuspendLayout();
        foreach (var old in Controls.Cast<Control>().Concat(Extra.Controls.Cast<Control>()).ToArray()) old.Dispose();
        FlowLayoutPanel target = this;
        void Add(Control c)
        {
            target.Controls.Add(c);
            StretchChild(c, target.MaximumSize.Width);
        }
        void Header(string text)
        {
            var label = new Label { AutoSize = true, Text = Loc.T(text), Margin = new Padding(3, 10, 3, 2) };
            Add(label);
            label.ForeColor = Theme.Muted;
            target.SetFlowBreak(label, true);
        }
        void Last() { if (target.Controls.Count > 0) target.SetFlowBreak(target.Controls[^1], true); }

        if (replies == null) Header("Reading from the UPS…");
        else
        {
            var flags = replies["QFLAG"];
            int split = flags.IndexOf('D');
            if (!flags.StartsWith("(E") || split < 0) Header(Loc.T("Could not read settings:") + " " + flags);
            else
            {
                Header("Modes");
                foreach (var (code, name, warning) in Options)
                {
                    char letter = char.ToLowerInvariant(code);
                    bool on = flags[2..split].Contains(letter);
                    if (!on && !flags[(split + 1)..].Contains(letter)) continue; // not reported by the UPS
                    var tile = new Tile(on ? "On" : "Off", name, on);
                    tile.Click += async (_, _) => await Apply(name, warning, (on ? "PD" : "PE") + code);
                    Add(tile);
                }
                Last();
            }

            var c = CultureInfo.InvariantCulture;
            foreach (var limit in Limits)
            {
                // Reply is "(maximum minimum".
                var p = replies[limit.Query].TrimStart('(').Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (p.Length != 2 || !decimal.TryParse(p[0], NumberStyles.Number, c, out var max) || !decimal.TryParse(p[1], NumberStyles.Number, c, out var min)) continue;
                Header(limit.Name);
                int places = limit.Format.Contains('.') ? 1 : 0;
                void Edit(string title, decimal value, bool isMin)
                {
                    var tile = new Tile(value.ToString(c), title, true);
                    tile.Click += async (_, _) =>
                    {
                        if (Ask(Loc.T(limit.Name) + " - " + Loc.T(title), value, places) is not decimal chosen) return;
                        if (chosen < limit.Low || chosen > limit.High || (isMin ? chosen >= max : chosen <= min))
                        {
                            Loc.Show("Invalid value");
                            return;
                        }
                        await Apply($"{Loc.T(limit.Name)}: {chosen}", "Check the value; it affects equipment protection.",
                            (isMin ? limit.Min : limit.Max) + chosen.ToString(limit.Format, c));
                    };
                    Add(tile);
                }
                Edit("Min", min, true);
                Edit("Max", max, false);
                Last();
            }
            // QBV reply: "(voltage count groups percent minutes".
            var qbv = replies["QBV"].TrimStart('(').Split(' ', StringSplitOptions.RemoveEmptyEntries);
            if (qbv.Length >= 3 && int.TryParse(qbv[1], out var count) && int.TryParse(qbv[2], out var groups))
            {
                target = Extra;
                Header("Battery setup");
                void Battery(string name, int value, int max, Func<int, string> command)
                {
                    var tile = new Tile(value.ToString(), name, true);
                    tile.Click += async (_, _) =>
                    {
                        if (Ask(Loc.T(name), value, 0) is not decimal chosen) return;
                        if (chosen < 1 || chosen > max) { Loc.Show("Invalid value"); return; }
                        await Apply($"{Loc.T(name)}: {(int)chosen}", "Changes charge and runtime estimates. Your 24 V unit = 2 batteries.", command((int)chosen));
                    };
                    Add(tile);
                }
                Battery("Batteries in series", count, 9, n => "BATN" + n);
                Battery("Parallel groups", groups, 99, n => "BATGN" + n.ToString("00"));
                Last();
            }
        }

        target = Extra;
        var scan = new Btn { Text = "Scan UPS", Size = new Size(160, 36), Margin = new Padding(3, 10, 3, 3) };
        scan.Click += async (_, _) => await Scan();
        Add(scan);
        Extra.ResumeLayout(true);
        ResumeLayout(true);
    }

    // A small window to type a value; null when closed.
    decimal? Ask(string name, decimal value, int places)
    {
        using var box = new Form { Text = name, FormBorderStyle = FormBorderStyle.FixedDialog, StartPosition = FormStartPosition.CenterParent,
            MaximizeBox = false, MinimizeBox = false, ShowInTaskbar = false, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            RightToLeft = Loc.Direction, Font = new Font(Loc.Face, 10.5f) };
        var column = new FlowLayoutPanel { AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false, Padding = new Padding(16) };
        var number = new Num { Minimum = 0, Maximum = 999, DecimalPlaces = places, Value = Math.Clamp(value, 0, 999) };
        var buttons = new FlowLayoutPanel { AutoSize = true, WrapContents = false, Margin = new Padding(0, 14, 0, 0) };
        var set = new Btn { Text = "Set", Primary = true, DialogResult = DialogResult.OK };
        var close = new Btn { Text = "Close", DialogResult = DialogResult.Cancel };
        buttons.Controls.Add(set);
        buttons.Controls.Add(close);
        column.Controls.Add(new Label { AutoSize = true, Text = name, Margin = new Padding(0, 0, 0, 10) });
        column.Controls.Add(number);
        column.Controls.Add(buttons);
        box.Controls.Add(column);
        box.AcceptButton = set;
        box.CancelButton = close;
        Theme.Apply(box);
        return box.ShowDialog(FindForm()) == DialogResult.OK ? number.Value : null;
    }

    // Asks the UPS every known read-only question and saves the answers. Nothing is changed.
    static readonly string[] ReadCommands =
        { "QPI", "QMD", "QRI", "QMF", "QVFW", "QGS", "QMOD", "QWS", "QBV", "QFLAG", "Q1", "QS", "F", "I", "QHE", "QFRE", "QBYV", "QBYF" };

    async Task Scan()
    {
        Extra.Enabled = false;
        var lines = await Task.Run(() => ReadCommands.Select(q => q + ": " + Ups.Query(q)).ToArray());
        if (IsDisposed) return;
        Extra.Enabled = true;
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
        Enabled = false;
        var reply = await Task.Run(() => Ups.Query(command));
        if (IsDisposed) return;
        if (!reply.Contains("ACK")) Loc.Show("The UPS rejected the change: " + reply);
        await Reload();
        Enabled = true;
    }
}
