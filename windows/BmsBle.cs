using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

// JK02_32S over PC Bluetooth. Sends ONLY the two read requests (0x97, 0x96).
static class BmsBle
{
    static Guid Id(string s) => Guid.Parse($"0000{s}-0000-1000-8000-00805f9b34fb");

    // Looks for JK batteries nearby (name "JK..." or service FFE0), strongest signal first.
    public static async Task<List<ulong>> Scan()
    {
        var found = new Dictionary<ulong, short>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) =>
        {
            if (e.Advertisement.LocalName.StartsWith("JK", StringComparison.OrdinalIgnoreCase) || e.Advertisement.ServiceUuids.Contains(Id("ffe0")))
                lock (found) found[e.BluetoothAddress] = e.RawSignalStrengthInDBm;
        };
        watcher.Start();
        await Task.Delay(6000);
        watcher.Stop();
        lock (found) return found.OrderByDescending(x => x.Value).Select(x => x.Key).ToList();
    }

    // Connects, waits for one cell frame, disconnects. Returns null if nothing valid arrived.
    public static async Task<Dictionary<string, string>?> ReadOnce(ulong address)
    {
        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
        if (device == null) return null;
        var services = await device.GetGattServicesForUuidAsync(Id("ffe0"), BluetoothCacheMode.Uncached);
        if (services.Services.Count == 0) return null;
        using var service = services.Services[0];
        var found = await service.GetCharacteristicsForUuidAsync(Id("ffe1"));
        var notify = found.Characteristics.FirstOrDefault(x => x.CharacteristicProperties.HasFlag(GattCharacteristicProperties.Notify));
        var write = found.Characteristics.FirstOrDefault(x =>
            (x.CharacteristicProperties & (GattCharacteristicProperties.Write | GattCharacteristicProperties.WriteWithoutResponse)) != 0);
        if (notify == null || write == null) return null;

        var buffer = new List<byte>();
        var extra = new Dictionary<string, string>(); // device info and settings frames
        var done = new TaskCompletionSource<Dictionary<string, string>>();
        notify.ValueChanged += (_, e) =>
        {
            lock (buffer)
            {
                buffer.AddRange(e.CharacteristicValue.ToArray());
                while (buffer.Count >= 4)
                {
                    if (buffer[0] != 0x55 || buffer[1] != 0xAA || buffer[2] != 0xEB || buffer[3] != 0x90) { buffer.RemoveAt(0); continue; }
                    if (buffer.Count < 300) break;
                    var f = buffer.GetRange(0, 300).ToArray();
                    buffer.RemoveRange(0, 300);
                    if ((byte)f.Take(299).Sum(x => x) != f[299]) continue;
                    if (f[4] == 1) Settings(extra, f);
                    else if (f[4] == 3) Info(extra, f);
                    else if (f[4] == 2)
                    {
                        var all = Parse(f);
                        foreach (var x in extra) all[x.Key] = x.Value;
                        done.TrySetResult(all);
                    }
                }
            }
        };
        await notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
        foreach (byte command in new byte[] { 0x97, 0x96 })
        {
            var b = new byte[20];
            new byte[] { 0xAA, 0x55, 0x90, 0xEB, command }.CopyTo(b, 0);
            b[19] = (byte)b.Take(19).Sum(x => x);
            var option = write.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
                ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse;
            await write.WriteValueAsync(b.AsBuffer(), option);
            await Task.Delay(1000);
        }
        return await Task.WhenAny(done.Task, Task.Delay(8000)) == done.Task ? done.Task.Result : null;
    }

    static readonly (string Key, int At, int Divide, string Unit)[] SettingsMap =
    {
        ("s_uvp", 10, 1000, " V"),
        ("s_uvpr", 14, 1000, " V"),
        ("s_ovp", 18, 1000, " V"),
        ("s_ovpr", 22, 1000, " V"),
        ("s_baltrig", 26, 1000, " V"),
        ("s_off", 46, 1000, " V"),
        ("s_chg", 50, 1000, " A"),
        ("s_dis", 62, 1000, " A"),
        ("s_bal", 78, 1000, " A"),
        ("s_cot", 82, 10, " °C"),
        ("s_dot", 90, 10, " °C"),
        ("s_cut", 98, 10, " °C"),
        ("s_mot", 106, 10, " °C"),
        ("s_cells", 114, 1, ""),
        ("s_start", 138, 1000, " V"),
    };

    static void Settings(Dictionary<string, string> d, byte[] f)
    {
        foreach (var (key, at, divide, unit) in SettingsMap)
            d[key] = (BitConverter.ToInt32(f, at) / (double)divide).ToString("0.###", CultureInfo.InvariantCulture) + unit;
    }

    // Only model and versions: this frame also holds passwords, which are never read.
    static void Info(Dictionary<string, string> d, byte[] f)
    {
        string Text(int at, int length) => new(System.Text.Encoding.ASCII.GetString(f, at, length).TakeWhile(x => x >= ' ').ToArray());
        d["i_model"] = Text(6, 16);
        d["i_hw"] = Text(22, 8);
        d["i_sw"] = Text(30, 8);
    }

    static Dictionary<string, string> Parse(byte[] f)
    {
        var c = CultureInfo.InvariantCulture;
        var d = new Dictionary<string, string>
        {
            ["bsoc"] = f[173] + " %",
            ["bvolt"] = (BitConverter.ToInt32(f, 150) / 1000.0).ToString("0.00", c) + " V",
            ["bcur"] = (BitConverter.ToInt32(f, 158) / 1000.0).ToString("0.00", c) + " A",
            ["bdiff"] = (BitConverter.ToUInt16(f, 76) / 1000.0).ToString("0.000", c) + " V",
            ["btemp"] = (Math.Max(BitConverter.ToInt16(f, 162), BitConverter.ToInt16(f, 164)) / 10.0).ToString("0.0", c) + " °C",
            ["brem"] = (BitConverter.ToInt32(f, 174) / 1000.0).ToString("0.0", c) + " Ah",
            // bit 4 = full, bit 19 = password reminder: not faults
            ["berr"] = (BitConverter.ToInt32(f, 166) & ~((1 << 4) | (1 << 19))) != 0 ? "1" : "0"
        };
        AdvancedForm.AddBms(d, f);
        return d;
    }
}
