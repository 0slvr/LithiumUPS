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
    public static Color Muted => Pick(0xB7C0D4, 0x5D5D5D);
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
        else if (c is FlowLayoutPanel && (c.Parent is Page || c.Parent is Row || c.Parent?.Parent is Row)) c.BackColor = Card;
        else if (c is Form or Panel or TabPage) c.BackColor = Window;
        c.ControlAdded += (_, e) => Apply(e.Control!);
        foreach (Control child in c.Controls) Apply(child);
    }
}

// The phone's alert settings, with the same defaults.
static class Prefs
{
    const string Root = @"HKEY_CURRENT_USER\Software\LithiumUPS";
    static int Read(string name, int fallback) => Microsoft.Win32.Registry.GetValue(Root, name, null) is int v ? v : fallback;
    static void Write(string name, int value) => Microsoft.Win32.Registry.SetValue(Root, name, value);

    static int soc = Read("SocLimit", 20), diff = Read("DiffLimit", 100), alerts = Read("Alerts", 1);
    public static int SocLimit { get => soc; set { soc = value; Write("SocLimit", value); } }
    public static int DiffLimit { get => diff; set { diff = value; Write("DiffLimit", value); } } // millivolts
    // Current drawn in the last outage, stored in milliamps.
    static int draw = Read("OutageDraw", 0);
    public static float LastDraw
    {
        get => draw / 1000f;
        set { int next = (int)(value * 1000); if (Math.Abs(next - draw) < 100) return; draw = next; Write("OutageDraw", next); }
    }
    public static bool Alerts { get => alerts == 1; set { alerts = value ? 1 : 0; Write("Alerts", alerts); } }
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
        return new(ups != null, charging, status.Contains("LOW BATTERY") || Num("bsoc") <= Prefs.SocLimit, fault,
            !onBattery && flags.Length > 2 && flags[2] == '1', onBattery, Num("bsoc") ?? Num("usoc"));
    }

    static readonly Color Red = Color.FromArgb(251, 113, 133), Green = Color.FromArgb(92, 242, 184), Amber = Color.FromArgb(245, 158, 11), Purple = Color.FromArgb(157, 140, 255);
    public Color Fill(Color ink) => Fault ? Red : Bypass ? Purple : Charging ? Green : Low ? Red : OnBattery ? Amber : ink;
    public char Mark => Fault ? '!' : Charging ? 'c' : !Ups ? '?' : ' ';
    public string Title => Fault ? "Fault" : Charging ? (Bypass ? "Charging (ECO / bypass)" : "Charging (mains on)")
        : !Ups ? "UPS not connected" : Low ? "On battery, low" : "On battery";
}

// The home page: the phone's layout, scaled to the window. A wide window puts the cards beside the drawing.
class Board : Canvas
{
    public Dictionary<string, string> Data = new();
    public readonly List<(float V, float Load)> History = new();

    public event Action? BluetoothClicked;
    public event Action? ReviewClicked;
    DateTime? outAt; bool? wasBattery; // outage time only when the change was seen
    DateTime upsSeen;
    // Called by the monitoring loop, so it works with the window hidden. null: no UPS.
    public void TrackOutage(bool? onBattery)
    {
        // A short read failure keeps the state; after a minute without the UPS it is unknown.
        if (onBattery == null && DateTime.UtcNow - upsSeen < TimeSpan.FromMinutes(1)) return;
        if (onBattery != null) upsSeen = DateTime.UtcNow;
        if (onBattery == true && wasBattery == false) outAt = DateTime.UtcNow;
        if (onBattery != true) outAt = null;
        wasBattery = onBattery;
    }
    public readonly List<float> Hz = new(); // the small frequency line, as on the phone

    // Tapping a part, a number or a card zooms the drawing on it and lists its readings, as on the phone.
    string? focus; // the card that is open
    string Camera => focus is "battery" or "remaining" or "temp" ? "cells" : focus ?? "";

    void Open(string card)
    {
        if (card == "bluetooth") { BluetoothClicked?.Invoke(); return; }
        if (card == "notes") { ReviewClicked?.Invoke(); return; }
        Zoom(card);
    }

