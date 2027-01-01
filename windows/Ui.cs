using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// Dark with teal accent, matching the phone app.
static class Theme
{
    static int Setting(string name) => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, 1) is int v ? v : 1;
    public static readonly bool Dark = true; // same look as the phone
    static Color Pick(int dark, int light) => Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light));
    public static Color Window => Pick(0x07090D, 0xF5F6F8);
    public static Color Card => Pick(0x0D121A, 0xFFFFFF);
    public static Color Stroke => Pick(0x1C2533, 0xE6E8EC);
    public static Color Ink => Pick(0xF2F6FC, 0x1A1A1A);
    public static Color Muted => Pick(0x8C9AB0, 0x5D5D5D);
    public static Color Accent => Pick(0x5CF2B8, 0x0067C0);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    public static void Apply(Control c)
    {
        if (c is Form f)
        {
            // Not f.Handle here: the hidden start creates the handle itself.
            f.HandleCreated += (_, _) => { int dark = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref dark, 4); };
        }
        // Section headings are teal everywhere, as on the phone.
        c.ForeColor = c is Label { Font.Bold: true, Parent: Page } ? Accent : Ink;
        if (c is Label { Parent: Page }) c.BackColor = Card;
        if (c is Button b)
        {
            b.FlatStyle = FlatStyle.Flat;
            b.BackColor = b.Tag as string == "nav" ? Window : Card;
            b.FlatAppearance.BorderColor = Stroke;
            b.FlatAppearance.BorderSize = b.Tag as string == "nav" ? 0 : 1;
        }
        else if (c is TextBoxBase or ComboBox or NumericUpDown or ListControl) c.BackColor = Card;
        else if (c is FlowLayoutPanel && (c.Parent is Row || c.Parent?.Parent is Row)) c.BackColor = Card;
        else if (c is Form or Panel or TabPage) c.BackColor = Window;
        c.ControlAdded += (_, e) => Apply(e.Control!);
        foreach (Control child in c.Controls) Apply(child);
    }
}

// One battery state for the tray icon and the home page. Android uses the same rules.
record Power(bool Ups, bool Charging, bool Low, bool Fault, bool Bypass, bool OnBattery, float? Soc)
{
    public static Power Look(Dictionary<string, string> battery, Dictionary<string, string>? ups)
    {
        float? Num(string k) => battery.TryGetValue(k, out var v) && float.TryParse(v.Split(' ')[0],
            System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var x) ? x : null;
        var status = ups?.GetValueOrDefault("status") ?? "";
        var flags = ups?.GetValueOrDefault("flags") ?? "";
        bool onBattery = status.StartsWith("On battery");
        bool fault = status.Contains("UPS FAULT") || Num("berr") > 0;
        // Mains present means charging, even when the percentage is not rising.
        bool charging = ups != null ? !onBattery : Num("bcur") > 0.05f;
        return new(ups != null, charging, status.Contains("LOW BATTERY") || Num("bsoc") <= 20, fault,
            !onBattery && flags.Length > 2 && flags[2] == '1', onBattery, Num("bsoc") ?? Num("usoc"));
    }

    static readonly Color Red = Color.FromArgb(251, 113, 133), Green = Color.FromArgb(92, 242, 184), Amber = Color.FromArgb(245, 158, 11), Purple = Color.FromArgb(157, 140, 255);
    public Color Fill(Color ink) => Fault ? Red : Bypass ? Purple : Charging ? Green : Low ? Red : OnBattery ? Amber : ink;
    public char Mark => Fault ? '!' : Charging ? 'c' : !Ups ? '?' : ' ';
    public string Title => Fault ? "Fault" : Charging ? (Bypass ? "Charging (ECO / bypass)" : "Charging (mains on)")
        : !Ups ? "UPS not connected" : Low ? "On battery, low" : "On battery";
}

// The home page, drawn to fit the window. Scrolls by wheel or finger when the window is small.
class Board : Panel
{
    public Dictionary<string, string> Data = new();
    public readonly List<(float V, float Load)> History = new();
    public Board() { DoubleBuffered = true; ResizeRedraw = true; }

