using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

// Shared Windows 11 style controls, so every page looks the same.
static class Ui
{
    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)] static extern int SetWindowTheme(IntPtr h, string app, string? ids);

    // The native scroll bar follows the dark theme instead of staying white.
    public static void DarkScroll(Control c)
    {
        if (Theme.Dark) c.HandleCreated += (_, _) => SetWindowTheme(c.Handle, "DarkMode_Explorer", null);
    }

    public static GraphicsPath Round(RectangleF r, float d)
    {
        var p = new GraphicsPath();
        p.AddArc(r.X, r.Y, d, d, 180, 90);
        p.AddArc(r.Right - d, r.Y, d, d, 270, 90);
        p.AddArc(r.Right - d, r.Bottom - d, d, d, 0, 90);
        p.AddArc(r.X, r.Bottom - d, d, d, 90, 90);
        p.CloseFigure();
        return p;
    }

    public static void Box(Graphics g, RectangleF r, Color fill, Color edge, float d = 10)
    {
        g.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = Round(r, d);
        using var brush = new SolidBrush(fill);
        using var pen = new Pen(edge);
        g.FillPath(brush, path);
        g.DrawPath(pen, path);
    }

    public static Color OnAccent => Theme.Dark ? Color.Black : Color.White;
}

class Btn : Button
{
    public bool Primary, Nav, Selected;
    public string Icon = "";
    // Windows 11 icon font, with the Windows 10 one as fallback (same code points).
    static readonly string IconFace = FontFamily.Families.Any(f => f.Name == "Segoe Fluent Icons") ? "Segoe Fluent Icons" : "Segoe MDL2 Assets";
    bool hover;

    public Btn()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true);
        MinimumSize = new Size(96, 40);
    }

    // Wider when the text needs it (high display scaling, Arabic).
    void Fit()
    {
        if (Nav) return;
        int need = TextRenderer.MeasureText(Loc.T(Text), Font).Width + 24;
        if (Width < need) Width = need;
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); Fit(); }
    protected override void OnTextChanged(EventArgs e) { base.OnTextChanged(e); Fit(); }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); Fit(); }

    protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        var back = Parent?.BackColor ?? Theme.Window;
        g.Clear(back);
        float s = DeviceDpi / 96f;
        var fill = Primary ? Theme.Accent : Nav ? (Selected || hover ? Theme.Card : back) : hover ? Theme.Stroke : Theme.Card;
        var edge = Primary || Nav ? fill : Theme.Stroke;
        if (Focused && ShowFocusCues) edge = Theme.Ink;
        Ui.Box(g, new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), fill, edge);
        if (Nav && Selected)
        {
            using var mark = new SolidBrush(Theme.Accent);
            g.FillRectangle(mark, Loc.Arabic ? Width - 6 * s : 2 * s, Height / 2f - 9 * s, 3 * s, 18 * s);
        }
        if (Icon != "")
        {
            using var icons = new Font(IconFace, 16 * s, GraphicsUnit.Pixel);
            var spot = new Rectangle(Loc.Arabic ? Width - (int)(42 * s) : (int)(14 * s), 0, (int)(28 * s), Height);
            TextRenderer.DrawText(g, Icon, icons, spot, Selected ? Theme.Accent : Theme.Ink, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        }
        var area = Nav ? new Rectangle(Loc.Arabic ? 0 : (int)(48 * s), 0, Width - (int)(48 * s), Height) : ClientRectangle;
        if (Nav)
        {
            // Move toward the icon rather than cut the word.
            int need = TextRenderer.MeasureText(Loc.T(Text), Font).Width;
            if (need > area.Width) area = new Rectangle(Loc.Arabic ? 0 : Width - need, 0, need, Height);
        }
        TextRenderer.DrawText(g, Loc.T(Text), Font, area, !Enabled ? Theme.Muted : Primary ? Ui.OnAccent : Theme.Ink,
            TextFormatFlags.VerticalCenter | (Nav ? Loc.Flags(Loc.T(Text)) : TextFormatFlags.HorizontalCenter | (Loc.HasArabic(Loc.T(Text)) ? TextFormatFlags.RightToLeft : 0)));
    }
}

// Windows 11 switch. Clicking only raises Click: the owner decides whether the state changes.
class Toggle : Control
{
    bool on;
    public bool On { get => on; set { on = value; Invalidate(); } }