    void Zoom(string? card)
    {
        focus = card;
        ToTop();
        Invalidate();
    }

    protected override bool IsInputKey(Keys key) => (key == Keys.Escape && focus != null) || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode == Keys.Escape) Zoom(null);
    }

    (string Title, (string Name, string Value)[] Rows) Readings()
    {
        string L(string en, string ar) => Loc.Arabic ? ar : en;
        (string, string, string) R(string key, string en, string ar) => (key, en, ar);
        var (title, items) = focus switch
        {
            "mains" => (L("Mains", "الوطنية"), new[] { R("in", "Voltage", "الفولتية"), R("freq", "Frequency", "التردد"), R("line", "Source", "المصدر"), R("linestat", "Last minute", "آخر دقيقة"), R("status", "State", "الحالة") }),
            "ups" => ("UPS", new[] { R("status", "State", "الحالة"), R("mode", "Operating mode", "وضع التشغيل"), R("in", "Input", "الداخل"), R("out", "Output", "الخارج"), R("freq", "Frequency", "التردد"), R("load", "Load", "الحمل"), R("temp", "Temperature", "الحرارة"), R("batt", "UPS battery", "بطارية UPS") }),
            "load" => (L("Load", "الحمل"), new[] { R("load", "Load", "الحمل"), R("out", "Output voltage", "فولتية الخرج"), R("freq", "Frequency", "التردد"), R("status", "State", "الحالة") }),
            "temp" => (L("Temperatures", "الحرارة"), new[] { R("btemp", "Battery", "البطارية"), R("x_t1", "Sensor 1", "حساس 1"), R("x_t2", "Sensor 2", "حساس 2"), R("x_mos", "MOSFET", "MOSFET"), R("temp", "UPS", "UPS") }),
            "cable" => (L("DC cable (BMS ↔ UPS)", "كيبل DC (BMS ↔ UPS)"), new[] { R("bvolt", "BMS voltage", "فولتية BMS"), R("batt", "UPS voltage", "فولتية UPS"), R("bcur", "Current", "التيار") }),
            _ => (L("Battery", "البطارية"), new[] { R("bsoc", "Charge", "الشحن"), R("bvolt", "Voltage", "الفولتية"), R("bcur", "Current", "التيار"), R("brem", "Remaining", "المتبقي"), R("x_capacity", "Capacity", "السعة"), R("bdiff", "Cell difference", "فرق الخلايا"), R("x_avg", "Average cell", "معدل الخلية"), R("x_health", "Health", "الصحة"), R("x_cycles", "Cycles", "الدورات"), R("x_cycled", "Total cycled", "مجموع السعة المدورة"), R("x_chgstate", "Charge stage", "مرحلة الشحن"), R("x_charge", "Charge MOS", "مفتاح الشحن"), R("x_discharge", "Discharge MOS", "مفتاح التفريغ"), R("x_balaction", "Balancing", "الموازنة") })
        };
        return (title, items.Where(r => Data.ContainsKey(r.Item1)).Select(r => (L(r.Item2, r.Item3), Loc.T(Data[r.Item1]))).ToArray());
    }

    float? N(string k) => float.TryParse(Data.GetValueOrDefault(k, "").Replace("≈", "").Trim().Split(' ')[0],
        System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n) ? n : null;

    // Everything is drawn in 360 unit wide columns, then scaled to the window.
    protected override float Render(Graphics g, float scrolled)
    {
        float s = Dpi, cw = ClientSize.Width, ch = ClientSize.Height;
        float wide = Math.Min(Math.Min((cw - 40 * s) / 732f, (ch - 16 * s) / 410f), 2.4f * s);
        bool two = cw > ch * 1.15f && wide >= s;
        float k = two ? wide : Math.Max(0.5f, Math.Min(cw - 32 * s, 540 * s) / 360f);
        float width = two ? 732 : 360;
        float top = two ? Math.Max(8 * s, (ch - 403 * k) / 2) : 8 * s;
        float height = 0;
        float left = (cw - width * k) / 2 + (two && Loc.Arabic ? 372 * k : 0);
        Place(g, left, top - scrolled, k, () => height = DrawHome(g, two));
        return top + height * k + 12 * s;
    }

    // Draws the page and returns its height in design units.
    float DrawHome(Graphics g, bool two)
    {
        string V(string key) => Data.GetValueOrDefault(key, "—");
        string L(string en, string ar) => Loc.Arabic ? ar : en;
        // "Start" and "end" follow the language, as the phone page does.
        float At(float x, float w = 0) => Loc.Arabic ? 360 - x - w : x;
        int start = Loc.Arabic ? 1 : -1, end = -start;

        var look = Power.Look(Data, Data.ContainsKey("status") ? Data : null);
        bool ups = look.Ups, onBattery = look.OnBattery, fault = look.Fault, bypass = look.Bypass, low = look.Low;
        var main = fault ? Coral : !ups ? Dim : onBattery ? (low ? Amber : Cyan) : Mint;
        var duration = outAt is DateTime since ? (int)(DateTime.UtcNow - since).TotalMinutes + L(" min", " دقيقة") : "";
        var grid = !ups ? Dim : onBattery ? Coral : Mint;
        var cells = Enumerable.Range(1, 32).Where(n => N("x_cell" + n) != null).Select(n => N("x_cell" + n)!.Value).ToList();
        float? diff = N("bdiff");
        bool uneven = diff >= Prefs.DiffLimit / 1000f;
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


        // Header: name, then UPS, BMS and BT chips with their dots.
        float y = 0;
        Str(g, Data.GetValueOrDefault("u_model", "UPS") + (Data.ContainsKey("bvolt") ? " • " + Data.GetValueOrDefault("i_model", "BMS") : ""), At(0), y + 12, 14, Theme.Ink, start, true);
        float px = 360;
        var pills = new[] {
            ("BT", Data.GetValueOrDefault("bsrc") == "pc" ? Cyan : Dim),
            ("BMS", cells.Count > 0 || Data.ContainsKey("bvolt") ? (fault || uneven ? Coral : Mint) : Dim),
            ("UPS", main) };
        foreach (var (name, dot) in pills)
        {
            float w = Measure(g, name, 10.5f, true) + 31;
            px -= w;
            Card(g, At(px, w), y + 1, w, 22, null, null, 22);
            Str(g, name, At(px, w) + 9, y + 12, 10.5f, Theme.Muted, -1, true);
            using var brush = new SolidBrush(dot);
            g.FillEllipse(brush, At(px, w) + w - 16, y + 8.5f, 7, 7);
            if (name == "BT") Hit(At(px, w), y, w, 24, () => Open("bluetooth"));
            px -= 5;
        }
        y += 34;

        // Status banner.
        var tint = Color.FromArgb((main.R * 16 + 7 * 84) / 100, (main.G * 16 + 9 * 84) / 100, (main.B * 16 + 13 * 84) / 100);
        global::Ui.Box(g, new RectangleF(0, y, 360, 36), tint, main, 36);
        var alarms = Data.GetValueOrDefault("x_alarms", "");
        var title = fault ? L("Fault", "خطأ") + (alarms is "" or "None" or "0" ? "" : " • " + Loc.T(alarms)) : !ups ? (amps < -0.3f ? L("On battery, UPS not connected", "على البطارية، اليوبي اس غير متصل") : stateText)
            : onBattery ? (low ? L("Power is out, battery low", "الكهرباء طافية والبطارية واطية") : L("Power is out, on battery", "الكهرباء طافية، على البطارية"))
            : L("Mains on", "الكهرباء موجودة");
        Str(g, title, At(14), y + 18, 12.5f, Theme.Ink, start, true);
        if (onBattery) Str(g, duration, At(346), y + 18, 12.5f, Theme.Ink, end, true);
        y += 46;

        // Hero card: the drawing, then charge and remaining capacity.
        const float k = 350f / 344f, art = 232 * k;
        var (heading, readings) = focus == null ? ("", Array.Empty<(string, string)>()) : Readings();
        float panel = focus == null ? 0 : 42 + Math.Max(1, readings.Length) * 20;
        Card(g, 0, y, 360, art + 68 + panel);
        float top = y + 10;
        var state = g.Save();
        g.IntersectClip(new RectangleF(2, y + 2, 356, art + 6));
        g.TranslateTransform(5, top);
        g.ScaleTransform(k, k);
        g.TranslateTransform(-8, -2);
        if (focus != null)
        {
            var (fx, fy, z) = Camera switch { "mains" => (66f, 68f, 1.55f), "ups" => (180f, 62f, 1.45f), "load" => (294f, 66f, 1.55f), "cable" => (180f, 124f, 1.9f), _ => (180f, 185f, 1.5f) };
            g.TranslateTransform(180 - fx * z, 118 - fy * z);
            g.ScaleTransform(z, z);
        }
        DrawScene(g, V, main, grid, cells, uneven, ups, onBattery, fault, low, soc, amps, volts, batt);
        g.Restore(state);
        void Part(float sx, float sy, float sw, float sh, string card) { if (focus == null) Hit(5 + (sx - 8) * k, top + (sy - 2) * k, sw * k, sh * k, () => Open(card)); }
        Part(30, 26, 72, 86, "mains");
        Part(142, 14, 76, 100, "ups");
        Part(258, 22, 74, 92, "load");
        Part(168, 114, 68, 24, "cable");
        Part(114, 140, 132, 90, "cells");
        if (focus != null)
        {
            Hit(0, y, 360, art, () => Zoom(null));
            global::Ui.Box(g, new RectangleF(At(10, 66), y + 10, 66, 26), Theme.Card, Theme.Stroke, 24);
            Str(g, L("Back", "رجوع"), At(10, 66) + 33, y + 23, 11.5f, Theme.Ink, 0, true);
            Hit(At(10, 66), y + 10, 66, 26, () => Zoom(null));
            float py = top + art - 6;
            global::Ui.Box(g, new RectangleF(9, py, 342, panel - 8), Hex(0x090D14), Theme.Stroke, 24);
            Str(g, heading, At(22), py + 15, 13, Theme.Accent, start, true);
            if (readings.Length == 0) Str(g, "—", At(22), py + 36, 11.5f, Theme.Muted, start);
            for (int i = 0; i < readings.Length; i++)
            {
                Str(g, readings[i].Item1, At(22), py + 36 + i * 20, 11.5f, Theme.Muted, start);
                Str(g, readings[i].Item2, At(338), py + 36 + i * 20, 11.5f, Theme.Ink, end, true);
            }
        }
        float row = top + art - 8 + panel;
        Str(g, soc, At(13), row + 16, 27, Theme.Ink, start, true);
        Str(g, L("Battery", "البطارية"), At(13), row + 42, 10.8f, Theme.Muted, start);
        int? left = (onBattery || !ups) && N("brem") is float ah && amps < -0.3f ? (int)Math.Round(ah / -amps!.Value * 60) : null;
        int? shown = left ?? (onBattery && N("u_mins") is float est ? (int)Math.Round(est) : null);
        var big = shown is int m ? "~" + (m >= 60 ? m / 60 + L(" h ", " س ") : "") + m % 60 + L(" m", " د") : V("brem");
        Str(g, big, At(347), row + 16, 27, Theme.Ink, end, true);
        Str(g, shown == null ? L("Remaining", "المتبقي") : left != null ? L("Time left", "الوقت المتبقي") : L("Time left (UPS estimate)", "الوقت المتبقي (تقدير UPS)"), At(347), row + 42, 10.8f, Theme.Muted, end);
        if (eta != "") Str(g, eta, 180, row + 42, 10.8f, Theme.Muted); // between the two labels, clear of the open panel
        Hit(At(8, 110), row, 110, 52, () => Open("battery"));
        Hit(At(242, 110), row, 110, 52, () => Open("remaining"));
        y += art + 68 + 10 + panel;

        // Wide window: the rest goes in a second column, level with the status banner.
        float leftBottom = y - 10, moved = 0;
        if (two)
        {
            moved = 34 - y;
            Shift(g, Loc.Arabic ? -372 : 372, moved);
        }

        // Battery card.
        Card(g, 0, y, 360, 112);
        Str(g, L("Battery", "البطارية") + "  " + (cells.Count > 0 ? cells.Count + "S" : ""), At(13), y + 22, 14.5f, Theme.Ink, start, true);
        global::Ui.Box(g, new RectangleF(13, y + 40, 334, 8), Hex(0x090D14), Theme.Stroke, 8);
        float percent = Math.Clamp(look.Soc ?? 0, 0, 100);
        if (percent > 2)
        {
            float w = 334 * percent / 100;
            var fill = low ? Amber : Mint;
            global::Ui.Box(g, new RectangleF(At(13 + 0, w), y + 40, w, 8), fill, fill, 8);
        }
        var two2 = new[] {
            (amps < -0.05f ? L("Discharging", "تفريغ") : amps > 0.05f ? L("Charging", "شحن") : L("Current", "التيار"), V("bcur").TrimStart('-')),
            (L("Power", "القدرة"), volts != null && amps != null ? Math.Abs(volts.Value * amps.Value).ToString("0") + " W" : "—") };
        for (int i = 0; i < (amps != null ? 2 : 0); i++)
        {
            float x = At(13 + i * 170.5f, 163.5f);
            global::Ui.Box(g, new RectangleF(x, y + 57, 163.5f, 45), Hex(0x090D14), Theme.Stroke, 26);
            Str(g, two2[i].Item2, x + 81.75f, y + 73, 20, Theme.Ink, 0, true);
            Str(g, two2[i].Item1, x + 81.75f, y + 92, 10.8f, Theme.Muted);
        }
        Hit(0, y, 360, 112, () => Open("battery"));
        y += 122;

        // Four tiles, two in a row.
        int used = 0;
        void Tile(Color accent, string name, string note, bool bad, string card, Action<float, float>? value = null, string text = "")
        {
            int i = used++;
            float x = At(i % 2 * 184.5f, 175.5f), ty = y + i / 2 * 101;
            if (bad) accent = Coral;
            Card(g, x, ty, 175.5f, 92, null, bad ? Coral : null);
            float edge = Loc.Arabic ? x + 175.5f - 16 : x + 12;
            global::Ui.Box(g, new RectangleF(edge, ty + 11, 4, 70), accent, accent, 4);
            float tx = Loc.Arabic ? x + 175.5f - 25 : x + 25;
            Str(g, name, tx, ty + 19, name.Length > 24 ? 9.6f : 10.8f, Theme.Muted, start);
            if (value != null) value(tx, ty + 40); else Str(g, text, tx, ty + 40, 16.5f, Theme.Ink, start, true);
            if (note != "") Str(g, note, tx, ty + 60, 11, Theme.Muted, start);
            Hit(x, ty, 175.5f, 92, () => Open(card));
        }
        float? hz = N("freq");
        if (ups) Tile(Mint, onBattery ? L("Grid outage", "انقطاع الكهرباء") : L("Frequency", "التردد"), onBattery ? "" : line, ups && onBattery, "mains",
            null, onBattery ? (duration != "" ? duration : L("Off", "طافية")) : V("freq"));
        if (ups && !onBattery && hz != null && Hz.Count > 1)
        {
            float x = At(0, 175.5f) + (Loc.Arabic ? 12 : 25);
            using var pen = new Pen(Mint, 1.6f);
            g.DrawLines(pen, Hz.Select((f, i) => new PointF(x + i * 138f / (Hz.Count - 1),
                y + 77 - Math.Clamp(f - (f > 55 ? 60 : 50), -2, 2) * 3)).ToArray());
        }
        if (diff != null) Tile(Cyan, L("Cell balance", "توازن الخلايا"), diff == null ? "" : V("bdiff") + L(" difference", " فرق"),
            uneven, "cells", null, diff == null ? "—" : uneven ? L("Check balance", "افحص التوازن") : L("Excellent", "ممتاز"));
        // Mains on: how long the battery would last, at the draw of the last outage.
        int? back = ups && !onBattery && Prefs.LastDraw > 0 && N("brem") is float stored ? (int)Math.Round(stored / Prefs.LastDraw * 60) : null;
        if (back is int b) Tile(Purple, L("If power cuts now", "لو انطفت الكهرباء هسه"), "", false, "remaining", null,
            "~" + (b >= 60 ? b / 60 + L(" h ", " س ") : "") + b % 60 + L(" m", " د"));
        else if (ups && !onBattery) Tile(Purple, L("Mains voltage", "فولتية الوطنية"), "", false, "mains", null, V("in"));
        else if (N("brem") != null) Tile(Purple, L("Capacity left", "السعة المتبقية"), "", false, "remaining", null, V("brem"));
        Color Heat(float? t, float warm, float hot, float cold) => t == null ? Theme.Ink : t >= hot ? Coral : t >= warm ? Amber : t < cold ? Cyan : Mint;
        var hc = Heat(N("btemp"), 40, 45, 5);
        var hm = Heat(N("x_mos"), 60, 70, 0);
        var heat = hc == Coral || hm == Coral ? Coral : hc == Amber || hm == Amber ? Amber : hc == Cyan || hm == Cyan ? Cyan
            : N("btemp") == null && N("x_mos") == null ? Dim : Mint;
        var word = heat == Dim ? "—" : heat == Coral ? L("Hot", "حارة") : heat == Amber ? L("Warm", "دافية") : heat == Cyan ? L("Cold", "باردة") : L("Normal", "طبيعية");
        if (heat != Dim) Tile(heat, L("Temperature", "الحرارة"), L("Cells ", "الخلايا ") + V("btemp") + " • MOS " + V("x_mos"), N("x_mos") >= N("s_mot"), "temp", null, word);
        y += used > 0 ? (used + 1) / 2 * 101 - 9 : 0;

        // Warnings: the same list as the Details page.
        int count = DetailsBoard.Issues(Data).Count;
        if (count > 0)
        {
            y += 10;
            var warnFill = Color.FromArgb(42, 33, 16);
            global::Ui.Box(g, new RectangleF(0, y, 360, 44), warnFill, Theme.Stroke, 40);
            Str(g, Loc.Arabic ? "تحتاج مراجعة: " + count : "Needs review: " + count, 180, y + 22, 14, Color.FromArgb(255, 197, 107));
            Hit(0, y, 360, 44, () => Open("notes"));
            y += 44;
        }
        return two ? Math.Max(leftBottom, y + moved) : y;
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
        if (volts != null && batt != null && Math.Abs(volts.Value - batt.Value) >= 0.5f)
        {
            global::Ui.Box(g, new RectangleF(188, 114, 44, 13.5f), Hex(0x090D14), Purple, 8);
            Svg("Δ" + Math.Abs(volts.Value - batt.Value).ToString("0.00", System.Globalization.CultureInfo.InvariantCulture) + "V", 210, 123.2f, 7.2f, Hex(0xDFD9FF), 40);
        }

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
                Svg(onBattery && V("load").Split(' ')[0] == "0" && Math.Abs((volts ?? 0) * (amps ?? 0)) > 30 ? "<1 %" : V("load"), 0, -1.8f, 8.2f, ink);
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
            int n = cells.Count > 0 ? cells.Count : 8;
            float step = 41.6f / n, bar = step * 0.73f;
            for (int i = 0; i < n; i++)
            {
                var color = i >= cells.Count ? Dim : uneven && cells[i] == high ? Coral : low ? Amber : Mint;
                float x = 133.5f + i * step, cy = 153.2f + i * step / 2;
                using var brush = new SolidBrush(color);
                g.FillPolygon(brush, new PointF[] { new(x, cy), new(x + bar, cy + bar / 2), new(x + bar, cy + bar / 2 + 9), new(x, cy + 9) });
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
