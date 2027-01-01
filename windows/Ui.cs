using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// Dark with teal accent, matching the phone app.
static class Theme
{
    static int Setting(string name) => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, 1) is int v ? v : 1;
    public static readonly bool Dark = true; // same look as the phone
    static Color Pick(int dark, int light) => Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light));
    public static Color Window => Pick(0x07080D, 0xF5F6F8);
    public static Color Card => Pick(0x11131C, 0xFFFFFF);
    public static Color Stroke => Pick(0x1C1F2E, 0xE6E8EC);
    public static Color Ink => Pick(0xFFFFFF, 0x1A1A1A);
    public static Color Muted => Pick(0xC5C5C5, 0x5D5D5D);
    public static Color Accent => Pick(0x7DFFC3, 0x0067C0);

    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr h, int attribute, ref int value, int size);

    public static void Apply(Control c)
    {
        if (c is Form f)
        {
            // Not f.Handle here: the hidden start creates the handle itself.
            f.HandleCreated += (_, _) => { int dark = Dark ? 1 : 0; DwmSetWindowAttribute(f.Handle, 20, ref dark, 4); };
        }
        c.ForeColor = Ink;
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

    static readonly Color Red = Color.FromArgb(232, 72, 72), Green = Color.FromArgb(108, 203, 95), Amber = Color.FromArgb(252, 185, 0);
    public Color Fill(Color ink) => Fault ? Red : Charging ? Green : Low ? Red : OnBattery ? Amber : ink;
    public char Mark => Fault ? '!' : Charging ? 'c' : !Ups ? '?' : ' ';
    public string Title => Fault ? "Fault" : Charging ? (Bypass ? "Charging (ECO / bypass)" : "Charging (mains on)")
        : !Ups ? "UPS not connected" : Low ? "On battery, low" : "On battery";
}

// The home page, drawn to fit the window. Scrolls by wheel or finger when the window is small.
class Board : Panel
{
    public Dictionary<string, string> Data = new();
    public readonly List<(float V, float Load)> History = new();
    public Board() { DoubleBuffered = true; ResizeRedraw = true; AutoScroll = true; global::Ui.DarkScroll(this); }

    public event Action<string>? ModeClicked;
    readonly List<(RectangleF Area, string Mode)> modes = new();
    readonly List<(RectangleF Area, int Index)> tabs = new();
    int tab;
    // Home cards that open their readings.
    readonly List<(RectangleF Area, string Card)> cardAreas = new();

