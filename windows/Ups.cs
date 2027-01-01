using System.Globalization;
using System.IO.Ports;
using System.Text;
using HidSharp;

// Megatec/Q1 UPSes over a cable: USB HID (0665:5161) or a serial / USB-serial COM port.
static partial class Ups
{
    static readonly object Gate = new();
    static string? port;                 // COM port that answered Q1
    static DateTime nextScan;
    static double nominal, watts;        // from the F command; 0 until known

    static HidDevice? Hid() => DeviceList.Local.GetHidDeviceOrNull(0x0665, 0x5161);

    // Sends one command; returns the reply line, or null when nothing answered.
    static string? Exchange(string command, string? com)
    {
        try
        {
            var text = new StringBuilder();
            var dev = com == null ? Hid() : null;
            if (dev != null)
            {
                using var s = dev.Open();
                s.ReadTimeout = s.WriteTimeout = 1500;
                var cmd = new byte[dev.GetMaxOutputReportLength()];
                Encoding.ASCII.GetBytes(command + "\r").CopyTo(cmd, 1);
                s.Write(cmd);
                var buf = new byte[dev.GetMaxInputReportLength()];
                for (int i = 0; i < 40; i++)
                {
                    int n = s.Read(buf, 0, buf.Length);
                    for (int j = 1; j < n; j++)
                    {
                        if (buf[j] == 13) return text.ToString();
                        if (buf[j] >= 32 && buf[j] <= 126) text.Append((char)buf[j]);
                    }
                }
                return null;
            }
            if ((com ?? port) is not string name) return null;
            using var p = new SerialPort(name, 2400) { ReadTimeout = 1500, WriteTimeout = 1500, DtrEnable = true };
            p.Open();
            p.DiscardInBuffer();
            p.Write(command + "\r");
            while (text.Length < 128)
            {
                int b = p.ReadByte();
                if (b == 13) return text.ToString();
                if (b >= 32 && b <= 126) text.Append((char)b);
            }
            return null;
        }
        catch (Exception) { return null; } // busy, unplugged or not a UPS
    }

    // Control is locked unless the UPS identifies itself as Voltronic (QPI reply "(PI..").
    // Call only while holding Gate.
    static bool CanControl() => Exchange("QPI", null) is "(PI00" or "(PI01";

    const string Locked = "Control is locked for this UPS model (monitoring only)";

    static string flags = ""; // from the last status reply

    // The only commands that may change something. Anything else is refused.
    static bool IsAllowed(string c) => System.Text.RegularExpressions.Regex.IsMatch(c,
        @"^(Q|T|CT|PF|S02|P[ED][A-Z]|(HEL|HEH|PLV|PHV)\d{3}|(FREL|FREH|PSF|PGF)\d\d\.\d|BATN\d|BATGN\d\d)\z");

    // Commands that only read.
    static bool IsRead(string c) => c is "F" or "I" || (c.Length > 1 && c[0] == 'Q');

    // Some units answer QS instead of Q1, in the same format.
    static string? Status(string? com)
    {
        foreach (var command in new[] { "Q1", "QS" })
        {
            var reply = Exchange(command, com);
            if (reply != null && Parse(reply) != null) return reply;
        }
        return null;
    }

    public static void Send(string command)
    {
        lock (Gate)
        {
            if (!IsAllowed(command) || !CanControl()) throw new IOException(Locked);
            // A battery test on a weak or already used battery can drop the load.
            if (command == "T" && (flags.Length < 2 || flags[0] == '1' || flags[1] == '1'))
                throw new IOException("Battery test refused: UPS is on battery or the battery is low");
            // These commands have no reply, so only check that a UPS is there.
            var dev = Hid();
            if (dev != null)
            {
                using var s = dev.Open();
                s.WriteTimeout = 1500;
                var data = new byte[dev.GetMaxOutputReportLength()];
                Encoding.ASCII.GetBytes(command + "\r").CopyTo(data, 1);
                s.Write(data);
                return;
            }
            using var p = new SerialPort(port ?? throw new IOException("UPS not found"), 2400) { WriteTimeout = 1500, DtrEnable = true };
            p.Open();
            p.Write(command + "\r");
        }
    }

