using System.Globalization;
using System.Runtime.InteropServices.WindowsRuntime;
using Windows.Devices.Bluetooth;
using Windows.Devices.Bluetooth.Advertisement;
using Windows.Devices.Bluetooth.GenericAttributeProfile;

// JK02_32S or JBD (experimental) over PC Bluetooth. Sends ONLY read requests: JK 0x97 and 0x96, JBD 0x03 and 0x04.
static class BmsBle
{
    static Guid Id(string s) => Guid.Parse($"0000{s}-0000-1000-8000-00805f9b34fb");

    // Looks for devices nearby. Likely batteries (JK name or service FFE0, JBD name or service FF00) come
    // first, then the strongest signal.
    public static async Task<List<(ulong Address, string Name, bool Likely)>> Scan(
        IProgress<List<(ulong Address, string Name, bool Likely)>>? progress = null)
    {
        var found = new Dictionary<ulong, (string Name, bool Likely, short Signal)>();
        var watcher = new BluetoothLEAdvertisementWatcher { ScanningMode = BluetoothLEScanningMode.Active };
        watcher.Received += (_, e) =>
        {
            var name = e.Advertisement.LocalName;
            bool likely = name.StartsWith("JK", StringComparison.OrdinalIgnoreCase) || e.Advertisement.ServiceUuids.Contains(Id("ffe0")) ||
                name.StartsWith("JBD", StringComparison.OrdinalIgnoreCase) ||
                name.StartsWith("xiaoxiang", StringComparison.OrdinalIgnoreCase) || e.Advertisement.ServiceUuids.Contains(Id("ff00"));
            lock (found)
            {
                // A later packet may lack the name or the service: keep what was already seen.
                if (found.TryGetValue(e.BluetoothAddress, out var old))
                    (name, likely) = (name == "" ? old.Name : name, likely || old.Likely);
                found[e.BluetoothAddress] = (name, likely, e.RawSignalStrengthInDBm);
            }
        };
        List<(ulong Address, string Name, bool Likely)> Listed()
        {
            lock (found) return found.Where(x => x.Value.Likely || x.Value.Name != "")
                .OrderByDescending(x => x.Value.Likely).ThenByDescending(x => x.Value.Signal)
                .Select(x => (x.Key, x.Value.Name, x.Value.Likely)).ToList();
        }
        watcher.Start();
        for (int i = 0; i < 6; i++) // the list fills while searching, as on the phone
        {
            await Task.Delay(1000);
            progress?.Report(Listed());
        }
        watcher.Stop();
        return Listed();
    }

