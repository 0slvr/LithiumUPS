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

    public static Color Behind(Control c) => c.Parent is Page ? Theme.Card : c.Parent?.BackColor ?? Theme.Window;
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
        var back = Ui.Behind(this);
        g.Clear(back);
        float s = DeviceDpi / 96f;
        if (Nav)
        {
            // Phone tabs: a mint pill for the open page, plain text for the others.
            if (Selected || hover) Ui.Box(g, new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), Selected ? Theme.Accent : Theme.Card, Focused && ShowFocusCues ? Theme.Ink : Selected ? Theme.Accent : Theme.Card, Height - 3);
            TextRenderer.DrawText(g, Loc.T(Text), Font, ClientRectangle, Selected ? Color.FromArgb(6, 43, 27) : Color.LightGray,
                Selected ? Theme.Accent : hover ? Theme.Card : back,
                TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | (Loc.HasArabic(Loc.T(Text)) ? TextFormatFlags.RightToLeft : 0));
            return;
        }
        var fill = Primary ? Theme.Accent : hover ? Theme.Stroke : Theme.Card;
        var edge = Primary ? fill : Theme.Stroke;
        if (Focused && ShowFocusCues) edge = Theme.Ink;
        Ui.Box(g, new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), fill, edge);
        TextRenderer.DrawText(g, Loc.T(Text), Font, ClientRectangle, !Enabled ? Theme.Muted : Primary ? Ui.OnAccent : Theme.Ink,
            TextFormatFlags.VerticalCenter | TextFormatFlags.HorizontalCenter | (Loc.HasArabic(Loc.T(Text)) ? TextFormatFlags.RightToLeft : 0));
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
        if (!Enabled) { Ui.Box(g, new RectangleF(2, 2, w, h), Theme.Card, Theme.Stroke, h); using var off = new SolidBrush(Theme.Stroke); g.FillEllipse(off, On != Loc.Arabic ? w - h + 6 : 6, 6, h - 8, h - 8); return; }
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

    bool active = true;
    public bool Child; // belongs to the switch above it: drawn indented
    public bool Active
    {
        get => active;
        set
        {
            active = value;
            if (side is Num number) number.Active = value;
            else side.Enabled = value;
            Invalidate();
        }
    }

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
        int indent = Child ? 22 : 0;
        if (Child) Ui.Box(g, new RectangleF(Loc.Arabic ? Width - 18 : 14, 12, 3, Height - 24), Theme.Stroke, Theme.Stroke, 3);
        int left = Loc.Arabic ? side.Right + 8 : 16 + indent;
        int room = Math.Max(10, Loc.Arabic ? Width - left - 16 - indent : side.Left - 8 - left);
        var flags = TextFormatFlags.EndEllipsis | TextFormatFlags.VerticalCenter | Loc.Flags(Loc.T(title));
        TextRenderer.DrawText(g, Loc.T(title), Font, new Rectangle(left, 0, room, note == "" ? Height : 40), Active ? Theme.Ink : Theme.Muted, flags);
        if (note == "") return;
        using var small = new Font(Font.FontFamily, Font.Size - 1.5f);
        TextRenderer.DrawText(g, Loc.T(note), small, new Rectangle(left, 34, room, 26), Theme.Muted, flags);
    }
}

// A scrolling column whose rows stretch to the window.
class Page : FlowLayoutPanel
{
    public const int Column = 820; // widest the column gets, before display scaling

    // A settings column never scrolls sideways.
    [DllImport("user32.dll")] static extern bool ShowScrollBar(IntPtr h, int bar, bool show);
    protected override void WndProc(ref Message m)
    {
        if (m.Msg == 0x0083) ShowScrollBar(Handle, 0, false);
        base.WndProc(ref m);
    }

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
            card = new Rectangle(Padding.Left, card.Y, RowWidth, card.Height);
            card.Inflate(10, 6);
            using var path = new System.Drawing.Drawing2D.GraphicsPath();
            const int d = 28;
            path.AddArc(card.X, card.Y, d, d, 180, 90);
            path.AddArc(card.Right - d, card.Y, d, d, 270, 90);
            path.AddArc(card.Right - d, card.Bottom - d, d, d, 0, 90);
            path.AddArc(card.X, card.Bottom - d, d, d, 90, 90);
            path.CloseFigure();
            e.Graphics.FillPath(brush, path);
            using var edge = new Pen(Theme.Stroke);
            e.Graphics.DrawPath(edge, path);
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
        Text = Loc.T(text), Tag = text, AutoSize = true, Margin = new Padding(0, 26, 0, 8), // leaves a gap between two cards
        Font = new Font(Loc.Face, 10.5f, FontStyle.Bold)
    });

    int RowWidth => Math.Max(300, ClientSize.Width - Padding.Horizontal);

    protected override void OnControlAdded(ControlEventArgs e)
    {
        base.OnControlAdded(e);
        if (e.Control != null) Stretch(e.Control);
    }

    void Stretch(Control c)
    {
        c.Margin = new Padding(0, c.Margin.Top, 0, c.Margin.Bottom);
        if (c is Row) c.Width = RowWidth;
        else if (c is TilePanel tiles) tiles.Fit(RowWidth);
        else if (c is FlowLayoutPanel)
        {
            c.MaximumSize = new Size(RowWidth, 0);
            if (c.Tag as string == "split")
                foreach (Control half in c.Controls) half.Width = RowWidth / c.Controls.Count - half.Margin.Horizontal;
        }
        else if (c is Field || c.Tag as string == "wide") c.Width = RowWidth;
    }

    protected override void OnClientSizeChanged(EventArgs e)
    {
        base.OnClientSizeChanged(e);
        SuspendLayout(); // one layout for all rows while the window is resized
        // One centred column, as wide as the phone's page on a big screen.
        int side = Math.Max(20, (ClientSize.Width - Column * DeviceDpi / 96) / 2);
        Padding = new Padding(side, 12, side, 20);
        foreach (Control c in Controls) Stretch(c);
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

// A setting as on the phone: its value on top, its name under it.
class Tile : Button
{
    readonly string value, title;
    readonly bool lit;
    bool hover;

    public Tile(string value, string title, bool lit)
    {
        (this.value, this.title, this.lit) = (value, title, lit);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Height = 68 * DeviceDpi / 96;
        Margin = new Padding(3);
        Cursor = Cursors.Hand;
        AccessibleName = title + " " + value;
    }

    protected override void OnMouseEnter(EventArgs e) { hover = true; base.OnMouseEnter(e); Invalidate(); }
    protected override void OnMouseLeave(EventArgs e) { hover = false; base.OnMouseLeave(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Parent?.BackColor ?? Theme.Card);
        var edge = Focused && ShowFocusCues ? Theme.Ink : hover ? Theme.Accent : Theme.Stroke;
        Ui.Box(g, new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), Color.FromArgb(9, 13, 20), edge, 28);
        using var big = new Font(Font.FontFamily, Font.Size + 2, FontStyle.Bold);
        var top = new Rectangle(8, 6, Width - 16, Height / 2);
        var bottom = new Rectangle(8, Height / 2 + 2, Width - 16, Height / 2 - 6);
        void Line(string text, Font font, Rectangle area, Color color) => TextRenderer.DrawText(g, text, font, area, color, Color.FromArgb(9, 13, 20),
            TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | (Loc.HasArabic(text) ? TextFormatFlags.RightToLeft : 0));
        Line(Loc.T(value), big, top, lit ? Theme.Accent : Theme.Muted);
        Line(Loc.T(title), Font, bottom, Theme.Muted);
    }
}