    public static string Query(string command)
    {
        lock (Gate)
        {
            if (!IsRead(command) && (!IsAllowed(command) || !CanControl())) return Locked;
            return Exchange(command, null) ?? "no reply";
        }
    }

    public static Dictionary<string, string>? Read()
    {
        lock (Gate)
        {
            var reply = Status(null);
            if (reply == null && Hid() == null && DateTime.UtcNow >= nextScan)
            {
                nextScan = DateTime.UtcNow.AddSeconds(15);
                port = null;
                nominal = watts = 0;
                foreach (var name in SerialPort.GetPortNames())
                {
                    var answer = Status(name);
                    if (answer == null) continue;
                    port = name;
                    reply = answer;
                    break;
                }
            }
            if (reply == null) { flags = ""; nominal = watts = 0; return null; } // re-read the rating after a swap
            if (nominal == 0) Rating(Exchange("F", null));
            var data = Parse(reply);
            flags = data?["flags"] ?? "";
            if (data != null) Extras(data);
            return data;
        }
    }

    // Extra Voltronic (PI01) readings for the phone's UPS tab. Read only.
    static readonly Dictionary<string, string> extra = new();
    static DateTime nextExtra, extraAt;

    // Warning names by QWS bit, from the Voltronic protocol (NUT lists them from 1; bits here start at 0).
    public static readonly Dictionary<int, string> WarningNames = new()
    {
        [0] = "Battery disconnected", [1] = "Neutral not connected", [2] = "Site fault", [3] = "Phase sequence incorrect",
        [5] = "Unstable input frequency", [6] = "Battery overcharged", [7] = "Battery low", [8] = "Overload", [9] = "Fan alarm",
        [10] = "EPO active", [11] = "Unable to turn on UPS", [12] = "Over temperature", [13] = "Charger fault",
        [14] = "Remote auto shutdown", [55] = "Replace battery", [57] = "Maintenance switch cover open", [61] = "EEPROM error"
    };

    static DateTime nextLoad, loadAt;
    static string? gsLoad;

