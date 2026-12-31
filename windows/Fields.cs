using System.Globalization;

// Text and number boxes in the same rounded style as the buttons (no white native frames).
class Field : Control
{
    public readonly TextBox Box;

    public Field(TextBox box, int width = 240)
    {
        Box = box;
        box.BorderStyle = BorderStyle.None;
        box.Margin = Padding.Empty;
        SetStyle(ControlStyles.OptimizedDoubleBuffer | ControlStyles.ResizeRedraw, true);
        Size = new Size(width, 36);
        Controls.Add(box);
        box.GotFocus += (_, _) => Invalidate();
        box.LostFocus += (_, _) => Invalidate();
    }

    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        Box.BackColor = Theme.Card;
        Box.ForeColor = Theme.Ink;
        Box.SetBounds(10, (Height - Box.PreferredHeight) / 2, Width - 20, Box.PreferredHeight);
    }

    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? Theme.Card);
        Ui.Box(e.Graphics, new RectangleF(0.5f, 0.5f, Width - 2, Height - 2), Theme.Card, Box.Focused ? Theme.Accent : Theme.Stroke);
    }
}

// Number with minus and plus buttons; typing works too.
class Num : FlowLayoutPanel
{
    readonly TextBox box = new() { TextAlign = HorizontalAlignment.Center };
    decimal value, minimum, maximum = 100;

    public int DecimalPlaces { get; set; }
    public decimal Minimum { get => minimum; set { minimum = value; Value = this.value; } }
    public decimal Maximum { get => maximum; set { maximum = value; Value = this.value; } }
    public decimal Value
    {
        get { Read(); return value; }
        set { this.value = Math.Clamp(value, minimum, maximum); box.Text = this.value.ToString("F" + DecimalPlaces, CultureInfo.InvariantCulture); }
    }

    public Num()
    {
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Margin = Padding.Empty;
        WrapContents = false;
        RightToLeft = RightToLeft.No;
        Btn Step(string text, int by)
        {
            var b = new Btn { Text = text, Size = new Size(36, 36), MinimumSize = new Size(36, 36), Margin = new Padding(2, 0, 2, 0) };
            b.Click += (_, _) => Value = Value + by;
            return b;
        }
        Controls.Add(Step("−", -1));
        Controls.Add(new Field(box, 72) { Margin = Padding.Empty });
        Controls.Add(Step("+", 1));
        box.Leave += (_, _) => Value = Value; // tidy what was typed
    }

    void Read()
    {
        if (decimal.TryParse(box.Text, NumberStyles.Number, CultureInfo.InvariantCulture, out var x))
            value = Math.Clamp(x, minimum, maximum);
    }
}
