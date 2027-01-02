using System.Drawing.Drawing2D;
using System.Globalization;

// The phone's Details page (DetailsView.kt): problems first, then UPS, Battery and BMS tabs.
// A wide window puts the cards in two columns. Missing readings are not listed. Read only.
class DetailsBoard : Canvas
{
    public record Issue(bool Bad, string Text, string Tab, string Key);
    record Group(string En, string Ar, (string Key, string Name)[] Items);

    static readonly string[] Queries = { "QPI", "QMOD", "F", "QRI", "QMD", "QBV", "QFLAG", "QVFW", "QGS", "QWS", "QFS", "QID", "QHE", "QFRE", "QBYV", "QBYF" };

    // The phone's UPS tab, in its order. "status", "in", "out" and "load" are on the drawing.
    static readonly Group Readings = new("Readings", "القراءات", new[] {
        ("freq", "Frequency"), ("temp", "UPS temperature"), ("batt", "UPS battery"), ("line", "Input source (estimate)"), ("linestat", "Last minute"),
        ("usoc", "Charge from UPS voltage"), ("u_mode", "UPS mode"), ("u_warn", "UPS warnings"), ("u_outfreq", "Output frequency"),
        ("u_outamp", "Output current"), ("u_bus", "Internal DC voltage"), ("infault", "Input voltage at last fault"),
        ("u_pct", "Charge (UPS estimate)"), ("u_mins", "Runtime (UPS estimate)"), ("u_count", "Batteries in series"),
        ("u_test", "Battery test"), ("u_shutdown", "Scheduled shutdown"), ("u_beeper", "Buzzer"), ("u_fault", "UPS fault code") });

    static readonly Group[] Device = {
        new("Device", "الجهاز", new[] { ("u_model", "Model"), ("u_rating", "Rated power"), ("u_outrating", "Rated output"),
            ("u_serial", "Serial number"), ("u_fw", "Firmware") }),
        // Only the PC reads these. One that repeats a reading above stays hidden (see Repeats).
        new("More from the PC", "إضافي من الحاسبة", new[] { ("q_mode", "Operating mode"), ("w_list", "Active warnings"), ("f_last", "Last fault"),
            ("g_infreq", "Input frequency"), ("g_outfreq", "Output frequency"), ("g_current", "Output current"), ("g_pbus", "Positive bus voltage"),
            ("g_nbus", "Negative bus voltage"), ("g_pbat", "Positive battery voltage"), ("g_nbat", "Negative battery voltage"),
            ("g_temp", "Max temperature"), ("v_capacity", "Battery capacity (UPS)"), ("v_remain", "Remaining time (UPS)"),
            ("v_series", "Batteries in series"), ("v_groups", "Parallel groups"), ("m_model", "UPS model"), ("QID", "Serial number"),
            ("QPI", "Protocol"), ("QVFW", "UPS firmware"), ("m_va", "Rated power"), ("m_pf", "Power factor"), ("m_phase", "Phases (in/out)"),
            ("m_in", "Rated input voltage"), ("m_out", "Rated output voltage"), ("r_current", "Rated output current"),
            ("r_freq", "Rated output frequency"), ("r_batt", "Rated battery voltage") }),
        new("UPS limits and firmware", "حدود الـUPS", new[] { ("QHE", "ECO voltage limits"), ("QFRE", "ECO frequency limits"), ("QBYV", "Bypass voltage limits"), ("QBYF", "Bypass frequency limits") }),
        new("Estimates (not measured)", "تقديرات (مو مقاسة)", new[] { ("e_watts", "Output power (estimate)"), ("e_va", "Output apparent power (estimate)"), ("e_runtime", "Runtime (estimate)") }) };

    // PC query reading -> the phone reading that says the same thing.
    static readonly Dictionary<string, string> Repeats = new()
    {
        ["q_mode"] = "u_mode", ["w_list"] = "u_warn", ["f_last"] = "u_fault", ["g_outfreq"] = "u_outfreq", ["g_current"] = "u_outamp",
        ["g_pbus"] = "u_bus", ["v_capacity"] = "u_pct", ["v_remain"] = "u_mins", ["v_series"] = "u_count", ["m_model"] = "u_model",
        ["m_va"] = "u_rating", ["QID"] = "u_serial", ["QVFW"] = "u_fw", ["m_out"] = "u_outrating", ["r_current"] = "u_outrating",
        ["r_freq"] = "u_outrating"
    };

    static readonly Group More = new("More details", "تفاصيل أكثر", new[] {
        ("x_cycled", "Total cycled capacity"), ("x_runtime", "BMS running time"), ("x_charge", "Charge switch"), ("x_discharge", "Discharge switch"),
        ("x_balance", "Balance current"), ("x_avg", "Average cell"), ("x_high", "Highest cell"), ("x_low", "Lowest cell"),
        ("i_model", "BMS model"), ("i_hw", "Hardware version"), ("i_sw", "Software version") });