    // QGS carries the real load. On the owner's unit in ECO, Q1 said 000 while QGS said 016 at 0.7 A.
    static void RealLoad(Dictionary<string, string> data)
    {
        if (DateTime.UtcNow >= nextLoad && CanControl())
        {
            nextLoad = DateTime.UtcNow.AddSeconds(2);
            var reply = Exchange("QGS", null);
            var gs = reply?.StartsWith('(') == true ? reply[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
            if (gs.Length >= 12 && int.TryParse(gs[5], out var load) && load is >= 0 and <= 200)
            {
                gsLoad = load + " %";
                loadAt = DateTime.UtcNow;
            }
        }
        if (gsLoad != null && DateTime.UtcNow - loadAt < TimeSpan.FromSeconds(6)) data["load"] = gsLoad;
    }

    static void Extras(Dictionary<string, string> data)
    {
        RealLoad(data);
        if (DateTime.UtcNow >= nextExtra && CanControl())
        {
            nextExtra = DateTime.UtcNow.AddSeconds(10);
            extraAt = DateTime.UtcNow;
            extra.Clear();
            var c = CultureInfo.InvariantCulture;
            string[] Words(string q) => Exchange(q, null) is { } r && r.StartsWith('(') && r != "(NAK"
                ? r[1..].Split(' ', StringSplitOptions.RemoveEmptyEntries) : Array.Empty<string>();
            void Number(string key, string text, string unit)
            {
                if (double.TryParse(text, NumberStyles.Float, c, out var v)) extra[key] = v.ToString("0.##", c) + " " + unit;
            }

            // (model VA powerfactor phases in-volts out-volts batteries volts-each
            var md = Words("QMD");
            if (md.Length >= 8)
            {
                extra["u_model"] = md[0].Trim('#');
                var va = md[1].Trim('#');
                extra["u_rating"] = va + " VA";
                if (int.TryParse(va, out var power) && int.TryParse(md[2], out var factor) && power > 0 && factor is > 0 and <= 100)
                {
                    watts = power * factor / 100; // better than volts x amps from F (704 W for an 800 W unit)
                    extra["u_rating"] += " / " + watts + " W";
                }
            }
            if (Words("QVFW") is [var firmware, ..]) extra["u_fw"] = firmware.Replace("VERFW:", "");

            // (volts amps battery-volts frequency
            if (Words("QRI") is [var ov, var oa, _, var of, ..]
                && double.TryParse(ov, NumberStyles.Float, c, out var volts) && double.TryParse(oa, NumberStyles.Float, c, out var amps)
                && double.TryParse(of, NumberStyles.Float, c, out var hz))
                extra["u_outrating"] = string.Create(c, $"{volts:0.#} V / {amps:0.#} A / {hz:0.#} Hz");
            if (Words("QID") is [var serial, ..] && serial.Trim('0', '#') != "") extra["u_serial"] = serial;
            // QFLAG "(E<enabled>D<disabled>": "a" is the buzzer.
            var options = Exchange("QFLAG", null);
            int split = options?.IndexOf('D') ?? -1;
            if (split >= 2 && options!.StartsWith("(E"))
            {
                if (options[2..split].Contains('a')) extra["u_beeper"] = "On";
                else if (options[(split + 1)..].Contains('a')) extra["u_beeper"] = "Off";
            }
            // (in-V in-Hz out-V out-Hz out-A load bus+ bus- battery+ battery- temp status
            var gs = Words("QGS");
            // QFS answers rubbish without a fault, so ask only when QGS bit 6 is set.
            if (gs.Length >= 12 && gs[11].Length == 12 && gs[11][5] == '1' && Words("QFS") is [var fault, ..] && fault != "OK")
                extra["u_fault"] = "Fault code " + fault;
            if (gs.Length >= 12)
            {
                Number("u_outfreq", gs[3], "Hz");
                Number("u_outamp", gs[4], "A");
                Number("u_bus", gs[6], "V");
            }
            var mode = Words("QMOD");
            if (mode.Length == 1)
                extra["u_mode"] = mode[0] switch
                {
                    "P" => "Starting up", "S" => "Standby", "Y" => "Bypass", "L" => "Line mode", "B" => "On battery",
                    "T" => "Battery test", "F" => "Fault", "E" => "ECO", "C" => "Converter", "D" => "Shutting down", _ => mode[0]
                };
            var warnings = Words("QWS");
            if (warnings.Length == 1)
            {
                var active = warnings[0].Select((bit, i) => bit == '1' ? WarningNames.GetValueOrDefault(i) ?? "Warning code " + i : null).Where(x => x != null).ToArray();
                extra["u_warn"] = active.Length == 0 ? "None" : string.Join(" / ", active);
            }
            // (volts batteries groups percent minutes
            var bv = Words("QBV");
            if (bv.Length >= 5)
            {
                Number("u_count", bv[1], "");
                Number("u_pct", bv[3], "%");
                Number("u_mins", bv[4], "min");
            }
        }
        if (DateTime.UtcNow - extraAt < TimeSpan.FromSeconds(30))
            foreach (var pair in extra) data[pair.Key] = pair.Value.Trim();
        var f = data["flags"];
        data["u_test"] = f[5] == '1' ? "On" : "Off";
        data["u_shutdown"] = f[6] == '1' ? "On" : "Off";
        if (!data.ContainsKey("u_beeper")) data["u_beeper"] = f[7] == '1' ? "On" : "Off";
    }

    // F reply: "#220.0 004 024.0 50.0" = output volts, amps, battery volts, frequency.
    static void Rating(string? reply)
    {
        var p = reply?.TrimStart('#').Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (p == null || p.Length < 3) return;
        var c = CultureInfo.InvariantCulture;
        if (!double.TryParse(p[0], NumberStyles.Float, c, out var v) || !double.TryParse(p[1], NumberStyles.Float, c, out var a)
            || !double.TryParse(p[2], NumberStyles.Float, c, out var b) || b < 12 || b > 480) return;
        nominal = b;
        watts = v * a * 0.8;
    }
}
