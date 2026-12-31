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
            return data;
        }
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
