using System.Globalization;
using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using HidSharp;

ApplicationConfiguration.Initialize();
Application.Run(new MainForm());

static class Ups
{
    // Megatec/Q1 over USB HID. Read-only.
    public static Dictionary<string, string>? Read()
    {
        var dev = DeviceList.Local.GetHidDeviceOrNull(0x0665, 0x5161);
        if (dev == null) return null;
        using var s = dev.Open();
        s.ReadTimeout = s.WriteTimeout = 1500;
        var cmd = new byte[dev.GetMaxOutputReportLength()];
        Encoding.ASCII.GetBytes("Q1\r").CopyTo(cmd, 1);
        s.Write(cmd);
        var text = new StringBuilder();
        var buf = new byte[dev.GetMaxInputReportLength()];
        for (int i = 0; i < 20; i++)
        {
            int n = s.Read(buf, 0, buf.Length);
            for (int j = 1; j < n; j++)
            {
                if (buf[j] == 13) return Parse(text.ToString());
                if (buf[j] >= 32 && buf[j] <= 126) text.Append((char)buf[j]);
            }
        }
        return null;
    }

    static Dictionary<string, string>? Parse(string raw)
    {
        int at = raw.IndexOf('(');
        if (at < 0) return null;
        var p = raw[(at + 1)..].Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p.Length < 8 || p[7].Length < 8) return null;
        var c = CultureInfo.InvariantCulture;
        if (!double.TryParse(p[5], NumberStyles.Float, c, out var bv)) return null;
        if (bv < 5) bv *= 12; // per-cell value, assumes 24 V bank: verify
        var b = p[7];
        var status = b[0] == '1' ? "On battery" : "On mains";
        if (b[1] == '1') status += ", LOW BATTERY";
        if (b[3] == '1') status += ", UPS FAULT";
        return new()
        {
            ["in"] = p[0] + " V", ["out"] = p[2] + " V", ["load"] = p[3] + " %",
            ["freq"] = p[4] + " Hz", ["temp"] = p[6] + " °C", ["status"] = status,
            ["batt"] = bv.ToString("0.00", c) + " V"
        };
    }
}

class MainForm : Form
{
    static readonly (string Key, string Name)[] Fields =
    {
        ("in", "Input | الدخول"), ("out", "Output | الخروج"), ("load", "Load | الحمل"),
        ("freq", "Frequency | التردد"), ("temp", "Temperature | الحرارة"),
        ("batt", "Battery voltage | فولتية البطارية"), ("status", "Status | الحالة")
    };
    readonly Dictionary<string, Label> values = new();
    readonly Label footer = new() { Dock = DockStyle.Bottom, Height = 48, TextAlign = ContentAlignment.MiddleCenter };
    volatile string json = "{}";

    public MainForm()
    {
        Text = "LithiumUPS";
        ClientSize = new Size(560, 440);
        BackColor = Color.FromArgb(18, 20, 24);
        ForeColor = Color.White;
        Font = new Font("Segoe UI", 11);
        var grid = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, Padding = new Padding(16), AutoScroll = true };
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 55));
        grid.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 45));
        foreach (var f in Fields)
        {
            grid.Controls.Add(new Label { Text = f.Name, AutoSize = true, Margin = new Padding(0, 10, 0, 10) });
            var v = new Label { Text = "—", AutoSize = true, Margin = new Padding(0, 10, 0, 10), ForeColor = Color.DeepSkyBlue };
            values[f.Key] = v;
            grid.Controls.Add(v);
        }
        Controls.Add(grid);
        Controls.Add(footer);
        Shown += (_, _) =>
        {
            _ = Task.Run(Serve);
            _ = Poll();
        };
    }

    async Task Poll()
    {
        while (!IsDisposed)
        {
            Dictionary<string, string>? data = null;
            try { data = await Task.Run(Ups.Read); } catch (Exception) { }
            if (IsDisposed) return;
            foreach (var f in Fields) values[f.Key].Text = data?[f.Key] ?? "—";
            json = JsonSerializer.Serialize(data ?? new());
            var ip = Dns.GetHostAddresses(Dns.GetHostName()).Where(a => a.AddressFamily == AddressFamily.InterNetwork);
            footer.Text = (data == null ? "UPS not connected" : "UPS connected") + "\nPC IP: " + string.Join(" , ", ip);
            await Task.Delay(2000);
        }
    }

    // Tiny read-only HTTP server for the phone (port 8765).
    async Task Serve()
    {
        try
        {
            var server = new TcpListener(IPAddress.Any, 8765);
            server.Start();
            while (true)
            {
                using var client = await server.AcceptTcpClientAsync();
                try
                {
                    var stream = client.GetStream();
                    stream.ReadTimeout = 2000;
                    stream.Read(new byte[2048]);
                    var body = Encoding.UTF8.GetBytes(json);
                    stream.Write(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Type: application/json; charset=utf-8\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n"));
                    stream.Write(body);
                }
                catch (IOException) { }
            }
        }
        catch (SocketException e) { BeginInvoke(() => MessageBox.Show("Server error: " + e.Message)); }
    }
}