    // Connects, waits for one cell frame, disconnects. Returns null if nothing valid arrived.
    public static async Task<Dictionary<string, string>?> ReadOnce(ulong address)
    {
        using var device = await BluetoothLEDevice.FromBluetoothAddressAsync(address);
        if (device == null) return null;
        var services = await device.GetGattServicesForUuidAsync(Id("ffe0"), BluetoothCacheMode.Uncached);
        if (services.Services.Count == 0) return await ReadJbd(device);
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

    static async Task<Dictionary<string, string>?> ReadJbd(BluetoothLEDevice device)
    {
        var services = await device.GetGattServicesForUuidAsync(Id("ff00"), BluetoothCacheMode.Uncached);
        if (services.Services.Count == 0) return null;
        using var service = services.Services[0];
        var receive = await service.GetCharacteristicsForUuidAsync(Id("ff01"));
        var send = await service.GetCharacteristicsForUuidAsync(Id("ff02"));
        var notify = receive.Characteristics.FirstOrDefault();
        var write = send.Characteristics.FirstOrDefault();
        if (notify == null || write == null) return null;

        var buffer = new List<byte>();
        var pack = new TaskCompletionSource<byte[]>();
        var cells = new TaskCompletionSource<byte[]>();
        notify.ValueChanged += (_, e) =>
        {
            lock (buffer)
            {
                buffer.AddRange(e.CharacteristicValue.ToArray());
                while (Jbd.Take(buffer) is { } f)
                {
                    if (Jbd.Data(f) is not { } data) continue;
                    if (f[1] == 3) pack.TrySetResult(data);
                    else if (f[1] == 4) cells.TrySetResult(data);
                }
            }
        };
        await notify.WriteClientCharacteristicConfigurationDescriptorAsync(GattClientCharacteristicConfigurationDescriptorValue.Notify);
        var option = write.CharacteristicProperties.HasFlag(GattCharacteristicProperties.WriteWithoutResponse)
            ? GattWriteOption.WriteWithoutResponse : GattWriteOption.WriteWithResponse;
        async Task<byte[]?> Ask(byte[] request, TaskCompletionSource<byte[]> reply)
        {
            await write.WriteValueAsync(request.AsBuffer(), option);
            return await Task.WhenAny(reply.Task, Task.Delay(4000)) == reply.Task ? reply.Task.Result : null;
        }
        var first = await Ask(Jbd.ReadPack, pack);
        if (first == null) return null;
        var second = await Ask(Jbd.ReadCells, cells);
        return second == null ? null : Jbd.Readings(first, second);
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
        ("s_soc100", 30, 1000, " V"),
        ("s_soc0", 34, 1000, " V"),
        ("s_rcv", 38, 1000, " V"),
        ("s_chgdelay", 54, 1, " s"),
        ("s_chgrec", 58, 1, " s"),
        ("s_disdelay", 66, 1, " s"),
        ("s_disrec", 70, 1, " s"),
        ("s_scprec", 74, 1, " s"),
        ("s_cotr", 86, 10, " °C"),
        ("s_dotr", 94, 10, " °C"),
        ("s_cutr", 102, 10, " °C"),
        ("s_motr", 110, 10, " °C"),
        ("s_swchg", 118, 1, ""),
        ("s_swdis", 122, 1, ""),
        ("s_swbal", 126, 1, ""),
        ("s_capset", 130, 1000, " Ah"),
        ("s_scpdelay", 134, 1, " µs"),
    };

    static void Settings(Dictionary<string, string> d, byte[] f)
    {
        foreach (var (key, at, divide, unit) in SettingsMap)
            d[key] = (BitConverter.ToInt32(f, at) / (double)divide).ToString("0.###", CultureInfo.InvariantCulture) + unit;
        d["s_sleepv"] = (BitConverter.ToInt32(f, 6) / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " V";
        d["s_rfv"] = (BitConverter.ToInt32(f, 42) / 1000.0).ToString("0.###", CultureInfo.InvariantCulture) + " V";
        d["s_dutp"] = (sbyte)f[296] + " °C";
        d["s_dutpr"] = (sbyte)f[297] + " °C";
        d["s_addr"] = f[270].ToString();
        d["s_precharge"] = f[274] + " s";
        d["s_heaton"] = (sbyte)f[284] + " °C";
        d["s_heatoff"] = (sbyte)f[285] + " °C";
        d["s_sleeph"] = f[286] + " h";
        foreach (var key in new[] { "s_swchg", "s_swdis", "s_swbal" })
            d[key] = d[key] == "0" ? "Off" : "On";
        int bits = BitConverter.ToUInt16(f, 282);
        foreach (var (key, bit) in new[] { ("s_heat", 0), ("s_notemp", 1), ("s_lcd", 4), ("s_spchg", 5), ("s_sleep", 6), ("s_store", 8), ("s_float", 9) })
            d[key] = (bits & (1 << bit)) != 0 ? "On" : "Off";
        for (int i = 0; i < Math.Min((int)f[114], 32); i++) d["s_wr" + (i + 1)] = BitConverter.ToInt32(f, 142 + i * 4) + " mΩ";
    }

    // Only model and versions: this frame also holds passwords, which are never read.
    static void Info(Dictionary<string, string> d, byte[] f)
    {
        string Text(int at, int length) => new(System.Text.Encoding.ASCII.GetString(f, at, length).TakeWhile(x => x >= ' ').ToArray());
        d["i_model"] = Text(6, 16);
        d["i_hw"] = Text(22, 8);
        d["i_sw"] = Text(30, 8);
        var up = TimeSpan.FromSeconds(BitConverter.ToUInt32(f, 38));
        d["i_uptime"] = $"{up.Days} d {up.Hours} h";
        d["i_poweron"] = BitConverter.ToUInt32(f, 42).ToString();
        d["i_date"] = Text(78, 8);
        d["i_serial"] = Text(86, 16);
        d["i_uart1"] = f[184].ToString();
        d["i_can"] = f[185].ToString();
        d["i_lcdtrig"] = f[234].ToString();
        d["i_lcdon"] = BitConverter.ToUInt32(f, 238).ToString();
        d["i_lcdoff"] = BitConverter.ToUInt32(f, 242).ToString();
        d["i_period"] = BitConverter.ToUInt32(f, 262) + " s";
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