    public Toggle()
    {
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.Selectable | ControlStyles.StandardClick, true);
        Size = new Size(52, 28);
        TabStop = true;
    }

    protected override void OnKeyDown(KeyEventArgs e) { base.OnKeyDown(e); if (e.KeyCode == Keys.Space) OnClick(EventArgs.Empty); }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        float h = Height - 4, w = Width - 4;
        Ui.Box(g, new RectangleF(2, 2, w, h), On ? Theme.Accent : Theme.Card, Focused ? Theme.Ink : On ? Theme.Accent : Theme.Muted, h);
        using var knob = new SolidBrush(On ? Ui.OnAccent : Theme.Muted);
        g.FillEllipse(knob, On != Loc.Arabic ? w - h + 6 : 6, 6, h - 8, h - 8);
    }
}

// One setting: name and note on the left, its control on the right.
class Row : Control
{
    readonly string title, note;
    readonly Control side;

    public Row(string title, Control side, string note = "")
    {
        (this.title, this.note, this.side) = (title, note, side);
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        BackColor = Theme.Card;
        Height = note == "" ? 56 : 68;
        Margin = new Padding(0, 0, 0, 4);
        Controls.Add(side);
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        side.Location = new Point(Loc.Arabic ? 16 : Width - side.Width - 16, (Height - side.Height) / 2);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Window);
        Ui.Box(g, new RectangleF(0, 0, Width - 1, Height - 1), Theme.Card, Theme.Stroke);
        int left = Loc.Arabic ? side.Right + 8 : 16;
        int room = Math.Max(10, Loc.Arabic ? Width - left - 16 : side.Left - 24);
        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | Loc.Flags(Loc.T(title));
        TextRenderer.DrawText(g, Loc.T(title), Font, new Rectangle(left, 0, room, note == "" ? Height : 40), Theme.Ink, flags);
        if (note == "") return;
        using var small = new Font(Font.FontFamily, Font.Size - 1.5f);
        TextRenderer.DrawText(g, Loc.T(note), small, new Rectangle(left, 34, room, 26), Theme.Muted, flags);
    }
}

// A scrolling column whose rows stretch to the window.
class Page : FlowLayoutPanel
{
    public Page()
    {
        Dock = DockStyle.Fill;
        FlowDirection = FlowDirection.TopDown;
        WrapContents = false;
        AutoScroll = true;
        DoubleBuffered = true;
        Padding = new Padding(20, 12, 20, 20);
        Ui.DarkScroll(this);
    }

    // Every heading and what follows it sits on one card, on every page.
    protected override void OnScroll(ScrollEventArgs e) { base.OnScroll(e); Invalidate(); }
    protected override void OnMouseWheel(MouseEventArgs e) { base.OnMouseWheel(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using var brush = new SolidBrush(Theme.Card);
        var card = Rectangle.Empty;
        void Draw()
        {
            if (card.IsEmpty) return;
            card.Inflate(10, 6);
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            const int d = 28;
            path.AddArc(card.X, card.Y, d, d, 180, 90);
            path.AddArc(card.Right - d, card.Y, d, d, 270, 90);
            path.AddArc(card.Right - d, card.Bottom - d, d, d, 0, 90);
            path.AddArc(card.X, card.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            e.Graphics.FillPath(brush, path);
            card = Rectangle.Empty;
        }
        foreach (Control c in Controls)
        {
            if (!c.Visible) continue;
            if (c is Label { Font.Bold: true }) { Draw(); card = c.Bounds; }
            else if (!card.IsEmpty) card = Rectangle.Union(card, c.Bounds);
        }
        Draw();
    }

    public void Heading(string text) => Controls.Add(new Label
    {
        Text = Loc.T(text), Tag = text, AutoSize = true, Margin = new Padding(0, 14, 0, 8),
        Font = new Font(Loc.Face, 10.5f, FontStyle.Bold)
    });

    int RowWidth => Math.Max(300, ClientSize.Width - Padding.Horizontal);

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control is Row row) row.Width = RowWidth;
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        SuspendLayout(); // one layout for all rows while the window is resized
        foreach (var row in Controls.OfType<Row>()) row.Width = RowWidth;
        ResumeLayout(true);
    }

    // Keeps space under the last item: scrolling otherwise ignores the bottom padding.
    // Also invalidates so section cards repaint after layout changes.
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        var last = Controls.Cast<Control>().LastOrDefault(c => c.Visible);
        if (last != null) AutoScrollMinSize = new Size(0, last.Bottom - AutoScrollPosition.Y + 32);
        Invalidate();
    }
}
