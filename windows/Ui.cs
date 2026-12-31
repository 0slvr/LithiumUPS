using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// Windows 11 look: follows the system light/dark mode, rounded cards, accent colour.
static class Theme
{
    static int Setting(string name) => Microsoft.Win32.Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize", name, 1) is int v ? v : 1;
    public static readonly bool Dark = Setting("AppsUseLightTheme") == 0;
    static Color Pick(int dark, int light) => Color.FromArgb(unchecked((int)0xFF000000) | (Dark ? dark : light));
    public static Color Window => Pick(0x202020, 0xF3F3F3);
    public static Color Card => Pick(0x2B2B2B, 0xFFFFFF);
    public static Color Stroke => Pick(0x3A3A3A, 0xE5E5E5);
    public static Color Ink => Pick(0xFFFFFF, 0x1A1A1A);
    public static Color Muted => Pick(0xC5C5C5, 0x5D5D5D);
    public static Color Accent => Pick(0x60CDFF, 0x0067C0);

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
        else if (c is Form or Panel or TabPage) c.BackColor = Window;
        c.ControlAdded += (_, e) => Apply(e.Control!);
        foreach (Control child in c.Controls) Apply(child);
    }
}

// The home page, drawn to fit the window.
class Board : Panel
{
    public Dictionary<string, string> Data = new();
    public readonly List<(float V, float Load)> History = new();
    public Board() { DoubleBuffered = true; ResizeRedraw = true; }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        string V(string k) => Data.GetValueOrDefault(k, "—");
        void Text(string t, float px, Color c, float x, float y, float w, bool bold = false)
        {
            using var font = new Font(bold ? "Segoe UI Variable Display Semib" : "Segoe UI Variable Text", px, GraphicsUnit.Pixel);
            TextRenderer.DrawText(g, t, font, new Rectangle((int)x, (int)y, (int)w, (int)(px * 1.6f)), c, TextFormatFlags.EndEllipsis);
        }
        void Card(RectangleF r)
        {
            using var path = new GraphicsPath();
            const float d = 12;
            path.AddArc(r.X, r.Y, d, d, 180, 90);
            path.AddArc(r.Right - d, r.Y, d, d, 270, 90);
            path.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
            path.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            using var fill = new SolidBrush(Theme.Card);
            using var pen = new Pen(Theme.Stroke);
            g.FillPath(fill, path);
            g.DrawPath(pen, path);
        }
        float s = DeviceDpi / 96f, gap = 8 * s, x0 = 20 * s, width = Width - 40 * s, y = 16 * s;
        Text("Home", 26 * s, Theme.Ink, x0, y, width, true);
        y += 48 * s;

        Card(new RectangleF(x0, y, width, 104 * s));
        Text(V("status"), 14 * s, Theme.Muted, x0 + 16 * s, y + 12 * s, width - 32 * s);
        var src = V("bsrc");
        var main = src == "ups" ? "≈ " + V("usoc") : V("bsoc");
        Text(main, 34 * s, Theme.Ink, x0 + 16 * s, y + 34 * s, 160 * s, true);
        Text(V("bvolt") + "    " + V("bcur"), 14 * s, Theme.Muted, x0 + 190 * s, y + 52 * s, width - 210 * s);
        float.TryParse(V(src == "ups" ? "usoc" : "bsoc").Split(' ')[0], out var soc);
        using var track = new SolidBrush(Theme.Stroke);
        using var level = new SolidBrush(soc <= 20 ? Color.OrangeRed : Theme.Accent);
        g.FillRectangle(track, x0 + 16 * s, y + 88 * s, width - 32 * s, 4 * s);
        g.FillRectangle(level, x0 + 16 * s, y + 88 * s, (width - 32 * s) * Math.Clamp(soc, 0, 100) / 100, 4 * s);
        y += 104 * s + gap;

        // The three battery sources side by side; the one in use has the accent border.
        var list = new[] { ("pc", "psoc", "PC Bluetooth"), ("phone", "msoc", "Phone (backup)"), ("ups", "usoc", "UPS estimate") };
        float sw = (width - 2 * gap) / 3;
        for (int i = 0; i < 3; i++)
        {
            var (id, field, name) = list[i];
            float x = x0 + i * (sw + gap);
            Card(new RectangleF(x, y, sw, 82 * s));
            bool used = src == id;
            if (used) { using var mark = new Pen(Theme.Accent, 2 * s); g.DrawRectangle(mark, x + 3 * s, y + 3 * s, sw - 6 * s, 76 * s); }
            var note = used ? "In use" : "Not available";
            if (!used && Percent(V(field)) is float other)
                note = Percent(V(src == "ups" ? "usoc" : "bsoc")) is float now ? $"{other - now:+0;-0;0}% vs. in use" : "Available";
            Text(name, 13 * s, Theme.Muted, x + 12 * s, y + 8 * s, sw - 16 * s);
            Text((id == "ups" && V(field) != "—" ? "≈ " : "") + V(field), 22 * s, Theme.Ink, x + 12 * s, y + 30 * s, sw - 16 * s, true);
            Text(note, 12 * s, used ? Theme.Accent : Theme.Muted, x + 12 * s, y + 58 * s, sw - 16 * s);
        }
        y += 82 * s + gap;

        static float? Percent(string t) => float.TryParse(t.Split(' ')[0], out var p) ? p : null;

        float cw = (width - 3 * gap) / 4;
        var tiles = new[] { ("in", "Input"), ("out", "Output"), ("load", "Load"), ("batt", "UPS battery") };
        for (int i = 0; i < 4; i++)
        {
            float x = x0 + i * (cw + gap);
            Card(new RectangleF(x, y, cw, 76 * s));
            Text(tiles[i].Item2, 13 * s, Theme.Muted, x + 12 * s, y + 10 * s, cw - 16 * s);
            Text(V(tiles[i].Item1), 22 * s, Theme.Ink, x + 12 * s, y + 36 * s, cw - 16 * s, true);
        }
        y += 76 * s + gap;

        var rows = new[] { ("freq", "Frequency"), ("temp", "UPS temperature"), ("btemp", "Battery temperature"), ("bdiff", "Cell difference"), ("brem", "Remaining capacity") };
        Card(new RectangleF(x0, y, width, rows.Length * 26 * s + 16 * s));
        for (int i = 0; i < rows.Length; i++)
        {
            float ry = y + 10 * s + i * 26 * s;
            Text(rows[i].Item2, 13 * s, Theme.Muted, x0 + 16 * s, ry, width / 2);
            Text(V(rows[i].Item1), 13 * s, Theme.Ink, x0 + width / 2, ry, width / 2 - 16 * s);
        }
        y += rows.Length * 26 * s + 16 * s + gap;

        float ch = Height - y - 12 * s;
        if (ch < 50 * s) return;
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