    static readonly Group Live = new("Live status", "الحالة الحية", new[] {
        ("x_alarms", "Active alarms"), ("x_balaction", "Balancing now"), ("x_precharging", "Precharging"), ("x_heating", "Heating"),
        ("x_emergency", "Emergency time left"), ("x_chgstate", "Charge stage"), ("x_chgtime", "Time in charge stage") });

    // Protection settings split by subject, as on the phone.
    static readonly Group[] Settings = {
        new("Voltage limits", "حدود الفولتية", new[] { ("s_uvp", "Cell undervoltage cutoff"), ("s_uvpr", "Undervoltage recovery"), ("s_ovp", "Cell overvoltage cutoff"), ("s_ovpr", "Overvoltage recovery"), ("s_off", "Power off voltage"), ("s_soc100", "SOC 100% voltage"), ("s_soc0", "SOC 0% voltage"), ("s_rcv", "Charge request voltage (RCV)"), ("s_sleepv", "Smart sleep voltage"), ("s_rfv", "Float voltage (RFV)") }),
        new("Current protection", "حماية التيار", new[] { ("s_chg", "Max charge current"), ("s_dis", "Max discharge current"), ("s_chgdelay", "Charge overcurrent delay"), ("s_chgrec", "Charge overcurrent recovery"), ("s_disdelay", "Discharge overcurrent delay"), ("s_disrec", "Discharge overcurrent recovery"), ("s_scprec", "Short circuit recovery"), ("s_scpdelay", "Short circuit delay") }),
        new("Temperature limits", "حدود الحرارة", new[] { ("s_cot", "Charge high temperature cutoff"), ("s_dot", "Discharge high temperature cutoff"), ("s_cut", "Charge low temperature cutoff"), ("s_mot", "MOSFET temperature cutoff"), ("s_cotr", "Charge high temperature recovery"), ("s_dotr", "Discharge high temperature recovery"), ("s_cutr", "Charge low temperature recovery"), ("s_motr", "MOSFET temperature recovery"), ("s_dutp", "Discharge low temperature cutoff"), ("s_dutpr", "Discharge low temperature recovery"), ("s_heaton", "Heating start temperature"), ("s_heatoff", "Heating stop temperature"), ("s_heat", "Heating enabled"), ("s_notemp", "Temperature sensors disabled") }),
        new("Balancing", "الموازنة", new[] { ("s_baltrig", "Balance trigger difference"), ("s_bal", "Max balance current"), ("s_start", "Balance start voltage"), ("s_swbal", "Balancer") }),
        new("Other settings", "إعدادات أخرى", new[] { ("s_cells", "Cell count"), ("s_capset", "Set capacity"), ("s_swchg", "Charging allowed"), ("s_swdis", "Discharging allowed"), ("s_addr", "Device address"), ("s_precharge", "Precharge time"), ("s_sleeph", "Smart sleep time"), ("s_lcd", "Display always on"), ("s_spchg", "Special charger"), ("s_sleep", "Smart sleep"), ("s_store", "Timed stored data"), ("s_float", "Charging float mode") }
            .Concat(Enumerable.Range(1, 32).Select(i => ("s_wr" + i, "Set wire resistance " + i))).ToArray()) };

    static readonly Group Information = new("BMS information", "معلومات الـBMS", new[] {
        ("i_uptime", "Device uptime"), ("i_poweron", "Power on count"), ("i_date", "Manufacturing date"), ("i_serial", "Serial number"), ("i_uart1", "UART1 protocol"), ("i_can", "CAN protocol"), ("i_lcdtrig", "Buzzer trigger (code)"), ("i_lcdon", "Buzzer trigger value"), ("i_lcdoff", "Buzzer release value"), ("i_period", "Data store period") });

    // Already on the drawings and cards of the battery tab, or used by the app itself.
    static readonly string[] Drawn = { "bsoc", "bvolt", "bcur", "brem", "bdiff", "btemp", "x_capacity", "x_health", "x_cycles", "x_power", "x_t1", "x_t2", "x_mos",
        "flags", "bnom", "watts", "bsrc", "mode", "berr", "x_errors" };
    static readonly Dictionary<string, string> OtherNames = new() { ["psoc"] = "PC Bluetooth", ["msoc"] = "Phone (backup)" };
    static readonly HashSet<string> Known = new(new[] { Readings, More, Live, Information }.Concat(Device).Concat(Settings)
        .SelectMany(group => group.Items.Select(item => item.Key)).Concat(Drawn));

    readonly Func<Dictionary<string, string>> data;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    Dictionary<string, string> all = new(), replies = new();
    string seen = "", tab = "#Battery";
    public void Select(string id) { tab = id; marked = null; ToTop(); Invalidate(); }
    string? marked;
    DateTime asked;
    bool asking;