    void Open(string card)
    {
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
        var rows = items.Where(r => Data.ContainsKey(r.Item1)).Select(r => L(r.Item2, r.Item3) + ":  \u2068" + Loc.T(Data[r.Item1]) + "\u2069").ToArray();
        MessageBox.Show(FindForm(), rows.Length == 0 ? "—" : string.Join("\n", rows), title, MessageBoxButtons.OK, MessageBoxIcon.None,
            MessageBoxDefaultButton.Button1, Loc.Arabic ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Cursor = cardAreas.Any(c => c.Area.Contains(e.Location)) || tabs.Any(t => t.Area.Contains(e.Location)) || modes.Any(m => m.Area.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
    }

    // Fonts are reused between repaints: creating dozens on every frame made scrolling heavy.
    static readonly Dictionary<(string, float), Font> fonts = new();
    static Font Cached(string face, float px) => fonts.TryGetValue((face, px), out var f) ? f : fonts[(face, px)] = new Font(face, px, GraphicsUnit.Pixel);


    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        foreach (var (area, index) in tabs.ToArray())
            if (area.Contains(e.Location)) { tab = index; Invalidate(); return; }
        foreach (var (area, mode) in modes.ToArray())
            if (area.Contains(e.Location)) { ModeClicked?.Invoke(mode); return; }
        if (e.Button == MouseButtons.Left)
            foreach (var (area, card) in cardAreas.ToArray())
                if (area.Contains(e.Location)) { Open(card); return; }
    }

    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); AutoScrollMinSize = new Size(0, (Data.ContainsKey("x_cell9") ? 2100 : 1500) * DeviceDpi / 96); }
    protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }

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
        float s = DeviceDpi / 96f, gap = 8 * s, x0 = 20 * s, width = ClientSize.Width - 40 * s, y = 16 * s + AutoScrollPosition.Y;
        Text("Home", 26 * s, Theme.Ink, x0, y, width, true);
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
        void Tap(string card, float x, float top, float w, float h) => cardAreas.Add((new RectangleF(X(x, w), top, w, h), card));
        Tap("battery", x0, y, width, 258 * s);
        Card(new RectangleF(x0, y, width, 258 * s));
        float mid = x0 + width / 2, base0 = y + 160 * s;
        int lit = (int)Math.Round((look.Soc ?? 0) * 0.4f);
        for (int i = 0; i < 40; i++)
        {
            double a = Math.PI * (1 - i / 39.0); float c = (float)Math.Cos(a), n = (float)Math.Sin(a);
            using var pen = new Pen(i < lit ? look.Fill(Theme.Accent) : Theme.Stroke, 5 * s) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawLine(pen, mid + 112 * s * c, base0 - 112 * s * n, mid + 136 * s * c, base0 - 136 * s * n);
        }
        Mid(src == "ups" ? "≈ " + V("usoc") : V("bsoc"), 46 * s, Theme.Ink, mid, y + 120 * s, 200 * s);
        Mid(look.Title, 14 * s, Theme.Muted, mid, y + 186 * s, width);
        if (Data.ContainsKey("bvolt")) Mid(V("bvolt") + "   |   " + V("bcur"), 16 * s, Theme.Ink, mid, y + 214 * s, width);
        // Charging speed: watts, percent per hour and a rough time to full.
        float? Num(string k) => float.TryParse(V(k).Split(' ')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;
        if (Num("bcur") is float amps && amps > 0.05f && Num("bvolt") is float volts)
        {
            var speed = (Loc.Arabic ? "سرعة الشحن: " : "Charging speed: ") + (volts * amps).ToString("0") + " W";
            if (Num("x_capacity") is float capacity && capacity > 0)
            {
                speed += "  |  " + (amps / capacity * 100).ToString("0.0") + " %/h";
                if (Num("brem") is float remaining && capacity - remaining > 0.05f)
                    speed += "  |  " + (Loc.Arabic ? "للامتلاء تقريباً: " : "Full in about: ") + ((capacity - remaining) / amps * 60).ToString("0") + " min";
            }
            Mid(speed, 13 * s, Theme.Accent, mid, y + 236 * s, width);
        }
        y += 258 * s + gap;

        Card(new RectangleF(x0, y, width, 110 * s));
        var nodes = new[] { (V("in"), Loc.Arabic ? "الوطنية" : "Mains"), ("UPS", V("temp")), (V("load"), Loc.Arabic ? "الحمل" : "Load") };
        for (int i = 0; i < 3; i++)
        {
            float cx = x0 + width * (Loc.Arabic ? 5 - 2 * i : 2 * i + 1) / 6;
            cardAreas.Add((new RectangleF(cx - width / 6, y, width / 3, 110 * s), new[] { "mains", "ups", "load" }[i])); // cx is already mirrored
            using (var round = new SolidBrush(Theme.Stroke)) g.FillEllipse(round, cx - 36 * s, y + 8 * s, 72 * s, 72 * s);
            Mid(nodes[i].Item1, 13 * s, Theme.Ink, cx, y + 44 * s, 72 * s);
            Mid(nodes[i].Item2, 13 * s, Theme.Muted, cx, y + 95 * s, width / 4);
        }
        if (look.Ups && !look.OnBattery)
        {
            using var flow = new Pen(Theme.Accent, 3 * s) { DashStyle = DashStyle.Dot };
            g.DrawLine(flow, x0 + width / 6 + 44 * s, y + 44 * s, x0 + width / 2 - 44 * s, y + 44 * s);
            g.DrawLine(flow, x0 + width / 2 + 44 * s, y + 44 * s, x0 + width * 5 / 6 - 44 * s, y + 44 * s);
        }
        y += 110 * s + gap;

        // Large cells card with bars; temperature and remaining stacked beside it.
        float big = (width - gap) * 0.56f, side = width - gap - big;
        var mint = Theme.Accent;
        var left = new RectangleF(X(x0, big), y, big, 188 * s);
        cardAreas.Add((left, "cells"));
        global::Ui.Box(g, left, mint, mint, 18 * s);
        Mid(Loc.Arabic ? "الخلايا" : "Cells", 13 * s, Color.Black, left.X + big / 2, y + 22 * s, big);
        Mid(V("bdiff"), 26 * s, Color.Black, left.X + big / 2, y + 58 * s, big);
        var cells = Enumerable.Range(1, 32).Select(n => N("x_cell" + n)).Where(v => v != null).Select(v => v!.Value).ToArray();
        float bar = (big - 32 * s) / Math.Max(1, cells.Length);
        using (var dark = new SolidBrush(Color.FromArgb(6, 43, 27)))
        using (var bad = new SolidBrush(Color.FromArgb(200, 60, 60)))
            for (int i = 0; i < cells.Length; i++)
            {
                float h = Math.Clamp((cells[i] - 2.5f) / 1.15f, 0.1f, 1f) * 84 * s;
                g.FillRectangle(cells[i] < 2.8f || cells[i] > 3.55f ? bad : dark, left.X + 16 * s + i * bar + s, y + 174 * s - h, bar - 2 * s, h);
            }
        var small = new[] { ("temp", Loc.Arabic ? "الحرارة" : "Temperature", V("btemp"), Theme.Card, Theme.Ink), ("remaining", Loc.Arabic ? "المتبقي" : "Remaining", V("brem"), Color.FromArgb(143, 123, 255), Color.Black) };
        for (int i = 0; i < 2; i++)
        {
            var area = new RectangleF(X(x0 + big + gap, side), y + i * (90 * s + gap), side, 90 * s);
            cardAreas.Add((area, small[i].Item1));
            global::Ui.Box(g, area, small[i].Item4, small[i].Item4, 18 * s);
            Mid(small[i].Item2, 12 * s, small[i].Item5, area.X + side / 2, area.Y + 24 * s, side);
            Mid(small[i].Item3, 22 * s, small[i].Item5, area.X + side / 2, area.Y + 60 * s, side);
        }
        y += 188 * s + gap;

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

        float ch = Math.Max(140 * s, Height - (y - AutoScrollPosition.Y) - 12 * s);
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
    }
}
