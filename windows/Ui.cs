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

    public event Action? BluetoothClicked;
    public event Action? ReviewClicked;
    public readonly List<float> Hz = new(); // the small frequency line, as on the phone
    // Home cards that open their readings.
    readonly List<(RectangleF Area, string Card)> cardAreas = new();

    void Open(string card)
    {
        if (card == "bluetooth") { BluetoothClicked?.Invoke(); return; }
        if (card == "notes") { ReviewClicked?.Invoke(); return; }
        string L(string en, string ar) => Loc.Arabic ? ar : en;
        var (title, items) = card switch
        {
            "battery" => (L("Battery", "البطارية"), new[] { ("bsoc", "Charge", "الشحن"), ("bvolt", "Voltage", "الفولتية"), ("bcur", "Current", "التيار"), ("x_power", "Power", "القدرة"), ("x_health", "Health", "الصحة"), ("x_cycles", "Cycles", "الدورات") }),
            "mains" => (L("Mains", "الوطنية"), new[] { ("in", "Input", "الدخل"), ("freq", "Frequency", "التردد"), ("line", "Input source (estimate)", "مصدر الدخل (تقدير)"), ("linestat", "Last minute", "آخر دقيقة") }),
            "ups" => ("UPS", new[] { ("status", "Status", "الحالة"), ("mode", "Operating mode", "وضع التشغيل"), ("in", "Input", "الدخل"), ("out", "Output", "الخرج"), ("freq", "Frequency", "التردد"), ("temp", "UPS temperature", "حرارة UPS"), ("batt", "UPS battery", "بطارية UPS") }),
            "load" => (L("Load", "الحمل"), new[] { ("load", "Load", "الحمل"), ("out", "Output", "الخرج") }),
            "cells" => (L("Cells", "الخلايا"), Enumerable.Range(1, 32).Select(n => ("x_cell" + n, "Cell " + n, "خلية " + n)).Prepend(("bdiff", "Difference", "الفرق")).ToArray()),
            "cable" => (L("DC cable (BMS ↔ UPS)", "كيبل DC (BMS ↔ UPS)"), new[] { ("bvolt", "BMS voltage", "فولتية BMS"), ("batt", "UPS voltage", "فولتية UPS"), ("bcur", "Current", "التيار") }),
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
        Cursor = cardAreas.Any(c => c.Area.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
    }

    // Fonts are reused between repaints: creating dozens on every frame made scrolling heavy.
    static readonly Dictionary<(string, float), Font> fonts = new();
    static Font Cached(string face, float px) => fonts.TryGetValue((face, px), out var f) ? f : fonts[(face, px)] = new Font(face, px, GraphicsUnit.Pixel);


    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (dragged) return;
        if (e.Button == MouseButtons.Left)
            foreach (var (area, card) in cardAreas.ToArray())
                if (area.Contains(e.Location)) { Open(card); return; }
    }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); ScrollTo(scroll - e.Delta); }

    static readonly Color Mint = Color.FromArgb(92, 242, 184), Cyan = Color.FromArgb(56, 189, 248), Amber = Color.FromArgb(245, 158, 11),
        Coral = Color.FromArgb(251, 113, 133), Purple = Color.FromArgb(157, 140, 255), Dim = Color.FromArgb(94, 109, 132);

    static Color Hex(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);

    float? N(string k) => float.TryParse(Data.GetValueOrDefault(k, "").Replace("≈", "").Trim().Split(' ')[0],
        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    // The phone's Home page (home.html), in the same order and proportions.
    // Everything is drawn in one 360 unit wide column, then scaled to the window.
    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAliasGridFit;
        float s = DeviceDpi / 96f;
        float k = Math.Max(0.5f, Math.Min(ClientSize.Width - 32 * s, 540 * s) / 360f);
        float ox = (ClientSize.Width - 360 * k) / 2, oy = 8 * s - scroll;
        cardAreas.Clear();

        var state = g.Save();
        g.TranslateTransform(ox, oy);
        g.ScaleTransform(k, k);
        float height = DrawHome(g, (x, y, w, h, card) => cardAreas.Add((new RectangleF(ox + x * k, oy + y * k, w * k, h * k), card)));
        g.Restore(state);

        content = height * k + 20 * s;
        if (scroll > Math.Max(0, content - ClientSize.Height)) ScrollTo(scroll);
        if (content > ClientSize.Height)
        {
            float thumb = Math.Max(40 * s, ClientSize.Height * ClientSize.Height / content);
            float top = scroll / (content - ClientSize.Height) * (ClientSize.Height - thumb);
            var bar = new RectangleF(Loc.Arabic ? 5 * s : ClientSize.Width - 11 * s, top + 4 * s, 6 * s, thumb - 8 * s);
            global::Ui.Box(g, bar, Theme.Stroke, Theme.Stroke, 6 * s);
        }
    }

    // Text placed by its left, centre or right edge (-1, 0, 1), vertically centred on cy.
    static void Str(Graphics g, string t, float x, float cy, float px, Color c, int align = 0, bool bold = false)
    {
        var font = Cached(bold ? "Segoe UI Semibold" : "Segoe UI", px);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces;
        if (Loc.HasArabic(t)) format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
        var size = g.MeasureString(t, font, PointF.Empty, format);
        format.Alignment = StringAlignment.Center;
        format.LineAlignment = StringAlignment.Center;
        using var brush = new SolidBrush(c);
        g.DrawString(t, font, brush, x - align * size.Width / 2, cy, format);
    }

    static float Measure(Graphics g, string t, float px, bool bold = false) =>
        g.MeasureString(t, Cached(bold ? "Segoe UI Semibold" : "Segoe UI", px), PointF.Empty, StringFormat.GenericTypographic).Width;

    // Draws the column and returns its height in design units.
    float DrawHome(Graphics g, Action<float, float, float, float, string> hit)
    {
        string V(string key) => Data.GetValueOrDefault(key, "—");
        string L(string en, string ar) => Loc.Arabic ? ar : en;
        // "Start" and "end" follow the language, as the phone page does.
        float At(float x, float w = 0) => Loc.Arabic ? 360 - x - w : x;
        int start = Loc.Arabic ? 1 : -1, end = -start;

        var look = Power.Look(Data, Data.ContainsKey("status") ? Data : null);
        bool ups = look.Ups, onBattery = look.OnBattery, fault = look.Fault, bypass = look.Bypass, low = look.Low;
        var main = fault ? Coral : !ups ? Dim : onBattery ? Cyan : bypass ? Purple : Mint;
        var grid = !ups ? Dim : onBattery ? Coral : Mint;
        var cells = Enumerable.Range(1, 32).Where(n => N("x_cell" + n) != null).Select(n => N("x_cell" + n)!.Value).ToList();
        float? diff = N("bdiff");
        bool uneven = diff >= 0.1f;
        float? volts = N("bvolt"), amps = N("bcur"), batt = N("batt");
        var soc = Data.ContainsKey("bsoc") ? V("bsoc").Replace(" ", "") : Data.ContainsKey("usoc") ? "≈ " + V("usoc").Replace(" ", "") : "—";
        var line = Data.ContainsKey("line") ? Loc.T(V("line")) : "";
        var stateText = Loc.T(look.Title);
        var eta = "";
        if (amps > 0.05f && N("x_capacity") - N("brem") > 0.05f)
        {
            var minutes = (int)Math.Round((N("x_capacity")!.Value - N("brem")!.Value) / amps!.Value * 60);
            eta = Loc.Arabic ? $"للامتلاء: {minutes / 60} س {minutes % 60} د" : $"Full in {minutes / 60} h {minutes % 60} min";
        }

        void Card(float x, float y, float w, float h, Color? edge = null, float d = 40) =>
            global::Ui.Box(g, new RectangleF(x, y, w, h), Theme.Card, edge ?? Theme.Stroke, d);

        // Header: name, then UPS, BMS and BT chips with their dots.
        float y = 0;
        Str(g, "Power Falcon • JK BMS", At(0), y + 12, 14, Theme.Ink, start, true);
        float px = 360;
        var pills = new[] {
            ("BT", Data.GetValueOrDefault("bsrc") == "pc" ? Cyan : Dim),
            ("BMS", cells.Count > 0 || Data.ContainsKey("bvolt") ? (fault || uneven ? Coral : Mint) : Dim),
            ("UPS", main) };
        foreach (var (name, dot) in pills)
        {
            float w = Measure(g, name, 10.5f, true) + 31;
            px -= w;
            Card(At(px, w), y + 1, w, 22, null, 22);
            Str(g, name, At(px, w) + 9, y + 12, 10.5f, Theme.Muted, -1, true);
            using var brush = new SolidBrush(dot);
            g.FillEllipse(brush, At(px, w) + w - 16, y + 8.5f, 7, 7);
            if (name == "BT") hit(At(px, w), y, w, 24, "bluetooth");
            px -= 5;
        }
        y += 34;

        // Status banner.
        var tint = Color.FromArgb((main.R * 16 + 7 * 84) / 100, (main.G * 16 + 9 * 84) / 100, (main.B * 16 + 13 * 84) / 100);
        global::Ui.Box(g, new RectangleF(0, y, 360, 36), tint, main, 36);
        var health = !ups ? "—" : fault ? L("Fault", "خطر") : onBattery ? L("Battery", "بطارية") : bypass ? "Bypass" : L("OK", "سليم");
        Str(g, stateText + (line == "" ? "" : " • " + line), At(14), y + 18, 12.5f, Theme.Ink, start, true);
        Str(g, health, At(346), y + 18, 12.5f, Theme.Ink, end, true);
        y += 46;

        // Hero card: the drawing, then charge and remaining capacity.
        const float k = 350f / 344f, art = 232 * k;
        Card(0, y, 360, art + 68);
        float top = y + 10;
        var state = g.Save();
        g.TranslateTransform(5, top);
        g.ScaleTransform(k, k);
        g.TranslateTransform(-8, -2);
        DrawScene(g, V, main, grid, cells, uneven, ups, onBattery, fault, low, soc, amps, volts, batt);
        g.Restore(state);
        void Part(float sx, float sy, float sw, float sh, string card) => hit(5 + (sx - 8) * k, top + (sy - 2) * k, sw * k, sh * k, card);
        Part(30, 26, 72, 86, "mains");
        Part(142, 14, 76, 100, "ups");
        Part(258, 22, 74, 92, "load");
        Part(168, 114, 68, 24, "cable");
        Part(114, 140, 132, 90, "cells");
        float row = top + art - 8;
        Str(g, soc, At(13), row + 16, 27, Theme.Ink, start, true);
        Str(g, L("Battery", "البطارية"), At(13), row + 42, 10.8f, Theme.Muted, start);
        Str(g, V("brem"), At(347), row + 10, 14, Theme.Ink, end, true);
        Str(g, L("Remaining", "المتبقي"), At(347), row + 28, 10.8f, Theme.Muted, end);
        if (eta != "") Str(g, eta, At(347), row + 43, 10.8f, Theme.Muted, end);
        hit(At(8, 110), row, 110, 52, "battery");
        hit(At(242, 110), row, 110, 52, "remaining");
        y += art + 68 + 10;

        // Battery card.
        Card(0, y, 360, 112);
        Str(g, L("Battery", "البطارية") + "  " + (cells.Count > 0 ? cells.Count + "S " : "") + "LiFePO4", At(13), y + 22, 14.5f, Theme.Ink, start, true);
        var mode = !ups ? "—" : onBattery ? "Battery" : bypass ? "Bypass" : "Online";
        float mw = Measure(g, mode, 10.5f, true) + 20;
        Card(At(347 - mw, mw), y + 11, mw, 22, null, 22);
        Str(g, mode, At(347 - mw, mw) + mw / 2, y + 22, 10.5f, Theme.Muted, 0, true);
        global::Ui.Box(g, new RectangleF(13, y + 40, 334, 8), Hex(0x090D14), Theme.Stroke, 8);
        float percent = Math.Clamp(look.Soc ?? 0, 0, 100);
        if (percent > 2)
        {
            float w = 334 * percent / 100;
            var fill = low ? Coral : onBattery ? Amber : Mint;
            global::Ui.Box(g, new RectangleF(At(13 + 0, w), y + 40, w, 8), fill, fill, 8);
        }
        var three = new[] { (L("Voltage", "الفولتية"), V("bvolt")), (L("Current", "التيار"), V("bcur")),
            (L("Power", "القدرة"), volts != null && amps != null ? (volts.Value * amps.Value).ToString("0") + " W" : "—") };
        for (int i = 0; i < 3; i++)
        {
            float x = At(13 + i * 113.7f, 106.6f);
            global::Ui.Box(g, new RectangleF(x, y + 57, 106.6f, 45), Hex(0x090D14), Theme.Stroke, 26);
            Str(g, three[i].Item2, x + 53, y + 72, 14.5f, Theme.Ink, 0, true);
            Str(g, three[i].Item1, x + 53, y + 90, 10.8f, Theme.Muted);
        }
        hit(0, y, 360, 112, "battery");
        y += 122;

        // Four tiles, two in a row.
        void Tile(int i, Color accent, string name, string note, bool bad, string card, Action<float, float>? value = null, string text = "")
        {
            float x = At(i % 2 * 184.5f, 175.5f), ty = y + i / 2 * 101;
            if (bad) accent = Coral;
            Card(x, ty, 175.5f, 92, bad ? Coral : null);
            float edge = Loc.Arabic ? x + 175.5f - 16 : x + 12;
            global::Ui.Box(g, new RectangleF(edge, ty + 11, 4, 70), accent, accent, 4);
            float tx = Loc.Arabic ? x + 175.5f - 25 : x + 25;
            Str(g, name, tx, ty + 19, name.Length > 24 ? 9.6f : 10.8f, Theme.Muted, start);
            if (value != null) value(tx, ty + 40); else Str(g, text, tx, ty + 40, 16.5f, Theme.Ink, start, true);
            if (note != "") Str(g, note, tx, ty + 60, 10, Dim, start);
            hit(x, ty, 175.5f, 92, card);
        }
        float? hz = N("freq");
        Tile(0, Mint, L("Frequency", "التردد"), line, ups && onBattery, "mains", null, V("freq"));
        if (ups && hz != null && Hz.Count > 1)
        {
            float x = At(0, 175.5f) + (Loc.Arabic ? 12 : 25);
            using var pen = new Pen(Mint, 1.6f);
            g.DrawLines(pen, Hz.Select((f, i) => new PointF(x + i * 138f / (Hz.Count - 1),
                y + 77 - Math.Clamp(f - 50, -2, 2) * 3)).ToArray());
        }
        Tile(1, Cyan, L("Cell balance", "توازن الخلايا"),
            cells.Count > 0 ? cells.Min().ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " – " +
                cells.Max().ToString("0.000", System.Globalization.CultureInfo.InvariantCulture) + " V" : "",
            uneven, "cells", null, V("bdiff"));
        Tile(2, Purple, L("BMS / UPS voltage gap", "فرق الفولتية BMS / UPS"), "UPS " + V("batt"), false, "cable", null,
            volts != null && batt != null ? "Δ " + Math.Abs(volts.Value - batt.Value).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + " V" : "—");
        Color Heat(float? t, float warm, float hot, float cold) => t == null ? Theme.Ink : t >= hot ? Coral : t >= warm ? Amber : t < cold ? Cyan : Mint;
        var hc = Heat(N("btemp"), 40, 45, 5);
        var hm = Heat(N("x_mos"), 60, 70, 0);
        var heat = hc == Coral || hm == Coral ? Coral : hc == Amber || hm == Amber ? Amber : hc == Cyan || hm == Cyan ? Cyan
            : N("btemp") == null && N("x_mos") == null ? Dim : Mint;
        Tile(3, heat, L("Temperature (cells / MOS)", "الحرارة (خلايا / MOS)"), "", N("x_mos") >= N("s_mot"), "temp", (tx, ty) =>
        {
            var parts = new[] { (V("btemp"), hc), (" / ", Theme.Ink), (V("x_mos"), hm) };
            float total = parts.Sum(p => Measure(g, p.Item1, 15, true) + 2);
            float x = Loc.Arabic ? tx - total : tx;
            foreach (var (text, color) in parts)
            {
                Str(g, text, x, ty, 15, color, -1, true);
                x += Measure(g, text, 15, true) + 2;
            }
        });
        y += 193;

        // Warnings, by the same limits as the phone's Details page.
        int count = 0;
        if (Data.ContainsKey("x_alarms") && V("x_alarms") != "None") count++;
        if (diff > 0.03f) count++;
        if (N("s_cut") < 0) count++;
        if (N("s_cot") > 60) count++;
        if (N("s_chg") > N("s_capset")) count++;
        if (count > 0)
        {
            y += 10;
            var back = Color.FromArgb(42, 33, 16);
            global::Ui.Box(g, new RectangleF(0, y, 360, 44), back, Theme.Stroke, 40);
            Str(g, Loc.Arabic ? "تحتاج مراجعة: " + count : "Needs review: " + count, 180, y + 22, 14, Color.FromArgb(255, 197, 107));
            hit(0, y, 360, 44, "notes");
            y += 44;
        }
        return y;
    }

    // The isometric drawing of home.html, with the same coordinates.
    static void DrawScene(Graphics g, Func<string, string> V, Color main, Color grid, List<float> cells, bool uneven,
        bool ups, bool onBattery, bool fault, bool low, string soc, float? amps, float? volts, float? batt)
    {
        PointF[] Points(string list) => list.Split(' ').Select(p => p.Split(',')).Select(p => new PointF(
            float.Parse(p[0], System.Globalization.CultureInfo.InvariantCulture),
            float.Parse(p[1], System.Globalization.CultureInfo.InvariantCulture))).ToArray();
        void Poly(string list, Color fill, Color? edge = null, float width = 0.8f)
        {
            var points = Points(list);
            using var brush = new SolidBrush(fill);
            g.FillPolygon(brush, points);
            if (edge is not Color c) return;
            using var pen = new Pen(c, width) { LineJoin = LineJoin.Round };
            g.DrawPolygon(pen, points);
        }
        void Line(float x1, float y1, float x2, float y2, Color c, float width, bool round = true)
        {
            using var pen = new Pen(c, width);
            if (round) pen.StartCap = pen.EndCap = LineCap.Round;
            g.DrawLine(pen, x1, y1, x2, y2);
        }
        // Still dashes: the app redraws only when a reading changes.
        void Flow(float x1, float y1, float x2, float y2, bool on, Color c)
        {
            using var pen = new Pen(on ? c : Color.FromArgb(46, c), 2.3f) { DashCap = DashCap.Round };
            pen.StartCap = pen.EndCap = LineCap.Round;
            pen.DashPattern = new[] { 4 / 2.3f, 8 / 2.3f };
            g.DrawLine(pen, x1, y1, x2, y2);
        }
        // SVG text: x is the anchor, y the baseline; long values are squeezed into "fit".
        void Svg(string t, float x, float y, float size, Color c, float fit = 0)
        {
            using var path = new GraphicsPath();
            using var family = new FontFamily("Segoe UI");
            path.AddString(t, family, (int)FontStyle.Bold, size, PointF.Empty, StringFormat.GenericTypographic);
            var box = path.GetBounds();
            float squeeze = fit > 0 && box.Width > fit ? fit / box.Width : 1;
            float baseline = size * family.GetCellAscent(FontStyle.Bold) / family.GetEmHeight(FontStyle.Bold);
            using var move = new Matrix();
            move.Translate(x, y - baseline);
            move.Scale(squeeze, 1);
            move.Translate(-(box.X + box.Width / 2), 0);
            path.Transform(move);
            using var brush = new SolidBrush(c);
            g.FillPath(brush, path);
        }
        // translate(x,y) matrix(0.8944, slope, 0, 1): text lying on a slanted face.
        void Face(float x, float y, float slope, Action draw)
        {
            var saved = g.Save();
            g.TranslateTransform(x, y);
            using (var skew = new Matrix(0.8944f, slope, 0, 1, 0, 0)) g.MultiplyTransform(skew);
            draw();
            g.Restore(saved);
        }
        // Each part is enlarged around its own centre.
        void Unit(float cx, float cy, float fromY, Action draw)
        {
            var saved = g.Save();
            g.TranslateTransform(cx, cy);
            g.ScaleTransform(1.22f, 1.22f);
            g.TranslateTransform(-cx, -fromY);
            draw();
            g.Restore(saved);
        }
        var ink = Theme.Ink;
        var shadow = (int a) => Color.FromArgb(a, Hex(0x05080D));

        // Diamond base.
        var ground = g.Save();
        g.TranslateTransform(0, -28.5f);
        g.ScaleTransform(1, 1.25f);
        Poly("180,198 348,114 348,121 180,205", Hex(0x090D14));
        Poly("180,198 12,114 12,121 180,205", Hex(0x06090E));
        Poly("180,28 348,114 180,198 12,114", Hex(0x0C121C), Hex(0x1C2533), 1);
        foreach (var (x1, y1, x2, y2) in new[] { (96f, 71f, 264f, 156f), (264f, 71f, 96f, 156f), (138f, 49f, 306f, 135f), (54f, 92f, 222f, 177f), (222f, 49f, 54f, 135f) })
            Line(x1, y1, x2, y2, Hex(0x152030), 0.8f, false);
        g.Restore(ground);

        Flow(98, 76, 147, 70, ups && !onBattery, grid);
        Flow(213, 70, 262, 76, ups && (float.TryParse(V("load").Split(' ')[0], out var load) && load > 0), main);

        // DC cable between the battery and the UPS.
        Line(180, 102, 180, 144, Hex(0x1F2A3C), 7.2f);
        Flow(180, 144, 180, 102, Math.Abs(amps ?? 0) > 0.05f, amps > 0 ? Mint : Cyan);
        global::Ui.Box(g, new RectangleF(188, 114, 44, 13.5f), Hex(0x090D14), Purple, 8);
        Svg(volts != null && batt != null ? "Δ" + Math.Abs(volts.Value - batt.Value).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "V" : "—",
            210, 123.2f, 7.2f, Hex(0xDFD9FF), 40);

        // Mains box.
        Unit(66, 68, 68, () =>
        {
            Poly("66,94 96,79 66,64 36,79", shadow(166));
            Poly("66,34 94,48 66,62 38,48", Hex(0x233045), Hex(0x334561));
            Poly("38,48 66,62 66,89 38,75", Hex(0x151F2E), Hex(0x243147));
            Poly("66,62 94,48 94,75 66,89", Hex(0x0E141F), Hex(0x1F2B3D));
            Poly("42,54 62,64 62,82 42,72", Hex(0x070A10), grid, 0.7f);
            Face(52, 68, 0.4472f, () =>
            {
                Svg(!ups ? "—" : onBattery ? (Loc.Arabic ? "مقطوع" : "Lost") : V("in"), 0, -2.2f, 6.6f, ink, 19);
                Svg(!ups || onBattery ? "—" : V("freq"), 0, 5.5f, 5.6f, grid, 19);
            });
            using var pen = new Pen(grid, 1.3f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            g.DrawBeziers(pen, new PointF[] { new(70, 72), new(72.7f, 68.7f), new(75, 68.7f), new(77, 72), new(79, 75.3f), new(81, 75.3f), new(83, 72),
                new(85, 68.7f), new(87, 67.5f), new(89, 67) });
            Line(70, 62, 90, 52, grid, 1.8f);
        });

        // Tower UPS.
        Unit(180, 68, 68, () =>
        {
            Poly("180,104 215,86 180,68 145,86", shadow(178));
            Poly("180,22 209,36 180,50 151,36", Hex(0x263348), Hex(0x3A4C6A), 0.9f);
            Poly("151,36 180,50 180,98 151,84", Hex(0x151E2C), Hex(0x243248));
            Poly("180,50 209,36 209,84 180,98", Hex(0x0E141F), Hex(0x1E293B));
            Poly("155,43 176,53.5 176,90 155,79.5", Hex(0x070A10), Hex(0x26344A), 0.7f);
            Poly("157.5,48.5 173.5,56.5 173.5,70.5 157.5,62.5", Hex(0x0B1F1A), main);
            Face(165.5f, 59.5f, 0.4472f, () => Svg(V("out"), 0, 2.4f, 6.8f, main, 15));
            using (var pen = new Pen(main, 1.5f)) g.DrawEllipse(pen, 161.9f, 73.9f, 7.2f, 7.2f);
            Line(186, 56, 203, 47.5f, Hex(0x202C3F), 1.2f);
            Line(186, 63, 203, 54.5f, Hex(0x202C3F), 1.2f);
            var temp = float.TryParse(V("temp").Split(' ')[0], System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var t)
                ? t >= 50 ? Coral : t >= 40 ? Amber : t < 0 ? Cyan : Mint : Theme.Muted;
            Face(194.5f, 75.5f, -0.4472f, () => Svg(V("temp"), 0, 2.2f, 6.8f, temp));
        });

        // Load: the PC monitor.
        Unit(294, 68, 68, () =>
        {
            Poly("294,94 324,79 294,64 264,79", shadow(166));
            Poly("294,60 320,73 294,86 268,73", Hex(0x212D40), Hex(0x31415A));
            Poly("268,73 294,86 294,93 268,80", Hex(0x141D2B));
            Poly("294,86 320,73 320,80 294,93", Hex(0x0D131D));
            Poly("274,42 314,24 314,56 274,74", Hex(0x1A2434), Hex(0x334561), 0.9f);
            Poly("277,45 311,29.5 311,53.5 277,69", Hex(0x081A28), Cyan, 0.7f);
            Face(294, 49.2f, -0.4472f, () =>
            {
                Svg(V("load"), 0, -1.8f, 8.2f, ink);
                Svg("LOAD", 0, 6.2f, 5.6f, Cyan);
            });
        });

        // 24 V battery pack.
        Unit(180, 185, 155, () =>
        {
            Poly("180,192 246,159 180,126 114,159", shadow(184));
            Poly("180,118 234,145 180,172 126,145", Hex(0x233045), Hex(0x384A68), 0.9f);
            Poly("126,145 180,172 180,192 126,165", Hex(0x141D2B), Hex(0x243147));
            Poly("180,172 234,145 234,165 180,192", Hex(0x0D131D), Hex(0x202C3F));
            Poly("131,149.5 175,171.5 175,186.5 131,164.5", Hex(0x060A10), Hex(0x223045), 0.7f);
            float high = cells.Count > 0 ? cells.Max() : 0;
            for (int i = 0; i < 8; i++)
            {
                var color = i >= cells.Count ? Dim : uneven && cells[i] == high ? Coral : low ? Amber : Mint;
                float x = 133.5f + i * 5.2f, cy = 153.2f + i * 2.6f;
                using var brush = new SolidBrush(color);
                g.FillPolygon(brush, new PointF[] { new(x, cy), new(x + 3.8f, cy + 1.9f), new(x + 3.8f, cy + 10.9f), new(x, cy + 9) });
            }
            Poly("184,171.5 230,148.5 230,164.5 184,187.5", Hex(0x060A10), Mint, 0.7f);
            Face(207, 168, -0.4472f, () =>
            {
                Svg(soc, -12, 2.6f, 8.4f, ink, 23);
                Svg(V("bvolt"), 12, 2.3f, 6.4f, Mint, 22);
            });
            using var dot = new SolidBrush(fault ? Coral : cells.Count > 0 ? Mint : Dim);
            g.FillEllipse(dot, 223.5f, 140.5f, 5, 5);
        });
    }
}
