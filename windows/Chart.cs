using System.Drawing.Drawing2D;
using System.Globalization;

// A live reading drawn as a line over the last two minutes. Missing readings leave a gap, never a made-up value.
class Chart : Row
{
    const int Seconds = 120;
    // Kept while the app runs, so changing pages does not clear the lines.
    static readonly Dictionary<string, List<(DateTime At, double V)>> history = new();
    readonly string key, title;
    string text = "—";

    public Chart(string key, string title) : base(title, new Control { Size = Size.Empty })
    {
        (this.key, this.title) = (key, title);
        Height = 120;
        if (!history.ContainsKey(key)) history[key] = new();
    }

    public void Add(string value)
    {
        text = value;
        var list = history[key];
        var now = DateTime.UtcNow;
        list.RemoveAll(p => (now - p.At).TotalSeconds > Seconds);
        list.Add((now, double.TryParse(value.Split(' ')[0], NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : double.NaN));
        Invalidate();
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        Ui.Box(g, new RectangleF(0, 0, Width - 1, Height - 1), Theme.Card, Theme.Stroke);
        float s = DeviceDpi / 96f;
        var head = new Rectangle((int)(16 * s), (int)(8 * s), Width - (int)(32 * s), (int)(28 * s));
        var name = Loc.T(title);
        TextRenderer.DrawText(g, name, Font, head, Theme.Muted, Loc.Flags(name) | TextFormatFlags.VerticalCenter);
        using var big = new Font(Font.FontFamily, Font.Size + 4, FontStyle.Bold);
        TextRenderer.DrawText(g, text, big, head, Theme.Ink, TextFormatFlags.VerticalCenter | (Loc.Arabic ? TextFormatFlags.Left : TextFormatFlags.Right));

        var area = new RectangleF(16 * s, 44 * s, Width - 32 * s, Height - 56 * s);
        var good = history[key].Where(p => !double.IsNaN(p.V)).ToList();
        if (good.Count == 0) return;
        double low = good.Min(p => p.V), high = good.Max(p => p.V);
        if (key is "load" or "bsoc") (low, high) = (0, 100);
        else
        {
            // A minimum span keeps tiny noise from looking like large swings.
            double span = Math.Max(high - low, Math.Max(Math.Abs(high) * 0.04, 1)), mid = (high + low) / 2;
            (low, high) = (mid - span / 2, mid + span / 2);
        }

        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(Theme.Accent, 2 * s) { LineJoin = LineJoin.Round };
        using var dot = new SolidBrush(Theme.Accent);
        var now = DateTime.UtcNow;
        var line = new List<PointF>();
        void Flush()
        {
            if (line.Count > 1) g.DrawLines(pen, line.ToArray());
            else if (line.Count == 1) g.FillEllipse(dot, line[0].X - 2 * s, line[0].Y - 2 * s, 4 * s, 4 * s);
            line.Clear();
        }
        DateTime last = default;
        foreach (var (at, v) in history[key])
        {
            if (double.IsNaN(v) || (line.Count > 0 && (at - last).TotalSeconds > 3)) Flush();
            if (double.IsNaN(v)) continue;
            line.Add(new PointF(area.Right - (float)((now - at).TotalSeconds / Seconds) * area.Width,
                area.Bottom - (float)((v - low) / (high - low)) * area.Height));
            last = at;
        }
        Flush();
    }
}
