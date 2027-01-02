package app.lithiumups

import android.bluetooth.*
import android.bluetooth.le.ScanCallback
import android.bluetooth.le.ScanResult
import android.content.Context
import android.os.Handler
import android.os.Looper
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Locale
import java.util.UUID

data class Bms(val soc: Int, val volt: Double, val amp: Double, val diff: Double, val temp: Double,
               val remaining: Double, val errors: Int, val time: Long = System.currentTimeMillis()) {
    // bit 4 = full, bit 19 = password reminder: not faults
    val fault get() = errors and ((1 shl 4) or (1 shl 19)).inv() != 0
}

object BmsState {
    @Volatile var data: Bms? = null
    @Volatile var status = "Monitoring stopped"
    @Volatile var pc = ""
    @Volatile var cells = emptyMap<String, String>()
    @Volatile var settings = emptyMap<String, String>()
    @Volatile var info = emptyMap<String, String>()
}

// JK02_32S or JBD (experimental) over BLE. Sends ONLY read requests: JK 0x97 and 0x96, JBD 0x03 and 0x04.
@Suppress("DEPRECATION", "MissingPermission")
class BmsReader(private val context: Context, private val saved: String, private val onData: (Bms) -> Unit) {
    private val handler = Handler(Looper.getMainLooper())
    private var gatt: BluetoothGatt? = null
    private var write: BluetoothGattCharacteristic? = null
    private val frame = ByteArrayOutputStream()
    private var last = 0L
    private var mac = saved
    private var scanning = false
    private var jbd = false
    private var pack: ByteArray? = null
    private val poll = Runnable { send(Jbd.readPack) }
    private val failed = mutableSetOf<String>()

    private val adapter get() = context.getSystemService(BluetoothManager::class.java).adapter

    // Finds a battery (JK name or service FFE0, JBD name or service FF00) when no address is saved.
    private val scanCallback: ScanCallback = object : ScanCallback() {
        override fun onScanResult(type: Int, result: ScanResult) {
            val name = result.scanRecord?.deviceName ?: ""
            val jk = name.startsWith("JK", true) || result.scanRecord?.serviceUuids?.any { it.uuid == uuid("ffe0") || it.uuid == uuid("ff00") } == true ||
                name.startsWith("JBD", true) || name.startsWith("xiaoxiang", true)
            if (!active || !scanning || !jk || result.device.address in failed) return
            stopScan()
            mac = result.device.address
            connect()
        }
    }

    private fun search() {
        try {
            stopScan()
            gatt?.close()
            gatt = null
            last = System.currentTimeMillis()
            val scanner = adapter.bluetoothLeScanner ?: run { BmsState.status = "Turn Bluetooth on"; return }
            scanner.startScan(scanCallback)
            scanning = true
            BmsState.status = if (searches++ == 0) "Searching for the battery…" else "Battery not found. Keep it near and close the JK app."
        } catch (e: Exception) { step("Search failed: ${e.message}") }
    }

    private fun stopScan() {
        if (!scanning) return
        scanning = false
        try { adapter.bluetoothLeScanner?.stopScan(scanCallback) } catch (e: Exception) {}
    }
    @Volatile private var active = true
    private var stage = ""
    private var searches = 0
    private var bytes = 0

    private fun step(text: String) { stage = text; BmsState.status = text }

    private val watchdog = object : Runnable {
        override fun run() {
            if (!active) return
            if (System.currentTimeMillis() - last > 20000) {
                // A found device that never sent data was the wrong one: search again.
                if (saved.isEmpty() && mac.isNotEmpty() && BmsState.data == null) { failed.add(mac); mac = "" }
                else if (saved.isEmpty() && mac.isEmpty()) failed.clear()
                if (mac.isEmpty()) search() else connect()
            }
            handler.postDelayed(this, 10000)
        }
    }

    fun start() { handler.post(watchdog) }
    fun stop() { active = false; handler.removeCallbacksAndMessages(null); stopScan(); gatt?.close() }

    private fun connect() {
        searches = 0
        try {
            BmsState.status = if (stage.isEmpty()) "Connecting to battery…"
                else "Reconnecting… last stopped at: $stage ($bytes bytes received)"
            bytes = 0
            gatt?.close()
            frame.reset()
            handler.removeCallbacks(poll)
            pack = null
            last = System.currentTimeMillis()
            gatt = adapter.getRemoteDevice(mac).connectGatt(context, false, callback, BluetoothDevice.TRANSPORT_LE)
        } catch (e: Exception) { gatt = null; step("Error: ${e.message}") }
    }

    private fun send(bytesOut: ByteArray) {
        val c = write ?: return
        c.value = bytesOut
        if (gatt?.writeCharacteristic(c) != true) step("Read request not sent")
    }

    private fun request(command: Int) {
        val c = write ?: return
        val b = ByteArray(20)
        byteArrayOf(0xAA.toByte(), 0x55, 0x90.toByte(), 0xEB.toByte(), command.toByte()).copyInto(b)
        b[19] = b.take(19).sumOf { it.toInt() }.toByte()
        c.value = b
        if (gatt?.writeCharacteristic(c) != true) step("Read request not sent")
        else if (bytes == 0) step("Request sent, no reply")
    }

