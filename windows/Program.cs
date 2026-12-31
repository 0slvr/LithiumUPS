ApplicationConfiguration.Initialize();
Application.Run(new MainForm());

class MainForm : Form
{
    public MainForm()
    {
        Text = "LithiumUPS";
        ClientSize = new Size(520, 560);
        BackColor = Color.FromArgb(18, 20, 24);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 11);
        var tabs = new TabControl { Dock = DockStyle.Fill };
        tabs.TabPages.Add(Page("UPS", "Input voltage | فولتية الدخول", "Output voltage | فولتية الخروج",
            "Load | الحمل", "Frequency | التردد", "Temperature | الحرارة", "Status | الحالة"));
        tabs.TabPages.Add(Page("Battery | البطارية", "Charge | النسبة", "Voltage | الفولتية",
            "Current | التيار", "Cell difference | فرق الخلايا", "Temperature | الحرارة"));
        Controls.Add(tabs);
        Controls.Add(new Label { Text = "Not connected | غير متصل", Dock = DockStyle.Bottom,
            Height = 36, TextAlign = ContentAlignment.MiddleCenter, ForeColor = Color.Orange });
    }

    static TabPage Page(string title, params string[] names)
    {
        var page = new TabPage(title) { BackColor = Color.FromArgb(18, 20, 24) };
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16), AutoScroll = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 70));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 30));
        foreach (var n in names)
        {
            grid.Controls.Add(new Label { Text = n, AutoSize = true, Margin = new Padding(0, 12, 0, 12) });
            grid.Controls.Add(new Label { Text = "—", AutoSize = true, Margin = new Padding(0, 12, 0, 12), ForeColor = Color.DeepSkyBlue });
        }
        page.Controls.Add(grid);
        return page;
    }
}