    public DetailsBoard(Func<Dictionary<string, string>> data)
    {
        this.data = data;
        timer.Tick += async (_, _) => await Tick();
        timer.Start();
        Disposed += (_, _) => timer.Dispose();
    }

    protected override async void OnVisibleChanged(EventArgs e)
    {
        base.OnVisibleChanged(e);
        if (Visible) await Tick();
    }

    async Task Tick()
    {
        if (!Visible) return; // nothing to ask or draw while hidden
        try
        {
            Refill();
            if (asking || DateTime.UtcNow - asked <= TimeSpan.FromSeconds(10)) return;
            asking = true;
            var fresh = await Task.Run(() => Queries.ToDictionary(q => q, q => Ups.Query(q)));
            asked = DateTime.UtcNow;
            asking = false;
            if (IsDisposed) return;
            replies = fresh;
            Refill();
        }
        catch (Exception e) { asking = false; Program.Log(e); }
    }

    // Redraws only when a reading changed.
    void Refill()
    {
        var live = new Dictionary<string, string>(data());
        AdvancedForm.Decode(replies, live);
        AdvancedForm.Estimate(live);
        foreach (var query in new[] { "QID", "QPI", "QVFW" })
            if (AdvancedForm.Clean(replies.GetValueOrDefault(query)) is var reply && reply != "—") live[query] = reply;
        var now = string.Join("\n", live.Select(p => p.Key + "=" + p.Value));
        if (now == seen) return;
        seen = now;
        all = live;
        Invalidate();
    }

    static string L(string en, string ar) => Loc.Arabic ? ar : en;