    private val callback = object : BluetoothGattCallback() {
        override fun onConnectionStateChange(g: BluetoothGatt, status: Int, state: Int) {
            if (state == BluetoothProfile.STATE_CONNECTED) { step("Connected, waiting for services"); g.requestMtu(517) }
            else step("Not connected (code $status). Close the JK app")
        }
        override fun onMtuChanged(g: BluetoothGatt, mtu: Int, status: Int) { g.discoverServices() }
        override fun onServicesDiscovered(g: BluetoothGatt, status: Int) {
            val service = g.getService(uuid("ff00"))
            jbd = g.getService(uuid("ffe0")) == null && service != null
            if (jbd) {
                write = service?.getCharacteristic(uuid("ff02"))
                val notify = service?.getCharacteristic(uuid("ff01")) ?: run { step("No receive channel"); return }
                enable(g, notify)
                return
            }
            val all = g.getService(uuid("ffe0"))?.characteristics?.filter { it.uuid == uuid("ffe1") } ?: run { step("Device has no JK service"); return }
            val notify = all.firstOrNull { it.properties and BluetoothGattCharacteristic.PROPERTY_NOTIFY != 0 } ?: run { step("No receive channel"); return }
            write = all.firstOrNull { it.properties and 0x0C != 0 }
            enable(g, notify)
        }
        private fun enable(g: BluetoothGatt, notify: BluetoothGattCharacteristic) {
            g.setCharacteristicNotification(notify, true)
            val d = notify.getDescriptor(uuid("2902")) ?: run { step("No notification descriptor (2902)"); return }
            d.value = BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE
            if (!g.writeDescriptor(d)) step("Could not enable receiving")
        }
        override fun onDescriptorWrite(g: BluetoothGatt, d: BluetoothGattDescriptor, status: Int) {
            if (jbd) { handler.postDelayed(poll, 300); return }
            handler.postDelayed({ request(0x97) }, 300)
            handler.postDelayed({ request(0x96) }, 1300)
        }
        override fun onCharacteristicChanged(g: BluetoothGatt, c: BluetoothGattCharacteristic) {
            val part = c.value ?: return
            bytes += part.size
            frame.write(part)
            if (jbd) drainJbd() else drain()
        }
    }

    // Finds the 55 AA EB 90 header anywhere in the buffer, not only at the start of a packet.
    private fun drain() {
        var data = frame.toByteArray()
        while (true) {
            val start = (0..data.size - 4).firstOrNull {
                data[it] == 0x55.toByte() && data[it + 1] == 0xAA.toByte() &&
                    data[it + 2] == 0xEB.toByte() && data[it + 3] == 0x90.toByte()
            }
            if (start == null) { data = data.takeLast(3).toByteArray(); break }
            data = data.copyOfRange(start, data.size)
            if (data.size < 300) break
            parse(data.copyOf(300))
            data = data.copyOfRange(300, data.size)
        }
        frame.reset()
        frame.write(data)
    }

    // JBD replies come in small pieces: DD register status length data checksum 77.
    private fun drainJbd() {
        var data = frame.toByteArray()
        while (true) {
            val start = data.indexOf(0xDD.toByte())
            if (start < 0) { data = ByteArray(0); break }
            data = data.copyOfRange(start, data.size)
            if (data.size < 4) break
            val size = (data[3].toInt() and 0xFF) + 7
            if (data.size < size) break
            parseJbd(data.copyOf(size))
            data = data.copyOfRange(size, data.size)
        }
        frame.reset()
        frame.write(data)
    }

    private fun parseJbd(f: ByteArray) {
        val d = Jbd.data(f) ?: run { step("Data received but checksum failed"); return }
        if (f[1] == 3.toByte()) { pack = d; send(Jbd.readCells); return }
        if (f[1] != 4.toByte()) return
        val p = pack ?: return
        pack = null
        val cells = Jbd.cells(d)
        val b = Jbd.pack(p, cells) ?: run { step("Incomplete battery data"); return }
        BmsState.settings = emptyMap()
        BmsState.info = emptyMap()
        BmsState.cells = Jbd.cellText(cells) + ("x_alarms" to Jbd.alarms(p).joinToString(" / ").ifEmpty { "None" })
        connected()
        onData(b)
        handler.removeCallbacks(poll)
        handler.postDelayed(poll, 2000)
    }

    private fun connected() {
        last = System.currentTimeMillis()
        step("Battery connected")
        if (saved.isEmpty()) context.getSharedPreferences("MainActivity", Context.MODE_PRIVATE).edit().putString("mac", mac).apply()
    }

    private fun parse(f: ByteArray) {
        if (f[4] != 1.toByte() && f[4] != 2.toByte() && f[4] != 3.toByte()) return
        if (f.take(299).sumOf { it.toInt() }.toByte() != f[299]) { step("Data received but checksum failed"); return }
        if (f[4] == 1.toByte()) { BmsState.settings = JkFields.settings(f); return }
        if (f[4] == 3.toByte()) { BmsState.info = JkFields.info(f); return }
        BmsState.cells = JkFields.cells(f)
        val b = ByteBuffer.wrap(f).order(ByteOrder.LITTLE_ENDIAN)
        connected()
        onData(Bms(f[173].toInt() and 0xFF, b.getInt(150) / 1000.0, b.getInt(158) / 1000.0,
            (b.getShort(76).toInt() and 0xFFFF) / 1000.0,
            maxOf(b.getShort(162).toInt(), b.getShort(164).toInt()) / 10.0,
            b.getInt(174) / 1000.0, b.getInt(166)))
    }

    private fun uuid(s: String) = UUID.fromString("0000$s-0000-1000-8000-00805f9b34fb")
}

fun Bms.query(pin: String) = String.format(Locale.US,
    "soc=%d&v=%.2f&a=%.2f&d=%.3f&t=%.1f&r=%.1f&e=%d&pin=%s", soc, volt, amp, diff, temp, remaining, if (fault) 1 else 0, pin)
