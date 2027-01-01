using System.Globalization;

// JBD / Xiaoxiang frames, experimental. Same decoding as the phone's Jbd.kt. Read only.
static class Jbd
{
    // DD A5 = read. 03 is the pack summary, 04 the cell voltages.
    public static readonly byte[] ReadPack = { 0xDD, 0xA5, 0x03, 0x00, 0xFF, 0xFD, 0x77 };
    public static readonly byte[] ReadCells = { 0xDD, 0xA5, 0x04, 0x00, 0xFF, 0xFC, 0x77 };

    static readonly string[] Protections =
    {
        "Cell overvoltage", "Cell undervoltage", "Pack overvoltage", "Pack undervoltage",
        "Charge overtemperature", "Charge undertemperature", "Discharge overtemperature", "Discharge low temperature",
        "Charge overcurrent", "Discharge overcurrent", "Short circuit", "Front-end chip error", "MOSFETs locked by software"
    };

    static int U16(byte[] b, int at) => b[at] << 8 | b[at + 1];

    // Takes the next whole reply out of the buffer. Null while more pieces are needed.
    public static byte[]? Take(List<byte> buffer)
    {
        while (buffer.Count > 0 && buffer[0] != 0xDD) buffer.RemoveAt(0);
        if (buffer.Count < 4 || buffer.Count < buffer[3] + 7) return null;
        var f = buffer.GetRange(0, buffer[3] + 7).ToArray();
        buffer.RemoveRange(0, f.Length);
        return f;
    }

    // The data part of a reply, or null when damaged.
    public static byte[]? Data(byte[] f)
    {
        if (f.Length < 7 || f[0] != 0xDD || f[^1] != 0x77 || f[2] != 0 || f.Length != f[3] + 7) return null;
        int n = f[3], sum = 0;
        for (int i = 2; i < 4 + n; i++) sum += f[i];
        return ((0x10000 - sum) & 0xFFFF) == U16(f, 4 + n) ? f[4..(4 + n)] : null;
    }

    // Null when something is missing: nothing is made up.
    public static Dictionary<string, string>? Readings(byte[] pack, byte[] cellData)
    {
        if (pack.Length < 23 || pack.Length < 23 + pack[22] * 2 || pack[22] == 0 || cellData.Length < 2) return null;
        var cells = Enumerable.Range(0, cellData.Length / 2).Select(i => U16(cellData, i * 2) / 1000.0).ToArray();
        var temp = Enumerable.Range(0, pack[22]).Max(i => (U16(pack, 23 + i * 2) - 2731) / 10.0);
        var c = CultureInfo.InvariantCulture;
        var alarms = string.Join(" / ", Protections.Where((_, i) => (U16(pack, 16) & 1 << i) != 0));
        var d = new Dictionary<string, string>
        {
            ["bsoc"] = pack[19] + " %",
            ["bvolt"] = (U16(pack, 0) / 100.0).ToString("0.00", c) + " V",
            ["bcur"] = ((short)U16(pack, 2) / 100.0).ToString("0.00", c) + " A",
            ["bdiff"] = (cells.Max() - cells.Min()).ToString("0.000", c) + " V",
            ["btemp"] = temp.ToString("0.0", c) + " °C",
            ["brem"] = (U16(pack, 4) / 100.0).ToString("0.0", c) + " Ah",
            ["berr"] = U16(pack, 16) != 0 ? "1" : "0",
            ["x_alarms"] = alarms == "" ? "None" : alarms
        };
        for (int i = 0; i < cells.Length; i++) d["x_cell" + (i + 1)] = cells[i].ToString("0.000", c) + " V";
        return d;
    }
}