    // Own thin scrollbar: it matches the page and stops where the content ends.
    float scroll, content, dragY, dragScroll;
    bool dragging, dragged;
    void ScrollTo(float value) { scroll = Math.Clamp(value, 0, Math.Max(0, content - ClientSize.Height)); Invalidate(); }
    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); dragging = e.Button == MouseButtons.Left; dragged = false; dragY = e.Y; dragScroll = scroll; }
    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; }

    public event Action<string>? ModeClicked;
    public event Action? BluetoothClicked;
    readonly List<(RectangleF Area, string Mode)> modes = new();
    readonly List<(RectangleF Area, int Index)> tabs = new();
    int tab;
    // Home cards that open their readings.
    readonly List<(RectangleF Area, string Card)> cardAreas = new();

    void Open(string card)
    {
        if (card == "bluetooth") { BluetoothClicked?.Invoke(); return; }
        if (card == "notes") { tab = 3; Invalidate(); return; }
        string L(string en, string ar) => Loc.Arabic ? ar : en;
        var (title, items) = card switch
        {
            "battery" => (L("Battery", "البطارية"), new[] { ("bsoc", "Charge", "الشحن"), ("bvolt", "Voltage", "الفولتية"), ("bcur", "Current", "التيار"), ("x_power", "Power", "القدرة"), ("x_health", "Health", "الصحة"), ("x_cycles", "Cycles", "الدورات") }),
            "mains" => (L("Mains", "الوطنية"), new[] { ("in", "Input", "الدخل"), ("freq", "Frequency", "التردد"), ("line", "Input source (estimate)", "مصدر الدخل (تقدير)"), ("linestat", "Last minute", "آخر دقيقة") }),
            "ups" => ("UPS", new[] { ("status", "Status", "الحالة"), ("mode", "Operating mode", "وضع التشغيل"), ("in", "Input", "الدخل"), ("out", "Output", "الخرج"), ("freq", "Frequency", "التردد"), ("temp", "UPS temperature", "حرارة UPS"), ("batt", "UPS battery", "بطارية UPS") }),
            "load" => (L("Load", "الحمل"), new[] { ("load", "Load", "الحمل"), ("out", "Output", "الخرج") }),
            "cells" => (L("Cells", "الخلايا"), Enumerable.Range(1, 32).Select(n => ("x_cell" + n, "Cell " + n, "خلية " + n)).Prepend(("bdiff", "Difference", "الفرق")).ToArray()),
            "temp" => (L("Temperature", "الحرارة"), new[] { ("btemp", "Battery temperature", "حرارة البطارية"), ("x_t1", "Sensor 1", "حساس 1"), ("x_t2", "Sensor 2", "حساس 2"), ("x_mos", "MOSFET temperature", "حرارة MOSFET"), ("temp", "UPS temperature", "حرارة UPS") }),
            _ => (L("Remaining", "المتبقي"), new[] { ("brem", "Remaining capacity", "السعة المتبقية"), ("x_capacity", "Capacity", "السعة"), ("bsoc", "Charge", "الشحن") })
        };
        Popup(title, items.Where(r => Data.ContainsKey(r.Item1)).Select(r => (L(r.Item2, r.Item3), Loc.T(Data[r.Item1]))).ToArray());
    }

    // Readings in a window with the app's own colours; closes with Esc or the button.
    void Popup(string title, (string Name, string Value)[] rows)
    {
        float s = DeviceDpi / 96f;
        int P(float v) => (int)(v * s);
        var box = new Form { FormBorderStyle = FormBorderStyle.None, StartPosition = FormStartPosition.CenterParent, ShowInTaskbar = false,
            BackColor = Theme.Stroke, Padding = new Padding(1), KeyPreview = true, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink,
            RightToLeft = Loc.Direction, Font = new Font(Loc.Face, 10.5f) };
        var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 2, BackColor = Theme.Card, Padding = new Padding(P(20)),
            MaximumSize = new Size(0, P(560)) };
        Label Text(string t, Color c) => new() { Text = t, ForeColor = c, AutoSize = true, Margin = new Padding(P(4), P(5), P(24), P(5)) };
        var head = Text(title, Theme.Accent);
        table.Controls.Add(head, 0, 0);
        table.SetColumnSpan(head, 2);
        if (rows.Length == 0) table.Controls.Add(Text("—", Theme.Muted), 0, 1);
        for (int i = 0; i < rows.Length; i++)
        {
            table.Controls.Add(Text(rows[i].Name, Theme.Muted), 0, i + 1);
            table.Controls.Add(Text(rows[i].Value, Theme.Ink), 1, i + 1);
        }
        table.AutoScroll = rows.Length > 14;
        var close = new Button { Text = Loc.Arabic ? "إغلاق" : "Close", FlatStyle = FlatStyle.Flat, BackColor = Theme.Accent, ForeColor = global::Ui.OnAccent,
            Dock = DockStyle.Fill, Height = P(38), Margin = new Padding(P(4), P(12), P(4), 0) };
        close.FlatAppearance.BorderSize = 0;
        close.Click += (_, _) => box.Close();
        table.Controls.Add(close, 0, rows.Length + 2);
        table.SetColumnSpan(close, 2);
        box.Controls.Add(table);
        box.KeyDown += (_, e) => { if (e.KeyCode == Keys.Escape) box.Close(); };
        box.FormClosed += (_, _) => box.Dispose();
        box.ShowDialog(FindForm());
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging && Math.Abs(e.Y - dragY) > 8) dragged = true;
        if (dragging && dragged)
        {
            // On the bar the page follows the pointer; elsewhere it follows the finger.
            bool bar = Loc.Arabic ? e.X < 24 : e.X > ClientSize.Width - 24;
            ScrollTo(dragScroll + (bar ? (e.Y - dragY) * content / ClientSize.Height : dragY - e.Y));
            return;
        }
        Cursor = cardAreas.Any(c => c.Area.Contains(e.Location)) || tabs.Any(t => t.Area.Contains(e.Location)) || modes.Any(m => m.Area.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
    }

    // Fonts are reused between repaints: creating dozens on every frame made scrolling heavy.
    static readonly Dictionary<(string, float), Font> fonts = new();
    static Font Cached(string face, float px) => fonts.TryGetValue((face, px), out var f) ? f : fonts[(face, px)] = new Font(face, px, GraphicsUnit.Pixel);


    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (dragged) return;
        foreach (var (area, index) in tabs.ToArray())
            if (area.Contains(e.Location)) { tab = index; Invalidate(); return; }
        foreach (var (area, mode) in modes.ToArray())
            if (area.Contains(e.Location)) { ModeClicked?.Invoke(mode); return; }
        if (e.Button == MouseButtons.Left)
            foreach (var (area, card) in cardAreas.ToArray())
                if (area.Contains(e.Location)) { Open(card); return; }
    }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollTo(scroll - e.Delta); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        string V(string k) => Data.GetValueOrDefault(k, "—");
        // Mirrors the home page in Arabic.
        float X(float x, float w) => Loc.Arabic ? ClientSize.Width - x - w : x;
        void Text(string t, float px, Color c, float x, float y, float w, bool bold = false)
        {
            var font = Cached(Loc.Arabic ? (bold ? "Segoe UI Semibold" : "Segoe UI") : bold ? "Segoe UI Variable Display Semib" : "Segoe UI Variable Text", px);
            TextRenderer.DrawText(g, Loc.T(t), font, new Rectangle((int)X(x, w), (int)y, (int)w, (int)(px * 1.6f)), c, TextFormatFlags.EndEllipsis | Loc.Flags(Loc.T(t)));
        }
        void Card(RectangleF r)
        {
            r.X = X(r.X, r.Width);
            using var path = new GraphicsPath();
            float d = 20 * DeviceDpi / 96f;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(Theme.Card);
            using var pen = new Pen(Theme.Dark ? Theme.Card : Theme.Stroke);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        float s = DeviceDpi / 96f, gap = 8 * s, x0 = 20 * s, width = ClientSize.Width - 40 * s, y = 16 * s - scroll;
        Text("Home", 26 * s, Theme.Ink, x0, y, width, true);
        var chipArea = new RectangleF(X(x0 + width - 190 * s, 190 * s), y, 190 * s, 38 * s);
        global::Ui.Box(g, chipArea, Theme.Card, Theme.Card, 18 * s);
        TextRenderer.DrawText(g, Loc.T(Data.GetValueOrDefault("bsrc") == "pc" ? (Loc.Arabic ? "البلوتوث متصل" : "Bluetooth connected") : (Loc.Arabic ? "البلوتوث" : "Bluetooth")),
            Cached(Loc.Face, 13 * s), Rectangle.Round(chipArea), Theme.Accent, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        y += 48 * s;

        // Same layout as the phone: warnings first, used by the banner and the Notes list.
        string L(string en, string ar) => Loc.Arabic ? ar : en;
        float? N(string k) => float.TryParse(V(k).Split(' ')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
        var notes = new List<(string, string)>();
        if (Data.ContainsKey("x_alarms") && V("x_alarms") != "None") notes.Add((L("BMS alarm", "إنذار BMS"), V("x_alarms")));
        if (N("bdiff") > 0.03f) notes.Add((L("Cells unbalanced", "الخلايا غير متوازنة"), V("bdiff")));
        if (N("s_cut") < 0) notes.Add((L("Charging allowed below 0 °C", "الشحن مسموح تحت الصفر"), V("s_cut")));
        if (N("s_cot") > 60) notes.Add((L("Charge heat cutoff is high", "حد حرارة الشحن عالي"), V("s_cot")));
        if (N("s_chg") > N("s_capset")) notes.Add((L("Charge current above 1C", "تيار الشحن عالي"), V("s_chg")));
        // Same as the phone: segmented gauge, energy flow, cards, warnings.
        var src = V("bsrc");
        var look = Power.Look(Data, Data.ContainsKey("status") ? Data : null);
        void Mid(string t, float px, Color c, float cx, float cy, float w) => TextRenderer.DrawText(g, Loc.T(t), Cached(Loc.Face, px),
            new Rectangle((int)(cx - w / 2), (int)(cy - px), (int)w, (int)(px * 2)), c, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        cardAreas.Clear();
        cardAreas.Add((chipArea, "bluetooth"));
        // One column in the phone's order: status banner, drawing, battery card, four tiles.
        float side = Math.Min(width, 520 * s), k = side / 358f, start = x0 + (width - side) / 2;
        void Wide(float left, Action draw, params (RectangleF R, string Card)[] hits)
        {
            float px = X(left, side);
            foreach (var h in hits) cardAreas.Add((new RectangleF(px + h.R.X * k, y + h.R.Y * k, h.R.Width * k, h.R.Height * k), h.Card));
            var state = g.Save();
            g.TranslateTransform(px, y);
            g.ScaleTransform(k, k);
            draw();
            g.Restore(state);
        }
        var grey = Theme.Muted;
        Color Heat(string key, float warm, float hot, float cold = float.MinValue) => N(key) is not float t ? Theme.Ink
            : t >= hot ? Color.FromArgb(251, 113, 133) : t >= warm ? Color.FromArgb(245, 158, 11)
            : t < cold ? Color.FromArgb(56, 189, 248) : Theme.Accent;
        var green = Theme.Accent;
        // GDI+ text, because it follows the scaling above.
        void T(string t, float cx, float cy, float px, Color c, bool bold = false)
        {
            using var brush = new SolidBrush(c);
            using var format = new StringFormat { Alignment = StringAlignment.Center, LineAlignment = StringAlignment.Center };
            g.DrawString(Loc.T(t), Cached(bold ? "Segoe UI Semibold" : "Segoe UI", px), brush, cx, cy, format);
        }
        void Box(float bx, float by, float bw, float bh, Color c, float radius = 18) =>
            global::Ui.Box(g, new RectangleF(bx, by, bw, bh), c, c, radius);

        var banner = new RectangleF(start, y, side, 44 * s);
        global::Ui.Box(g, banner, Theme.Card, Theme.Card, 14 * s);
        var health = !look.Ups ? "—" : look.Fault ? L("Fault", "خطر") : look.OnBattery ? L("Battery", "بطارية") : look.Bypass ? "Bypass" : L("OK", "سليم");
        var line = V("line") == "—" ? "" : "  •  " + Loc.T(V("line"));
        Mid(Loc.T(V("status")) + line + "  •  " + health, 14 * s, look.Fill(Theme.Accent), x0 + width / 2, y + 22 * s, side);
        y += 44 * s + gap;
        Wide(start, () =>
        {
            // Flat: mains, UPS and load in a row, the battery under the UPS.
            using (var flow = new Pen(look.Ups && !look.OnBattery ? look.Fill(green) : Theme.Stroke, 4) { DashStyle = DashStyle.Dot })
            {
                g.DrawLine(flow, 108, 95, 250, 95);
                g.DrawLine(flow, 179, 160, 179, 232);
            }
            void Node(float left, string name, string value)
            {
                float nx = Loc.Arabic ? 358 - left - 108 : left;
                Box(nx, 40, 108, 112, Theme.Card);
                T(name, nx + 54, 70, 13, grey); T(value, nx + 54, 106, 19, Theme.Ink, true);
            }
            Node(0, L("Mains", "الوطنية"), V("in"));
            Node(250, L("Load", "الحمل"), V("load"));
            Box(119, 28, 120, 136, Theme.Card);
            T("UPS", 179, 52, 15, look.Fill(Theme.Accent), true);
            T(L("Output", "الإخراج"), 179, 82, 12, grey); T(V("out"), 179, 105, 19, Theme.Ink, true);
            T(V("temp"), 179, 140, 13, Heat("temp", 40, 50));
            Box(0, 232, 358, 96, Theme.Card);
            float left1 = Loc.Arabic ? 268 : 90, left2 = Loc.Arabic ? 90 : 268;
            T(src == "ups" ? "≈ " + V("usoc") : V("bsoc"), left1, 268, 30, Theme.Ink, true); T(L("Battery", "البطارية"), left1, 303, 12, grey);
            T(V("brem"), left2, 268, 22, Theme.Ink, true); T(L("Remaining", "المتبقي"), left2, 303, 12, grey);
        }, (new RectangleF(0, 30, 119, 170), "mains"), (new RectangleF(119, 20, 120, 180), "ups"),
           (new RectangleF(239, 30, 119, 170), "load"), (new RectangleF(0, 240, 358, 85), "remaining"));

        y += 336 * k + gap;
        Wide(start, () =>
        {
            float? volts = N("bvolt"), amps = N("bcur"), capacity = N("x_capacity"), remaining = N("brem");
            var eta = L("Battery", "البطارية");
            if (amps > 0.05f && capacity - remaining > 0.05f)
            {
                var minutes = (int)Math.Round((capacity!.Value - remaining!.Value) / amps!.Value * 60);
                eta = Loc.Arabic ? $"للامتلاء: {minutes / 60} س {minutes % 60} د" : $"Full in {minutes / 60} h {minutes % 60} min";
            }
            Box(0, 0, 358, 132, Theme.Card);
            T(L("Battery", "البطارية") + "  LiFePO4", 179, 20, 16, Theme.Ink, true);
            T(eta == L("Battery", "البطارية") ? look.Title : Loc.T(look.Title) + "  •  " + eta, 179, 40, 11, Theme.Accent);
            Box(14, 52, 330, 8, Theme.Stroke, 4);
            float percent = Math.Clamp((float)(look.Soc ?? 0), 0, 100);
            if (percent > 2) Box(14, 52, 3.3f * percent, 8, look.Fill(Theme.Accent), 4);
            var chips = new[] { (L("Voltage", "الفولتية"), V("bvolt")), (L("Current", "التيار"), V("bcur")),
                (L("Power", "القدرة"), volts != null && amps != null ? (volts.Value * amps.Value).ToString("0") + " W" : "—") };
            for (int i = 0; i < 3; i++)
            {
                float bx = 14 + (Loc.Arabic ? 2 - i : i) * 112.7f;
                Box(bx, 70, 104.6f, 50, Theme.Window, 12);
                T(chips[i].Item2, bx + 52, 86, 16, Theme.Ink, true);
                T(chips[i].Item1, bx + 52, 107, 11, grey);
            }
            void Tile(int i, Color accent, string name, string value, string note, Color? ink = null)
            {
                float bx = (i % 2 == 0) != Loc.Arabic ? 0 : 184, by = 142 + i / 2 * 101;
                Box(bx, by, 174, 96, Theme.Card);
                Box(bx + 12, by + 12, 10, 24, accent, 4);
                T(name, bx + 96, by + 24, 13, grey);
                T(value, bx + 87, by + 55, 22, ink ?? Theme.Ink, true);
                T(note, bx + 87, by + 80, 11, grey);
            }
            var cells = Enumerable.Range(1, 32).Count(n => Data.ContainsKey("x_cell" + n));
            Tile(0, Color.FromArgb(143, 180, 255), L("Frequency", "التردد"), V("freq"), V("line") == "—" ? "" : V("line"));
            Tile(1, green, L("Cell balance", "توازن الخلايا"), V("bdiff"), cells > 0 ? cells + L(" cells", " خلايا") : "");
            float? bms = N("bvolt"), ups = N("batt");
            Tile(2, Color.FromArgb(157, 140, 255), L("BMS / UPS voltage gap", "فرق الفولتية BMS / UPS"),
                bms != null && ups != null ? "Δ " + Math.Abs(bms.Value - ups.Value).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " V" : "—",
                "UPS " + V("batt"));
            Tile(3, Color.FromArgb(255, 184, 107), L("Temperature (cells / MOS)", "الحرارة (خلايا / MOS)"), V("btemp") + " / " + V("x_mos"), "", Heat("btemp", 40, 45, 5));
        }, (new RectangleF(0, 0, 358, 132), "battery"),
           (new RectangleF(Loc.Arabic ? 184 : 0, 142, 174, 96), "mains"), (new RectangleF(Loc.Arabic ? 0 : 184, 142, 174, 96), "cells"),
           (new RectangleF(Loc.Arabic ? 184 : 0, 243, 174, 96), "battery"), (new RectangleF(Loc.Arabic ? 0 : 184, 243, 174, 96), "temp"));
        y += 339 * k + gap;

        if (notes.Count > 0)
        {
            var area = new RectangleF(x0, y, width, 48 * s);
            var back = Color.FromArgb(42, 33, 16);
            global::Ui.Box(g, area, back, back, 14 * s);
            Mid(Loc.Arabic ? "تحتاج مراجعة: " + notes.Count : "Needs review: " + notes.Count, 15 * s, Color.FromArgb(255, 197, 107), x0 + width / 2, y + 24 * s, width);
            cardAreas.Add((area, "notes"));
            y += 48 * s + gap;
        }

        // Operating mode, changed directly from here.
        Card(new RectangleF(x0, y, width, 84 * s));
        Text("Operating mode", 13 * s, Theme.Muted, x0 + 16 * s, y + 8 * s, width - 32 * s);
        modes.Clear();
        var names = new[] { "Normal", "ECO", "Converter" };
        float mw = (width - 32 * s - 2 * gap) / 3;
        for (int i = 0; i < 3; i++)
        {
            var area = new RectangleF(X(x0 + 16 * s + i * (mw + gap), mw), y + 34 * s, mw, 38 * s);
            bool active = V("mode") == names[i];
            global::Ui.Box(g, area, active ? Theme.Accent : Theme.Window, active ? Theme.Accent : Theme.Stroke, 12 * s);
            var font = Cached(Loc.Face, 14 * s);
            TextRenderer.DrawText(g, Loc.T(names[i]), font, Rectangle.Round(area), active ? global::Ui.OnAccent : Theme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            if (Data.ContainsKey("status")) modes.Add((area, names[i]));
        }
        y += 84 * s + gap;

        // The three battery sources side by side; the one in use has the accent border.
        var list = new[] { ("pc", "psoc", "PC Bluetooth"), ("phone", "msoc", "Phone (backup)"), ("ups", "usoc", "UPS estimate") };
        float sw = (width - 2 * gap) / 3;
        for (int i = 0; i < 3; i++)
        {
            var (id, field, name) = list[i];
            float x = x0 + i * (sw + gap);
            cardAreas.Add((new RectangleF(X(x, sw), y, sw, 82 * s), id == "ups" ? "ups" : "battery"));
            Card(new RectangleF(x, y, sw, 82 * s));
            bool used = src == id;
            if (used) { using var mark = new Pen(Theme.Accent, 2 * s); using var ring = global::Ui.Round(new RectangleF(X(x, sw) + s, y + s, sw - 2 * s, 80 * s), 18 * s); g.DrawPath(mark, ring); }
            var note = used ? "In use" : "Not available";
            if (!used && Percent(V(field)) is float other)
                note = Percent(V(src == "ups" ? "usoc" : "bsoc")) is float now ? $"{other - now:+0;-0;0}% vs. in use" : "Available";
            Text(name, 13 * s, Theme.Muted, x + 12 * s, y + 8 * s, sw - 16 * s);
            Text((id == "ups" && V(field) != "—" ? "≈ " : "") + V(field), 22 * s, Theme.Ink, x + 12 * s, y + 30 * s, sw - 16 * s, true);
            Text(note, 12 * s, used ? Theme.Accent : Theme.Muted, x + 12 * s, y + 58 * s, sw - 16 * s);
        }
        y += 82 * s + gap;

        static float? Percent(string t) => float.TryParse(t.Split(' ')[0], out var p) ? p : null;

        (string, string)[] Pick(params (string Key, string En, string Ar)[] items) => items.Select(r => (L(r.En, r.Ar), V(r.Key))).ToArray();
        var sections = new[] {
            (L("Battery", "البطارية"), Pick(("bvolt", "Voltage", "الفولتية"), ("bcur", "Current", "التيار"), ("brem", "Remaining capacity", "السعة المتبقية"), ("btemp", "Battery temperature", "حرارة البطارية"), ("x_health", "Health", "الصحة"), ("x_mos", "MOSFET temperature", "حرارة MOSFET"))),
            (L("Cells", "الخلايا"), Enumerable.Range(1, 32).Where(n => Data.ContainsKey("x_cell" + n)).Select(n => (L("Cell ", "خلية ") + n, V("x_cell" + n))).Prepend((L("Difference", "الفرق"), V("bdiff"))).ToArray()),
            ("UPS", Pick(("in", "Input", "الدخل"), ("out", "Output", "الخرج"), ("load", "Load", "الحمل"), ("batt", "UPS battery", "بطارية UPS"), ("freq", "Frequency", "التردد"), ("temp", "UPS temperature", "حرارة UPS"), ("line", "Input source (estimate)", "مصدر الدخل (تقدير)"), ("linestat", "Last minute", "آخر دقيقة"))),
            (L("Notes", "ملاحظات") + (notes.Count > 0 ? $" ({notes.Count})" : ""), notes.ToArray()) };
        tabs.Clear();
        float chip = (width - 3 * gap) / 4;
        for (int i = 0; i < sections.Length; i++)
        {
            var area = new RectangleF(X(x0 + i * (chip + gap), chip), y, chip, 40 * s);
            global::Ui.Box(g, area, i == tab ? Theme.Accent : Theme.Card, i == tab ? Theme.Accent : Theme.Stroke, 12 * s);
            TextRenderer.DrawText(g, sections[i].Item1, Cached(Loc.Face, 13 * s), Rectangle.Round(area), i == tab ? global::Ui.OnAccent : Theme.Ink,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
            tabs.Add((area, i));
        }
        y += 40 * s + gap;
        var shown = sections[tab].Item2;
        float high = Math.Max(1, shown.Length) * 30 * s + 16 * s;
        Card(new RectangleF(x0, y, width, high));
        if (shown.Length == 0) Text(L("No notes", "ماكو ملاحظات"), 13 * s, Theme.Muted, x0 + 16 * s, y + 12 * s, width - 32 * s);
        for (int i = 0; i < shown.Length; i++)
        {
            float ry = y + 12 * s + i * 30 * s;
            Text(shown[i].Item1, 13 * s, Theme.Muted, x0 + 16 * s, ry, width / 2);
            Text(shown[i].Item2, 13 * s, Theme.Ink, x0 + width / 2, ry, width / 2 - 16 * s);
        }
        y += high + gap;

        float ch = Math.Max(140 * s, Height - (y + scroll) - 12 * s);
        Card(new RectangleF(x0, y, width, ch));
        Text("Last hour: input voltage (blue), load (orange)", 12 * s, Theme.Muted, x0 + 16 * s, y + 8 * s, width - 32 * s);
        void Line(Color color, Func<(float V, float Load), float> value)
        {
            if (History.Count < 2) return;
            using var pen = new Pen(color, 1.5f * s);
            g.DrawLines(pen, History.Select((h, i) => new PointF(x0 + 12 * s + i * (width - 24 * s) / (History.Count - 1),
                y + ch - 8 * s - Math.Clamp(value(h), 0, 1) * (ch - 36 * s))).ToArray());
        }
        Line(Theme.Accent, h => h.V / 260);
        Line(Color.Orange, h => h.Load / 100);

        content = y + ch + 12 * s + scroll;
        if (scroll > Math.Max(0, content - ClientSize.Height)) ScrollTo(scroll);
        if (content > ClientSize.Height)
        {
            float thumb = Math.Max(40 * s, ClientSize.Height * ClientSize.Height / content);
            float top = scroll / (content - ClientSize.Height) * (ClientSize.Height - thumb);
            var bar = new RectangleF(Loc.Arabic ? 5 * s : ClientSize.Width - 11 * s, top + 4 * s, 6 * s, thumb - 8 * s);
            global::Ui.Box(g, bar, Theme.Stroke, Theme.Stroke, 6 * s);
        }
    }
}
