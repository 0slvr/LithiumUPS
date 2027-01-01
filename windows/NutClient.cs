using System.Globalization;
using System.Net.Sockets;

// Reads a UPS from a NUT server (port 3493). Experimental. Sends LIST only, never a command.
static class NutClient
{
    // "host", "host:port" or "name@host:port". Returns null when nothing usable arrives.
    public static Dictionary<string, string>? Read(string address)
    {
        try
        {
            var name = "";
            var at = address.IndexOf('@');
            if (at >= 0) { name = address[..at]; address = address[(at + 1)..]; }
            var parts = address.Split(':');
            var port = parts.Length > 1 && int.TryParse(parts[1], out var p) ? p : 3493;
            using var tcp = new TcpClient();
            if (!tcp.ConnectAsync(parts[0], port).Wait(1500)) return null;
            tcp.ReceiveTimeout = tcp.SendTimeout = 1500;
            using var stream = tcp.GetStream();
            using var reader = new StreamReader(stream);
            using var writer = new StreamWriter(stream) { NewLine = "\n", AutoFlush = true };

            List<string> List(string what)
            {
                writer.WriteLine("LIST " + what);
                var lines = new List<string>();
                if (reader.ReadLine()?.StartsWith("BEGIN") != true) return lines;
                while (reader.ReadLine() is { } line && lines.Count < 500)
                {
                    if (line.StartsWith("END")) return lines;
                    lines.Add(line);
                }
                return new(); // cut off: do not show half a reading
            }

            if (name == "") name = List("UPS").FirstOrDefault()?.Split(' ').ElementAtOrDefault(1) ?? "";
            if (name == "") return null;
            var vars = new Dictionary<string, string>();
            foreach (var line in List("VAR " + name))
            {
                var quote = line.IndexOf('"');
                var words = line.Split(' ');
                if (words.Length >= 4 && quote > 0) vars[words[2]] = line[(quote + 1)..].TrimEnd('"');
            }
            return Map(vars);
        }
        catch (Exception e) when (e is IOException or SocketException or AggregateException) { return null; }
    }

    static Dictionary<string, string>? Map(Dictionary<string, string> v)
    {
        if (!v.TryGetValue("ups.status", out var state)) return null;
        var s = state.Split(' ');
        bool onBattery = s.Contains("OB"), low = s.Contains("LB"), fault = s.Contains("FSD");
        var data = new Dictionary<string, string>
        {
            ["status"] = (onBattery ? "On battery" : "On mains") + (low ? ", LOW BATTERY" : "") + (fault ? ", UPS FAULT" : ""),
            // Same bit order as Megatec Q1: on battery, low, bypass, fault.
            ["flags"] = $"{(onBattery ? 1 : 0)}{(low ? 1 : 0)}{(s.Contains("BYPASS") ? 1 : 0)}{(fault ? 1 : 0)}0000"
        };
        void Add(string key, string nut, string unit)
        {
            if (v.TryGetValue(nut, out var x) && double.TryParse(x, NumberStyles.Float, CultureInfo.InvariantCulture, out _))
                data[key] = x + unit;
        }
        Add("in", "input.voltage", " V");
        Add("out", "output.voltage", " V");
        Add("load", "ups.load", " %");
        Add("freq", "input.frequency", " Hz");
        Add("temp", "ups.temperature", " °C");
        Add("batt", "battery.voltage", " V");
        if (!data.ContainsKey("in") || !data.ContainsKey("load")) return null; // the app needs both
        data.TryAdd("freq", "—");
        return data;
    }
}
