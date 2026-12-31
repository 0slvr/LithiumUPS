package app.lithiumups

import android.bluetooth.*
import android.content.Context
import android.os.Handler
import android.os.Looper
import java.io.ByteArrayOutputStream
import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Locale
import java.util.UUID

data class Bms(val soc: Int, val volt: Double, val amp: Double, val diff: Double, val temp: Double,
               val remaining: Double, val errors: Int, val time: Long = System.currentTimeMillis())

object BmsState {
    @Volatile var data: Bms? = null
    @Volatile var status = "المراقبة متوقفة"
    @Volatile var pc = ""
}

// JK02_32S over BLE. Sends ONLY the two read requests (0x97 device info, 0x96 cell stream).
@Suppress("DEPRECATION", "MissingPermission")
class BmsReader(private val context: Context, private val mac: String, private val onData: (Bms) -> Unit) {
    private val handler = Handler(Looper.getMainLooper())
    private var gatt: BluetoothGatt? = null
    private var write: BluetoothGattCharacteristic? = null
    private val frame = ByteArrayOutputStream()
    private var last = 0L
    @Volatile private var active = true

    private val watchdog = object : Runnable {
        override fun run() {
            if (!active) return
            if (System.currentTimeMillis() - last > 20000) connect()
            handler.postDelayed(this, 10000)
        }
    }

    fun start() { handler.post(watchdog) }
    fun stop() { active = false; handler.removeCallbacksAndMessages(null); gatt?.close() }

    private fun connect() {
        try {
            BmsState.status = "يتصل بالبطارية…"
            gatt?.close()
            frame.reset()
            last = System.currentTimeMillis()
            val adapter = context.getSystemService(BluetoothManager::class.java).adapter
            gatt = adapter.getRemoteDevice(mac).connectGatt(context, false, callback, BluetoothDevice.TRANSPORT_LE)
        } catch (e: Exception) { gatt = null; BmsState.status = "خطأ: ${e.message}" }
    }

    private fun request(command: Int) {
        val c = write ?: return
        val b = ByteArray(20)
        byteArrayOf(0xAA.toByte(), 0x55, 0x90.toByte(), 0xEB.toByte(), command.toByte()).copyInto(b)
        b[19] = b.take(19).sumOf { it.toInt() }.toByte()
        c.value = b
        gatt?.writeCharacteristic(c)
    }

    private val callback = object : BluetoothGattCallback() {
        override fun onConnectionStateChange(g: BluetoothGatt, status: Int, state: Int) {
            if (state == BluetoothProfile.STATE_CONNECTED) { BmsState.status = "متصل، ينتظر البيانات"; g.requestMtu(517) }
            else BmsState.status = "ما اتصل أو انقطع (كود $status). سد تطبيق JK"
        }
        override fun onMtuChanged(g: BluetoothGatt, mtu: Int, status: Int) { g.discoverServices() }
        override fun onServicesDiscovered(g: BluetoothGatt, status: Int) {
            val all = g.getService(uuid("ffe0"))?.characteristics?.filter { it.uuid == uuid("ffe1") } ?: run { BmsState.status = "الجهاز ما بيه خدمة JK"; return }
            val notify = all.firstOrNull { it.properties and BluetoothGattCharacteristic.PROPERTY_NOTIFY != 0 } ?: return
            write = all.firstOrNull { it.properties and 0x0C != 0 }
            g.setCharacteristicNotification(notify, true)
            val d = notify.getDescriptor(uuid("2902")) ?: return
            d.value = BluetoothGattDescriptor.ENABLE_NOTIFICATION_VALUE
            g.writeDescriptor(d)
        }
        override fun onDescriptorWrite(g: BluetoothGatt, d: BluetoothGattDescriptor, status: Int) {
            handler.postDelayed({ request(0x97) }, 300)
            handler.postDelayed({ request(0x96) }, 1300)
        }
        override fun onCharacteristicChanged(g: BluetoothGatt, c: BluetoothGattCharacteristic) {
            val part = c.value ?: return
            if (part.size >= 4 && part[0] == 0x55.toByte() && part[1] == 0xAA.toByte() &&
                part[2] == 0xEB.toByte() && part[3] == 0x90.toByte()) frame.reset()
            frame.write(part)
            if (frame.size() < 300) return
            parse(frame.toByteArray())
            frame.reset()
        }
    }

    private fun parse(f: ByteArray) {
        if (f[0] != 0x55.toByte() || f[4] != 2.toByte()) return
        if (f.take(299).sumOf { it.toInt() }.toByte() != f[299]) return
        val b = ByteBuffer.wrap(f).order(ByteOrder.LITTLE_ENDIAN)
        last = System.currentTimeMillis()
        BmsState.status = "البطارية متصلة"
        onData(Bms(f[173].toInt() and 0xFF, b.getInt(150) / 1000.0, b.getInt(158) / 1000.0,
            (b.getShort(76).toInt() and 0xFFFF) / 1000.0,
            maxOf(b.getShort(162).toInt(), b.getShort(164).toInt()) / 10.0,
            b.getInt(174) / 1000.0, b.getInt(166)))
    }

    private fun uuid(s: String) = UUID.fromString("0000$s-0000-1000-8000-00805f9b34fb")
}

fun Bms.query(pin: String) = String.format(Locale.US,
    "soc=%d&v=%.2f&a=%.2f&d=%.3f&t=%.1f&r=%.1f&pin=%s", soc, volt, amp, diff, temp, remaining, pin)
