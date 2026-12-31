using System.Globalization;

// UPS settings (Voltronic PI01). Values come from the UPS; every change is confirmed,
// answered by the UPS (ACK/NAK) and read back. Not reachable from the phone.
class SettingsForm : Form
{
    static readonly (char Code, string Name, string Warning)[] Options =
    {
        ('E', "ECO mode | وضع التوفير", "الخرج يصير من الكهرباء مباشرة."),
        ('N', "Advanced ECO | توفير متقدم", "العاكس يطفي، والتحويل للبطارية يتأخر."),
        ('A', "Buzzer | الصافرة", ""),
        ('B', "Alarm on battery | تنبيه على البطارية", ""),
        ('P', "Alarm on bypass | تنبيه بالباي باس", ""),
        ('R', "Auto restart | تشغيل تلقائي بعد رجوع الكهرباء", ""),
        ('C', "Cold start | تشغيل بدون كهرباء", ""),
        ('D', "Battery check | فحص وجود البطارية", ""),
        ('S', "Deep discharge protection | حماية التفريغ العميق", "إطفاؤها ممكن يضر البطارية."),
        ('O', "Bypass when off | باي باس والجهاز طافي", "الخرج يبقى بي كهرباء والجهاز طافي."),
        ('F', "Forbid bypass | منع الباي باس", "عند الحمل الزايد أو العطل ينقطع الخرج."),
        ('G', "Green mode | إطفاء بدون حمل", "ممكن يطفي الخرج إذا الحمل قليل."),
        ('V', "Converter mode | وضع المحول", "يغير تردد الخرج."),
        ('L', "Site fault detection | كشف خلل التأسيس", ""),
        ('J', "Programmable outlets | التحكم بالمخارج", "ممكن يطفي مخارج وقت البطارية."),
        ('W', "Limited runtime on battery | تحديد وقت البطارية", "ممكن يطفي الخرج بعد وقت محدد."),
    };

    // Query, label, command for minimum, command for maximum, format, allowed range.
    static readonly (string Query, string Name, string Min, string Max, string Format, decimal Low, decimal High)[] Limits =
    {
        ("QHE", "ECO voltage | فولتية التوفير", "HEL", "HEH", "000", 110, 300),
        ("QFRE", "ECO frequency | تردد التوفير", "FREL", "FREH", "00.0", 40, 70),
        ("QBYV", "Bypass voltage | فولتية الباي باس", "PLV", "PHV", "000", 110, 300),
        ("QBYF", "Bypass frequency | تردد الباي باس", "PSF", "PGF", "00.0", 40, 70),
    };

    readonly FlowLayoutPanel list = new() { Dock = DockStyle.Fill, FlowDirection = FlowDirection.TopDown, WrapContents = false, AutoScroll = true, Padding = new Padding(16) };

    public SettingsForm()
    {
        Text = "UPS settings | إعدادات الجهاز";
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
        var b = new Button { Text = text, AutoSize = true, FlatStyle = FlatStyle.Flat, BackColor = Color.FromArgb(37, 99, 235), ForeColor = Color.White };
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
            list.Controls.Add(new Label { AutoSize = true, Text = "تعذرت قراءة الإعدادات: " + flags });
        else
            foreach (var (code, name, warning) in Options)
            {
                char letter = char.ToLowerInvariant(code);
                bool on = flags[2..split].Contains(letter);
                bool listed = on || flags[(split + 1)..].Contains(letter);
                var row = new FlowLayoutPanel { AutoSize = true, WrapContents = false };
                row.Controls.Add(new Label { Text = listed ? name : name + " (غير معلن)", Width = 360, Height = 30, TextAlign = ContentAlignment.MiddleLeft });
                var button = Flat(on ? "On | مفعل" : "Off | مطفي");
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
                var save = Flat("Set | حفظ");
                save.Click += async (_, _) =>
                {
                    bool isMin = command == limit.Min;
                    if (box.Value < limit.Low || box.Value > limit.High || (isMin ? box.Value >= max : box.Value <= min))
                    {
                        MessageBox.Show("قيمة غير مقبولة");
                        return;
                    }
                    await Apply($"{limit.Name}: {box.Value}", "تأكد من القيمة، لأنها تأثر على حماية الأجهزة.", command + box.Value.ToString(limit.Format, c));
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
                row.Controls.Add(new Label { Text = name, Width = 250, Height = 30, TextAlign = ContentAlignment.MiddleLeft });
                var box = new NumericUpDown { Width = 80, Minimum = 1, Maximum = max, Value = Math.Clamp(value, 1, max) };
                var save = Flat("Set | حفظ");
                save.Click += async (_, _) => await Apply($"{name}: {box.Value}", "يغير حساب نسبة ووقت البطارية. القيمة الحالية لجهازك 24 فولت = بطاريتين.", command((int)box.Value));
                row.Controls.Add(box);
                row.Controls.Add(save);
                list.Controls.Add(row);
            }
            Battery("Batteries in series | عدد البطاريات", count, 9, n => "BATN" + n);
            Battery("Parallel groups | المجاميع المتوازية", groups, 99, n => "BATGN" + n.ToString("00"));
        }

        var defaults = Flat("Defaults | الإعدادات الافتراضية");
        defaults.Click += async (_, _) => await Apply("Defaults", "يرجع كل الخيارات والحدود للافتراضي. يشتغل بس والجهاز بوضع Standby.", "PF");
        list.Controls.Add(defaults);
        list.Enabled = true;
    }

    async Task Apply(string name, string warning, string command)
    {
        if (MessageBox.Show($"{name}\n{warning}\n\nتغيير الإعداد؟", "LithiumUPS", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        list.Enabled = false;
        var reply = await Task.Run(() => Ups.Query(command));
        if (IsDisposed) return;
        if (!reply.Contains("ACK")) MessageBox.Show("الجهاز ما قبل التغيير: " + reply);
        await Reload();
    }
}