    static double? Num(Dictionary<string, string> d, string key) =>
        double.TryParse(d.GetValueOrDefault(key, "").Replace("≈", "").Trim().Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : null;

    const string Root = @"HKEY_CURRENT_USER\Software\LithiumUPS";
    static string[] Ignored() => Microsoft.Win32.Registry.GetValue(Root, "Ignored", null) as string[] ?? Array.Empty<string>();
    static void Ignore(string[] marks) => Microsoft.Win32.Registry.SetValue(Root, "Ignored", marks, Microsoft.Win32.RegistryValueKind.MultiString);
    // A changed value brings an ignored warning back.
    static string Mark(Dictionary<string, string> d, Issue issue) => issue.Key + "=" + d.GetValueOrDefault(issue.Key);

    // The same list and limits as the phone. Only BMS setting advice can be ignored.
    public static List<Issue> Issues(Dictionary<string, string> d)
    {
        var found = new List<Issue>();
        void Add(bool bad, string key, string group, string en, string ar) => found.Add(new Issue(bad, L(en, ar), group, key));
        string? Get(string key) => d.GetValueOrDefault(key);
        if (Get("x_alarms") is { } alarms && alarms != "None") Add(true, "x_alarms", "#BMS", "BMS alarm: " + alarms, "إنذار من الـBMS: " + Loc.T(alarms));
        // Bit 4 = full, bit 19 = password reminder: not faults.
        if (Get("x_errors") is { } bits && Get("x_alarms") == "None" && bits.StartsWith("0x")
            && uint.TryParse(bits[2..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var mask) && (mask & ~((1u << 4) | (1u << 19))) != 0)
            Add(false, "x_errors", "#Battery", $"Unnamed BMS error bit {bits}: check the JK app", $"بت خطأ غير معرّف {bits}: تأكد منه بتطبيق JK");
        if (Get("x_charge") == "Off") Add(true, "x_charge", "#Battery", "Charge switch is off", "مفتاح الشحن مطفي");
        if (Get("x_discharge") == "Off") Add(true, "x_discharge", "#Battery", "Discharge switch is off", "مفتاح التفريغ مطفي");
        if (Num(d, "bdiff") is { } diff && diff >= Prefs.DiffLimit / 1000.0) Add(true, "bdiff", "#Battery", $"Cells are unbalanced: {diff} V", $"الخلايا غير متوازنة: {diff} V");
        var warningKey = d.ContainsKey("u_warn") ? "u_warn" : "w_list";
        if (Get(warningKey) is { } warnings && warnings != "None") Add(false, warningKey, "#UPS", "UPS warning: " + warnings, "تحذير من الـUPS: " + Loc.T(warnings));
        var faultKey = d.ContainsKey("u_fault") ? "u_fault" : "f_last";
        if (Get(faultKey) is { } fault && fault != "None") Add(true, faultKey, "#UPS", fault, Loc.T(fault));
        foreach (var key in new[] { "btemp", "x_mos", "temp" })
            if (Num(d, key) is { } t && t > 45) Add(t > 60, key, key == "temp" ? "#UPS" : "#Battery", $"High temperature: {t} °C", $"حرارة عالية: {t} °C");
        if (Num(d, "load") is { } load && load > 80) Add(load > 100, "load", "#UPS", $"High load: {load} %", $"الحمل عالي: {load} %");
        if (Num(d, "x_health") is { } health && health < 80) Add(false, "x_health", "#Battery", $"Weak battery health: {health} %", $"صحة البطارية ضعيفة: {health} %");
        for (int i = 1; i <= 32; i++)
            if (Num(d, "x_cell" + i) is { } v && (v < 2.8 || v > 3.55))
                Add(v <= (Num(d, "s_uvp") ?? 2.5) || v >= (Num(d, "s_ovp") ?? 3.65), "x_cell" + i, "#Battery", $"Cell {i} voltage: {v} V", $"فولتية الخلية {i}: {v} V");
        // LiFePO4 setting advice. The app never writes to the BMS.
        if (Num(d, "s_cut") is { } cold && cold < 0) Add(false, "s_cut", "#BMS", $"Charging is allowed below 0 °C ({cold}). This damages LiFePO4; set 0–5 °C in the JK app",
            $"الشحن مسموح تحت الصفر ({cold} °C) وهذا يتلف خلايا LiFePO4. اضبطه 0 إلى 5 من تطبيق JK");
        if (Num(d, "s_cot") is { } hot && hot > 60) Add(false, "s_cot", "#BMS", $"Charge heat cutoff is high ({hot} °C)", $"حد قطع الشحن للحرارة عالي ({hot} °C)");
        if (Num(d, "s_chg") is { } amps && Num(d, "s_capset") is { } ah && amps > ah) Add(false, "s_chg", "#BMS",
            $"Max charge current {amps} A exceeds 1C for {ah} Ah: check the cell datasheet", $"أقصى تيار شحن {amps} A أعلى من 1C لبطارية {ah} Ah. راجع مواصفات الخلية");
        var hidden = Ignored();
        return found.Where(i => !i.Key.StartsWith("s_") || !hidden.Contains(Mark(d, i))).OrderByDescending(i => i.Bad).ToList();
    }

    // A value as it is shown, or "—".
    string Value(string key)
    {
        var text = all.GetValueOrDefault(key);
        if (text == null) return "—";
        return key is "status" or "q_mode" or "w_list" or "f_last" or "line" or "u_mode" or "u_warn" or "u_test" or "u_shutdown" or "u_beeper" or "u_fault" || key.StartsWith("x_") || key.StartsWith("s_") ? Loc.T(text) : text;
    }

    List<(string Key, string Name, string Value)> Rows(Group group) =>
        group.Items.Where(i => all.ContainsKey(i.Key) && Value(i.Key) != "—" && !(Repeats.TryGetValue(i.Key, out var same) && all.ContainsKey(same))).Select(i => (i.Key, Loc.T(i.Name), Value(i.Key))).ToList();

    // Readings nobody listed yet (a new device type) still show, under their own key.
    List<(string Key, string Name, string Value)> Others(bool bms) => all.Keys
        .Where(k => !Known.Contains(k) && !k.StartsWith("x_cell") && !k.StartsWith('_')
            && (k.StartsWith("x_") || k.StartsWith("s_") || k.StartsWith("i_")) == bms)
        .OrderBy(k => k)
        .Select(k => (k, Loc.T(all.GetValueOrDefault("_n_" + k) ?? OtherNames.GetValueOrDefault(k) ?? k), Value(k))).ToList();

    bool HasTab(string id) => id switch
    {
        "#UPS" => all.ContainsKey("status") || Rows(Readings).Count > 0,
        "#Battery" => all.ContainsKey("bsoc") || all.ContainsKey("bvolt"),
        _ => all.Keys.Any(k => k.StartsWith("x_") || k.StartsWith("s_") || k.StartsWith("i_"))
    };

    // Cards are measured and drawn in one pass: each goes under the shorter column.
    float[] used = new float[2];
    float k, ox, top;
    int columns;
    Graphics g = null!;

    void Block(float height, Action draw, bool full = false)
    {
        int column = full || columns == 1 || used[0] <= used[1] ? 0 : 1;
        float y = full ? Math.Max(used[0], used[1]) : used[column];
        int side = columns == 2 && !full && Loc.Arabic ? 1 - column : column;
        Place(g, ox + side * 372 * k, top + y * k, k, draw);
        if (full) used[0] = used[1] = y + height + 10;
        else used[column] = y + height + 10;
    }

    protected override float Render(Graphics graphics, float scrolled)
    {
        g = graphics;
        float s = Dpi, cw = ClientSize.Width;
        columns = cw >= 900 * s ? 2 : 1;
        float width = columns == 2 ? 732 : 360;
        k = columns == 2 ? Math.Min((cw - 40 * s) / 732f, 1.6f * s) : Math.Max(0.5f, Math.Min(cw - 32 * s, 540 * s) / 360f);
        ox = (cw - width * k) / 2;
        top = 10 * s - scrolled;
        used = new float[2];

        if (all.Count == 0)
        {
            Block(44, () => { Card(g, 0, 0, width, 44); Str(g, "—", width / 2, 22, 16, Theme.Muted); }, true);
            return 70 * s;
        }

        var issues = Issues(all);
        Warnings(issues, width);
        var tabs = new[] { "#UPS", "#Battery", "#BMS" }.Where(HasTab).ToList();
        if (tabs.Count > 0)
        {
            var current = tabs.Contains(tab) ? tab : tabs[0];
            Tabs(tabs, current, issues, width);
            if (current == "#UPS") UpsTab(issues);
            else if (current == "#Battery") BatteryTab(issues);
            else BmsTab(issues);
        }
        return 10 * s + Math.Max(used[0], used[1]) * k + 10 * s;
    }

    // "Start" side of a box w wide.
    static float At(float w, float x, float size = 0) => Loc.Arabic ? w - x - size : x;

    void Warnings(List<Issue> issues, float width)
    {
        var color = issues.Any(i => i.Bad) ? Coral : issues.Count > 0 ? Amber : Mint;
        var title = issues.Count == 0 ? L("✓ No problems found", "✓ ماكو مشاكل") : L($"Needs attention: {issues.Count}", $"تحتاج انتباه: {issues.Count}");
        var hidden = Ignored();
        float inner = width - 28;
        float height = 12 + 22 + issues.Sum(i => Para(g, "● " + i.Text, 0, 0, inner, 12.5f, color, draw: false) + 8 + (i.Key.StartsWith("s_") ? 22 : 0))
            + (hidden.Length > 0 ? 22 : 0) + 8;
        var fill = issues.Count == 0 ? Theme.Card : Color.FromArgb((color.R * 19 + 13 * 81) / 100, (color.G * 19 + 18 * 81) / 100, (color.B * 19 + 26 * 81) / 100);
        Block(height, () =>
        {
            Card(g, 0, 0, width, height, fill);
            Para(g, title, 14, 12, inner, 14, color, bold: true);
            float y = 34;
            foreach (var issue in issues)
            {
                float h = Para(g, "● " + issue.Text, 14, y + 4, inner, 12.5f, issue.Bad ? Coral : Amber);
                Hit(0, y, width, h + 8, () => { tab = issue.Tab; marked = issue.Key; Invalidate(); });
                y += h + 8;
                if (!issue.Key.StartsWith("s_")) continue;
                Para(g, L("Ignore", "تجاهل"), 14, y + 2, inner, 12.5f, Mint, bold: true);
                Hit(At(width, 14, 90), y, 90, 22, () =>
                {
                    var question = issue.Text + "\n\n" + L("Hide this warning? The BMS setting does not change.", "تخفي هذا التنبيه؟ إعداد الـBMS ما يتغير.");
                    if (Loc.Show(question, "LithiumUPS", MessageBoxButtons.YesNo) != DialogResult.Yes) return;
                    Ignore(Ignored().Append(Mark(all, issue)).ToArray());
                    Invalidate();
                });
                y += 22;
            }
            if (hidden.Length == 0) return;
            Para(g, L("Show ignored warnings", "إظهار التنبيهات المتجاهلة"), 14, y + 4, inner, 11, Theme.Muted);
            Hit(At(width, 14, 180), y, 180, 22, () => { Ignore(Array.Empty<string>()); Invalidate(); });
        }, true);
    }

    void Tabs(List<string> tabs, string current, List<Issue> issues, float width)
    {
        Block(44, () =>
        {
            Card(g, 0, 0, width, 44, d: 44);
            float w = (width - 8) / tabs.Count;
            for (int i = 0; i < tabs.Count; i++)
            {
                var id = tabs[i];
                float x = 4 + (Loc.Arabic ? tabs.Count - 1 - i : i) * w;
                int count = issues.Count(issue => issue.Tab == id);
                var name = (id == "#UPS" ? "UPS" : id == "#Battery" ? L("Battery", "البطارية") : "BMS") + (count > 0 ? "  ⚠ " + count : "");
                if (id == current) global::Ui.Box(g, new RectangleF(x, 4, w, 36), Mint, Mint, 36);
                Str(g, name, x + w / 2, 22, 13, id == current ? Color.FromArgb(6, 43, 27) : Theme.Ink, 0, true);
                Hit(x, 4, w, 36, () => { tab = id; marked = null; ToTop(); Invalidate(); });
            }
        }, true);
    }

    static Color? HeatColor(string key, string value)
    {
        if (key is not ("temp" or "btemp" or "x_mos" or "x_t1" or "x_t2")) return null;
        if (!double.TryParse(value.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var t)) return null;
        var (warm, hot) = key == "x_mos" ? (60.0, 70.0) : key == "temp" ? (40.0, 50.0) : (40.0, 45.0);
        double cold = key is "x_mos" or "temp" ? 0 : 5;
        return t >= hot ? Coral : t >= warm ? Amber : t < cold ? Cyan : Mint;
    }

    // A titled card of "name ... value" rows. Returns its height; draws only when asked.
    float Table(float width, string title, List<(string Key, string Name, string Value)> rows, List<Issue> issues, bool draw, float height = 0)
    {
        float inner = width - 28, nameWidth = inner * 0.5f, valueWidth = inner - nameWidth - 8;
        var heights = rows.Select(r => Math.Max(Para(g, r.Name, 0, 0, nameWidth, 12, Theme.Muted, draw: false),
            Para(g, r.Value, 0, 0, valueWidth, 13, Theme.Ink, true, true, false)) + 12).ToList();
        float full = Math.Max(height, 12 + 24 + heights.Sum() + 8);
        if (!draw) return full;
        Card(g, 0, 0, width, full);
        Para(g, title, 14, 11, inner, 14, Mint, bold: true);
        float y = 36;
        for (int i = 0; i < rows.Count; i++)
        {
            var (key, name, value) = rows[i];
            var issue = issues.FirstOrDefault(x => x.Key == key);
            if (issue != null || key == marked)
            {
                var back = Color.FromArgb(48, issue?.Bad == true ? Coral : Amber);
                global::Ui.Box(g, new RectangleF(8, y, width - 16, heights[i]), back, back, 16);
            }
            Para(g, name, At(width, 14, nameWidth), y + 6, nameWidth, 12, Theme.Muted);
            Para(g, value, At(width, width - 14 - valueWidth, valueWidth), y + 5.5f, valueWidth, 13, HeatColor(key, value) ?? Theme.Ink, true, true);
            y += heights[i];
        }
        return full;
    }

    void Section(string title, List<(string Key, string Name, string Value)> rows, List<Issue> issues)
    {
        if (rows.Count == 0) return;
        Block(Table(360, title, rows, issues, false), () => Table(360, title, rows, issues, true));
    }

    void Section(Group group, List<Issue> issues) => Section(L(group.En, group.Ar), Rows(group), issues);

    void UpsTab(List<Issue> issues)
    {
        Block(206 * 360f / 358, UpsScene);
        Section(Readings, issues);
        foreach (var group in Device) Section(group, issues);
        Section(L("Other readings", "قراءات أخرى"), Others(false), issues);
    }

    void BatteryTab(List<Issue> issues)
    {
        var cells = Enumerable.Range(1, 32).Select(i => (Number: i, Volts: Num(all, "x_cell" + i)))
            .Where(c => c.Volts != null).Select(c => (c.Number, Volts: c.Volts!.Value)).ToList();
        double high = cells.Count > 0 ? cells.Max(c => c.Volts) : 0, low = cells.Count > 0 ? cells.Min(c => c.Volts) : 0;
        bool uneven = high - low >= Prefs.DiffLimit / 1000.0;
        Color Shade(double v) => v < 2.8 || v > 3.55 ? Coral : uneven && v == high ? Color.FromArgb(143, 180, 255)
            : uneven && v == low ? Color.FromArgb(255, 184, 107) : Color.FromArgb(63, 207, 142);

        Block((cells.Count > 0 ? 262 : 90) * 360f / 358, () => Pack(cells.Select(c => (c.Number, Shade(c.Volts))).ToList()));

        if (cells.Count > 0)
        {
            float height = 38 + cells.Count * 20 + (uneven ? 22 : 0) + 8;
            Block(height, () =>
            {
                Card(g, 0, 0, 360, height);
                Para(g, L("Cell voltage", "فولتية الخلايا"), 14, 11, 332, 14, Theme.Ink, bold: true);
                Para(g, L("Difference ", "الفرق ") + Value("bdiff"), 14, 12, 332, 12, Mint, true);
                float y = 36;
                foreach (var (number, v) in cells)
                {
                    Str(g, "Cell " + number, 14, y + 10, 11, Theme.Muted, -1);
                    global::Ui.Box(g, new RectangleF(68, y + 7, 214, 6), Hex(0x090D14), Theme.Stroke, 6);
                    float part = 214 * (float)Math.Clamp((v - 2.8) / 0.85, 0, 1);
                    if (part > 6) global::Ui.Box(g, new RectangleF(68, y + 7, part, 6), Shade(v), Shade(v), 6);
                    Str(g, v.ToString("0.000", CultureInfo.InvariantCulture) + "V", 346, y + 10, 12.5f, Theme.Ink, 1, true);
                    y += 20;
                }
                if (uneven) Para(g, L("Blue: highest cell    Orange: lowest cell", "الأزرق: أعلى خلية    البرتقالي: أوطأ خلية"), 14, y + 4, 332, 10.5f, Theme.Muted);
            });
        }

        List<(string Key, string Name, string Value)> Pick(params (string Key, string Name)[] items) =>
            items.Select(i => (i.Key, i.Name, Value(i.Key))).ToList(); // a missing one shows "—", as on the phone
        var health = Pick(("x_health", L("Health", "الصحة")), ("x_cycles", L("Cycles", "الدورات")), ("x_power", L("Power", "القدرة")));
        var heat = Pick(("btemp", L("Battery", "البطارية")), ("x_t1", L("Sensor 1", "حساس 1")), ("x_t2", L("Sensor 2", "حساس 2")), ("x_mos", "MOSFET"));
        // Two cards side by side, as on the phone.
        var healthTitle = L("Health", "الصحة");
        var heatTitle = L("Temperature", "الحرارة");
        float cardHeight = Math.Max(Table(176, healthTitle, health, issues, false), Table(176, heatTitle, heat, issues, false));
        Block(cardHeight, () =>
        {
            Shift(g, Loc.Arabic ? 184 : 0, 0);
            Table(176, healthTitle, health, issues, true, cardHeight);
            Shift(g, Loc.Arabic ? -184 : 184, 0);
            Table(176, heatTitle, heat, issues, true, cardHeight);
        });
        Section(More, issues);
    }

    void BmsTab(List<Issue> issues)
    {
        Block(286 * 360f / 358, BmsScene);
        Section(Live, issues);
        foreach (var group in Settings) Section(group, issues);
        Section(Information, issues);
        Section(L("Other readings", "قراءات أخرى"), Others(true), issues);
    }

    // The three drawings of DetailsView.kt, with the same coordinates (358 units wide).
    void Poly(Color color, Color? edge, params float[] p)
    {
        var points = Enumerable.Range(0, p.Length / 2).Select(i => new PointF(p[i * 2], p[i * 2 + 1])).ToArray();
        using var brush = new SolidBrush(color);
        g.FillPolygon(brush, points);
        if (edge is not Color c) return;
        using var pen = new Pen(c, 0.8f) { LineJoin = LineJoin.Round };
        g.DrawPolygon(pen, points);
    }

    // y is the text's baseline.
    void Base(string t, float x, float y, float size, Color c, int align = -1) => Str(g, t, x, y - size * 0.35f, size, c, align, true);

    void Cube(float x, float y, float a, float h, Color top, Color left, Color right)
    {
        float q = a / 2;
        Poly(left, null, x - a, y, x, y + q, x, y + q + h, x - a, y + h);
        Poly(right, null, x, y + q, x + a, y, x + a, y + h, x, y + q + h);
        Poly(top, null, x, y - q, x + a, y, x, y + q, x - a, y);
    }

    void Pack(List<(int Number, Color Color)> cells)
    {
        g.ScaleTransform(360f / 358, 360f / 358);
        Card(g, 0, 0, 358, cells.Count == 0 ? 90 : 262);
        var amps = Num(all, "bcur");
        var flow = amps > 0.05 ? L(" charging", " شحن") : amps < -0.05 ? L(" discharging", " تفريغ") : "";
        Base(Value("bsoc"), 14, 44, 34, Theme.Ink);
        Base(Value("brem") + " / " + Value("x_capacity"), 14, 66, 11, Theme.Muted);
        Base(Value("bvolt"), 344, 32, 18, Theme.Ink, 1);
        Base(Value("bcur") + flow, 344, 52, 11, Mint, 1);
        if (cells.Count == 0) return;
        var edge = Hex(0x3A4C6A);
        Poly(Hex(0x0C121C), null, 179, 176, 352, 214, 179, 252, 6, 214);
        float step = 316f / cells.Count, w = step * 0.72f, depth = Math.Min(20f, step * 0.5f), rise = depth * 0.6f;
        for (int i = 0; i < cells.Count; i++)
        {
            var (number, color) = cells[i];
            float x = 14 + i * step, y = 118;
            Poly(Hex(0x263348), edge, x, y, x + depth, y - rise, x + depth + w, y - rise, x + w, y);
            Poly(Hex(0x0E141F), edge, x + w, y, x + w + depth, y - rise, x + w + depth, y + 100 - rise, x + w, y + 100);
            Poly(Hex(0x151E2C), edge, x, y, x + w, y, x + w, y + 100, x, y + 100);
            global::Ui.Box(g, new RectangleF(x + w * 0.2f, y + 10, w * 0.6f, 60), Hex(0x070A10), Hex(0x070A10), Math.Min(6, w * 0.5f));
            global::Ui.Box(g, new RectangleF(x + w * 0.32f, y + 15, w * 0.36f, 50), color, color, Math.Min(4, w * 0.3f));
            using (var pen = new Pen(color, 1.5f)) g.DrawEllipse(pen, x + depth / 2 + w / 2 - 4, y - rise / 2 - 2.5f, 8, 5);
            if (cells.Count <= 16) Base(number.ToString(), x + w / 2, y + 89, Math.Min(13f, w * 0.7f), Theme.Muted, 0);
        }
        // Dashed links, as the energy lines on Home.
        using var dash = new Pen(Mint, 2) { DashPattern = new[] { 2f, 3f } };
        for (int i = 0; i < cells.Count - 1; i++)
        {
            float x = 14 + i * step + depth / 2 + w / 2;
            if (step > 10) g.DrawLine(dash, x + 5, 118 - rise / 2, x + step - 5, 118 - rise / 2);
        }
    }

    void UpsScene()
    {
        g.ScaleTransform(360f / 358, 360f / 358);
        Card(g, 0, 0, 358, 206);
        var grey = Theme.Muted;
        var glow = Num(all, "in") > 50 ? Mint : Amber;
        // One UPS tower beside its readings, so it does not repeat the Home scene.
        Poly(Hex(0x0C121C), null, 92, 138, 164, 170, 92, 202, 20, 170);
        Cube(92, 52, 46, 100, Hex(0x263348), Hex(0x151E2C), Hex(0x0E141F));
        Poly(Hex(0x070A10), null, 54, 66, 84, 81, 84, 142, 54, 127);
        Poly(glow, null, 59, 76, 79, 86, 79, 98, 59, 88);
        Poly(Hex(0x102923), null, 61, 79, 77, 87, 77, 95, 61, 87);
        using (var pen = new Pen(glow, 2.5f)) g.DrawEllipse(pen, 63, 109, 12, 12);
        for (int i = 0; i < 4; i++) Poly(Hex(0x303F5A), null, 102, 128 + i * 9, 128, 115 + i * 9, 128, 118 + i * 9, 102, 131 + i * 9);
        void Side(string t, bool atStart, float y, float size, Color c)
        {
            bool onLeft = atStart != Loc.Arabic;
            Base(t, onLeft ? 178 : 342, y, size, c, onLeft ? -1 : 1);
        }
        var status = Value("status");
        Side(status, true, 40, status.Length > 16 ? 15 : 20, Theme.Ink);
        var tiles = new[] { (L("Input", "الداخل"), Value("in")), (L("Output", "الخارج"), Value("out")), (L("Load", "الحمل"), Value("load")) };
        for (int i = 0; i < tiles.Length; i++)
        {
            float y = 78 + i * 36;
            Side(tiles[i].Item1, true, y, 13, grey);
            Side(tiles[i].Item2, false, y, 16, Theme.Ink);
        }
        global::Ui.Box(g, new RectangleF(178, 166, 164, 8), Hex(0x2A344A), Hex(0x2A344A), 8);
        var load = (float)Math.Clamp(Num(all, "load") ?? 0, 0, 100);
        if (load <= 0) return;
        float w = Math.Max(8, 1.64f * load);
        global::Ui.Box(g, new RectangleF(Loc.Arabic ? 342 - w : 178, 166, w, 8), Mint, Mint, 8);
    }

    void BmsScene()
    {
        g.ScaleTransform(360f / 358, 360f / 358);
        Card(g, 0, 0, 358, 286);
        Base(Value("i_model"), Loc.Arabic ? 342 : 16, 30, 15, Mint, Loc.Arabic ? 1 : -1);
        Color top = Hex(0x263348), left = Hex(0x151E2C), right = Hex(0x0E141F);
        Poly(Hex(0x0C121C), null, 179, 66, 339, 140, 179, 214, 19, 140);
        Cube(179, 122, 112, 14, top, left, right);
        Cube(179, 104, 42, 20, Hex(0x334561), left, right);
        Base("BMS", 179, 109, 13, all.GetValueOrDefault("x_alarms") == "None" ? Mint : Coral, 0);
        for (int i = 0; i < 4; i++)
        {
            Cube(104 + i * 17, 124 + i * 8.5f, 7, 8, Mint, Hex(0x31A078), Hex(0x237358));
            Cube(203 + i * 17, 149.5f - i * 8.5f, 7, 8, Cyan, Hex(0x2680AA), Hex(0x1C5F80));
        }
        var tiles = new[] { (L("Alarms", "الإنذارات"), Value("x_alarms"), "x_alarms"), (L("Balancing", "الموازنة"), Value("x_balaction"), "x_balaction"), ("MOSFET", Value("x_mos"), "x_mos") };
        for (int i = 0; i < 3; i++)
        {
            float x = 12 + (Loc.Arabic ? 2 - i : i) * 113;
            global::Ui.Box(g, new RectangleF(x, 222, 108, 52), Hex(0x090D14), Hex(0x090D14), 18);
            var (name, value, key) = tiles[i];
            float size = value.Length > 12 ? 9.5f : 15;
            var shown = value.Length > 22 ? value[..21] + "…" : value;
            Base(shown, x + 54, 245, size, HeatColor(key, value) ?? Theme.Ink, 0);
            Base(name, x + 54, 263, 11, Theme.Muted, 0);
        }
    }
}