// A titled slider, drawn like the rest of the page. Arrow keys work too.
class Slider : Control
{
    readonly string title, unit;
    readonly int min, max;
    readonly Action<int> changed;
    int value;

    public Slider(string title, string unit, int min, int max, int value, Action<int> changed)
    {
        (this.title, this.unit, this.min, this.max, this.changed) = (title, unit, min, max, changed);
        this.value = Math.Clamp(value, min, max);
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer
            | ControlStyles.ResizeRedraw | ControlStyles.Selectable, true);
        Height = 62 * DeviceDpi / 96;
        Margin = new Padding(0, 0, 0, 4);
        Cursor = Cursors.Hand;
        TabStop = true;
        Tag = "wide";
        AccessibleName = title;
    }

    int Side => 14 * DeviceDpi / 96;

    void Set(int next)
    {
        next = Math.Clamp(next, min, max);
        if (next == value) return;
        value = next;
        changed(next);
        Invalidate();
    }

    void PickAt(int x)
    {
        float part = Math.Clamp((x - Side) / (float)Math.Max(1, Width - Side * 2), 0, 1);
        if (Loc.Arabic) part = 1 - part;
        Set(min + (int)Math.Round(part * (max - min)));
    }

    protected override void OnMouseDown(MouseEventArgs e) { base.OnMouseDown(e); Focus(); if (e.Button == MouseButtons.Left) PickAt(e.X); }
    protected override void OnMouseMove(MouseEventArgs e) { base.OnMouseMove(e); if (e.Button == MouseButtons.Left) PickAt(e.X); }
    protected override bool IsInputKey(Keys key) => key is Keys.Left or Keys.Right || base.IsInputKey(key);
    protected override void OnKeyDown(KeyEventArgs e)
    {
        base.OnKeyDown(e);
        if (e.KeyCode is Keys.Left or Keys.Right) Set(value + ((e.KeyCode == Keys.Right) != Loc.Arabic ? 1 : -1));
    }
    protected override void OnGotFocus(EventArgs e) { base.OnGotFocus(e); Invalidate(); }
    protected override void OnLostFocus(EventArgs e) { base.OnLostFocus(e); Invalidate(); }

    protected override void OnPaint(PaintEventArgs e)
    {
        var g = e.Graphics;
        g.Clear(Ui.Behind(this));
        var head = new Rectangle(Side, 4, Width - Side * 2, Height / 2);
        var name = Loc.T(title);
        TextRenderer.DrawText(g, name, Font, head, Theme.Ink, Loc.Flags(name) | TextFormatFlags.VerticalCenter);
        TextRenderer.DrawText(g, value + " " + unit, Font, head, Theme.Accent,
            TextFormatFlags.VerticalCenter | (Loc.Arabic ? TextFormatFlags.Left : TextFormatFlags.Right));
        float y = Height * 0.72f, wide = Width - Side * 2;
        float filled = wide * (value - min) / (max - min);
        float knob = Loc.Arabic ? Width - Side - filled : Side + filled;
        Ui.Box(g, new RectangleF(Side, y - 3, wide, 6), Theme.Stroke, Theme.Stroke, 6);
        if (filled > 6) Ui.Box(g, new RectangleF(Loc.Arabic ? knob : Side, y - 3, filled, 6), Theme.Accent, Theme.Accent, 6);
        float r = 8 * DeviceDpi / 96f;
        using var brush = new SolidBrush(Focused ? Theme.Ink : Theme.Accent);
        g.FillEllipse(brush, knob - r, y - r, r * 2, r * 2);
    }
}
