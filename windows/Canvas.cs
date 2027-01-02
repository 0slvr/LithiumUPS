using System.Drawing.Drawing2D;

// A page that is drawn, not built from controls: scales with the window and scrolls smoothly.
abstract class Canvas : Panel
{
    float scroll, target, content, dragY, dragScroll;
    bool dragging, dragged;
    // Runs only while the page is still gliding.
    readonly System.Windows.Forms.Timer glide = new() { Interval = 15 };
    readonly List<(RectangleF Area, Action Run)> areas = new();
    PointF origin;
    float unit = 1;

    protected Canvas()
    {
        DoubleBuffered = true;
        ResizeRedraw = true;
        SetStyle(ControlStyles.Selectable, true); // so Esc reaches the page
        glide.Tick += (_, _) =>
        {
            scroll += (target - scroll) * 0.35f;
            if (Math.Abs(target - scroll) < 0.7f) { scroll = target; glide.Stop(); }
            Invalidate();
        };
        Disposed += (_, _) => glide.Dispose();
    }

    protected float Dpi => DeviceDpi / 96f;
    float Limit => Math.Max(0, content - ClientSize.Height);

    void Glide(float value) { target = Math.Clamp(value, 0, Limit); glide.Start(); }
    void Jump(float value) { glide.Stop(); scroll = target = Math.Clamp(value, 0, Limit); Invalidate(); }
    public void ToTop() => Jump(0);

    // Draws the page moved up by "scrolled" pixels and returns its full height in pixels.
    protected abstract float Render(Graphics g, float scrolled);

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.SmoothingMode = SmoothingMode.AntiAlias;
        // Not grid-fitted: letters keep their spacing at any scale.
        g.TextRenderingHint = System.Drawing.Text.TextRenderingHint.AntiAlias;
        areas.Clear();
        content = Render(g, scroll);
        if (scroll > Limit || target > Limit) Jump(Math.Min(scroll, Limit));
        if (content <= ClientSize.Height) return;
        float s = Dpi;
        float thumb = Math.Max(40 * s, ClientSize.Height * ClientSize.Height / content);
        float top = scroll / Limit * (ClientSize.Height - thumb);
        var bar = new RectangleF(Loc.Arabic ? 5 * s : ClientSize.Width - 11 * s, top + 4 * s, 6 * s, thumb - 8 * s);
        global::Ui.Box(g, bar, Theme.Stroke, Theme.Stroke, 6 * s);
    }

    // Draws in design units, with (x, y) in pixels as the origin.
    protected void Place(Graphics g, float x, float y, float scale, Action draw)
    {
        var saved = g.Save();
        g.TranslateTransform(x, y);
        g.ScaleTransform(scale, scale);
        origin = new PointF(x, y);
        unit = scale;
        draw();
        g.Restore(saved);
    }

    // Moves the origin inside Place, in design units.
    protected void Shift(Graphics g, float dx, float dy)
    {
        g.TranslateTransform(dx, dy);
        origin = new PointF(origin.X + dx * unit, origin.Y + dy * unit);
    }

    // A clickable area, in design units.
    protected void Hit(float x, float y, float w, float h, Action run) =>
        areas.Add((new RectangleF(origin.X + x * unit, origin.Y + y * unit, w * unit, h * unit), run));

    protected override void OnMouseDown(MouseEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();
        glide.Stop();
        target = scroll;
        dragging = e.Button == MouseButtons.Left;
        dragged = false;
        dragY = e.Y;
        dragScroll = scroll;
    }

    protected override void OnMouseUp(MouseEventArgs e) { base.OnMouseUp(e); dragging = false; }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        if (dragging && Math.Abs(e.Y - dragY) > 8) dragged = true;
        if (dragging && dragged)
        {
            // On the bar the page follows the pointer; elsewhere it follows the finger.
            bool bar = Loc.Arabic ? e.X < 24 : e.X > ClientSize.Width - 24;
            Jump(dragScroll + (bar ? (e.Y - dragY) * content / ClientSize.Height : dragY - e.Y));
            return;
        }
        Cursor = areas.Any(a => a.Area.Contains(e.Location)) ? Cursors.Hand : Cursors.Default;
    }

    protected override void OnMouseClick(MouseEventArgs e)
    {
        base.OnMouseClick(e);
        if (dragged || e.Button != MouseButtons.Left) return;
        // The last area drawn lies on top.
        var found = areas.LastOrDefault(a => a.Area.Contains(e.Location));
        found.Run?.Invoke();
    }

    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Glide(target - e.Delta * Dpi); }

    protected static Color Mint => Color.FromArgb(92, 242, 184);
    protected static Color Cyan => Color.FromArgb(56, 189, 248);
    protected static Color Amber => Color.FromArgb(245, 158, 11);
    protected static Color Coral => Color.FromArgb(251, 113, 133);
    protected static Color Purple => Color.FromArgb(157, 140, 255);
    protected static Color Dim => Color.FromArgb(94, 109, 132);
    protected static Color Hex(int rgb) => Color.FromArgb(unchecked((int)0xFF000000) | rgb);

    // Fonts are reused between repaints: creating dozens on every frame made scrolling heavy.
    static readonly Dictionary<(string, float), Font> fonts = new();
    static Font Cached(float px, bool bold)
    {
        var face = bold ? "Segoe UI Semibold" : "Segoe UI";
        return fonts.TryGetValue((face, px), out var f) ? f : fonts[(face, px)] = new Font(face, px, GraphicsUnit.Pixel);
    }

    // One line placed by its left, centre or right edge (-1, 0, 1), vertically centred on cy.
    protected static void Str(Graphics g, string t, float x, float cy, float px, Color c, int align = 0, bool bold = false)
    {
        var font = Cached(px, bold);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags |= StringFormatFlags.NoWrap | StringFormatFlags.NoClip | StringFormatFlags.MeasureTrailingSpaces;
        if (Loc.HasArabic(t)) format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
        var size = g.MeasureString(t, font, PointF.Empty, format);
        format.Alignment = StringAlignment.Center;
        format.LineAlignment = StringAlignment.Center;
        using var brush = new SolidBrush(c);
        g.DrawString(t, font, brush, x - align * size.Width / 2, cy, format);
    }

    // Wrapped text in a box w wide, on the language's start or end side. Returns its height.
    protected static float Para(Graphics g, string t, float x, float y, float w, float px, Color c, bool end = false, bool bold = false, bool draw = true)
    {
        var font = Cached(px, bold);
        using var format = (StringFormat)StringFormat.GenericTypographic.Clone();
        format.FormatFlags &= ~StringFormatFlags.LineLimit;
        bool rtl = Loc.HasArabic(t);
        if (rtl) format.FormatFlags |= StringFormatFlags.DirectionRightToLeft;
        // In right-to-left text "Near" means the right side.
        bool right = end != Loc.Arabic;
        format.Alignment = right != rtl ? StringAlignment.Far : StringAlignment.Near;
        float height = g.MeasureString(t, font, new SizeF(w, 4000), format).Height;
        if (!draw) return height;
        using var brush = new SolidBrush(c);
        g.DrawString(t, font, brush, new RectangleF(x, y, w, height + 2), format);
        return height;
    }

    protected static float Measure(Graphics g, string t, float px, bool bold = false) =>
        g.MeasureString(t, Cached(px, bold), PointF.Empty, StringFormat.GenericTypographic).Width;

    protected static void Card(Graphics g, float x, float y, float w, float h, Color? fill = null, Color? edge = null, float d = 40) =>
        global::Ui.Box(g, new RectangleF(x, y, w, h), fill ?? Theme.Card, edge ?? Theme.Stroke, d);
}
