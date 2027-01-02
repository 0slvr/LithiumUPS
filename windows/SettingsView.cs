// Settings in five sections, one shown at a time, as on the phone.
class SettingsView : Panel
{
    public readonly Page General = new(), Shutdown = new(), UpsPage = new(), Battery = new(), Advanced = new();
    readonly FlowLayoutPanel chips = new() { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(20, 10, 20, 4) };
    readonly List<(Btn Chip, Page Page)> sections = new();

    public SettingsView()
    {
        Dock = DockStyle.Fill;
        foreach (var (name, page) in new[] { ("General", General), ("PC shutdown", Shutdown), ("UPS device", UpsPage), ("Battery", Battery), ("Advanced", Advanced) })
        {
            var chip = new Btn { Text = name, Margin = new Padding(0, 0, 8, 8) };
            chip.Click += (_, _) => Pick(page);
            chips.Controls.Add(chip);
            sections.Add((chip, page));
        }
        foreach (var (_, page) in sections) Controls.Add(page);
        Controls.Add(chips);
        Pick(General);
    }

    public void Pick(Page page)
    {
        foreach (var (chip, p) in sections)
        {
            p.Visible = p == page;
            chip.Primary = p == page;
            chip.Invalidate();
        }
    }

    // Keeps the chips level with the centred column under them.
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        int side = Math.Max(20, (Width - Page.Column * DeviceDpi / 96) / 2);
        chips.Padding = new Padding(side, 10, side, 4);
    }
}
