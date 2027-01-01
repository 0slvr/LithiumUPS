package app.lithiumups

import java.util.Locale

// JBD / Xiaoxiang BMS, experimental: not tried on a real unit. Read only.
object Jbd {
    // DD A5 = read. 03 is the pack summary, 04 the cell voltages.
    val readPack = request(0x03)
    val readCells = request(0x04)

    private fun request(register: Int): ByteArray {
        val sum = 0x10000 - register
        return byteArrayOf(0xDD.toByte(), 0xA5.toByte(), register.toByte(), 0, (sum shr 8).toByte(), sum.toByte(), 0x77)
    }

    private fun u8(b: ByteArray, at: Int) = b[at].toInt() and 0xFF
    private fun u16(b: ByteArray, at: Int) = (u8(b, at) shl 8) or u8(b, at + 1)

    // Takes DD register status length data checksum 77. Returns the data, or null when damaged.
    fun data(f: ByteArray): ByteArray? {
        if (f.size < 7 || f[0] != 0xDD.toByte() || f.last() != 0x77.toByte() || u8(f, 2) != 0) return null
        val n = u8(f, 3)
        if (f.size != n + 7) return null
        val sum = (2 until 4 + n).sumOf { u8(f, it) }
        return if (((0x10000 - sum) and 0xFFFF) == u16(f, 4 + n)) f.copyOfRange(4, 4 + n) else null
    }

    fun cells(d: ByteArray) = List(d.size / 2) { u16(d, it * 2) / 1000.0 }

    // errors: 0 = no protection active. JBD bits differ from JK, so they are not passed through.
    fun pack(d: ByteArray, cells: List<Double>): Bms? {
        if (d.size < 23 || d.size < 23 + u8(d, 22) * 2) return null
        val temps = List(u8(d, 22)) { (u16(d, 23 + it * 2) - 2731) / 10.0 }
        if (temps.isEmpty() || cells.isEmpty()) return null // no invented values
        return Bms(u8(d, 19), u16(d, 0) / 100.0, u16(d, 2).toShort() / 100.0,
            cells.max() - cells.min(), temps.max(), u16(d, 4) / 100.0, if (u16(d, 16) != 0) 1 else 0)
    }

    private val protections = listOf("Cell overvoltage", "Cell undervoltage", "Pack overvoltage", "Pack undervoltage",
        "Charge overtemperature", "Charge undertemperature", "Discharge overtemperature", "Discharge low temperature",
        "Charge overcurrent", "Discharge overcurrent", "Short circuit", "Front-end chip error", "MOSFETs locked by software")

    fun alarms(d: ByteArray) = protections.filterIndexed { i, _ -> u16(d, 16) and (1 shl i) != 0 }

    fun cellText(cells: List<Double>) = cells.mapIndexed { i, v -> "x_cell${i + 1}" to "%.3f V".format(Locale.US, v) }.toMap()
}
