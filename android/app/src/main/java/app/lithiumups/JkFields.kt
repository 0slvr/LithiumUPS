package app.lithiumups

import java.nio.ByteBuffer
import java.nio.ByteOrder
import java.util.Locale

// Every value shown from the JK02_32S frames. Read only: nothing is ever written to the BMS.
// Keys match the PC's, so one list on the phone shows either source.
object JkFields {
    private class Setting(val key: String, val at: Int, val divide: Int, val unit: String)

    private val map = listOf(
        Setting("s_uvp", 10, 1000, " V"),
        Setting("s_uvpr", 14, 1000, " V"),
        Setting("s_ovp", 18, 1000, " V"),
        Setting("s_ovpr", 22, 1000, " V"),
        Setting("s_baltrig", 26, 1000, " V"),
        Setting("s_off", 46, 1000, " V"),
        Setting("s_chg", 50, 1000, " A"),
        Setting("s_dis", 62, 1000, " A"),
        Setting("s_bal", 78, 1000, " A"),
        Setting("s_cot", 82, 10, " °C"),
        Setting("s_dot", 90, 10, " °C"),
        Setting("s_cut", 98, 10, " °C"),
        Setting("s_mot", 106, 10, " °C"),
        Setting("s_cells", 114, 1, ""),
        Setting("s_start", 138, 1000, " V"),
        Setting("s_soc100", 30, 1000, " V"),
        Setting("s_soc0", 34, 1000, " V"),
        Setting("s_rcv", 38, 1000, " V"),
        Setting("s_chgdelay", 54, 1, " s"),
        Setting("s_chgrec", 58, 1, " s"),
        Setting("s_disdelay", 66, 1, " s"),
        Setting("s_disrec", 70, 1, " s"),
        Setting("s_scprec", 74, 1, " s"),
        Setting("s_cotr", 86, 10, " °C"),
        Setting("s_dotr", 94, 10, " °C"),
        Setting("s_cutr", 102, 10, " °C"),
        Setting("s_motr", 110, 10, " °C"),
        Setting("s_swchg", 118, 1, ""),
        Setting("s_swdis", 122, 1, ""),
        Setting("s_swbal", 126, 1, ""),
        Setting("s_capset", 130, 1000, " Ah"),
        Setting("s_scpdelay", 134, 1, " µs"),
    )

    private fun buffer(f: ByteArray) = ByteBuffer.wrap(f).order(ByteOrder.LITTLE_ENDIAN)
    private fun n(x: Double, unit: String, digits: Int = 3) = "%.${digits}f".format(Locale.US, x) + unit

    fun settings(f: ByteArray): Map<String, String> {
        val b = buffer(f)
        val d = map.associate {
            val raw = b.getInt(it.at)
            it.key to when {
                it.key.startsWith("s_sw") -> if (raw != 0) "On" else "Off"
                it.divide == 1 -> "$raw${it.unit}"
                else -> n(raw / it.divide.toDouble(), it.unit, if (it.divide == 10) 1 else 3)
            }
        }.toMutableMap()
        fun byte(at: Int) = f[at].toInt() and 0xFF
        d["s_sleepv"] = n(b.getInt(6) / 1000.0, " V")
        d["s_rfv"] = n(b.getInt(42) / 1000.0, " V")
        d["s_dutp"] = "${f[296]} °C"
        d["s_dutpr"] = "${f[297]} °C"
        d["s_addr"] = "${byte(270)}"
        d["s_precharge"] = "${byte(274)} s"
        d["s_heaton"] = "${f[284]} °C"
        d["s_heatoff"] = "${f[285]} °C"
        d["s_sleeph"] = "${byte(286)} h"
        val bits = byte(282) or (byte(283) shl 8)
        for ((key, bit) in listOf("s_heat" to 0, "s_notemp" to 1, "s_lcd" to 4, "s_spchg" to 5, "s_sleep" to 6, "s_store" to 8, "s_float" to 9)) d[key] = if (bits and (1 shl bit) != 0) "On" else "Off"
        for (i in 0 until minOf(byte(114), 32)) d["s_wr${i + 1}"] = "${b.getInt(142 + i * 4)} mΩ"
        return d
    }

    // Model and versions. The passcodes in this frame are never read.
    fun info(f: ByteArray): Map<String, String> {
        val b = buffer(f)
        fun text(at: Int, length: Int) = String(f, at, length, Charsets.US_ASCII).takeWhile { it >= ' ' }
        fun uint(at: Int) = b.getInt(at).toLong() and 0xFFFFFFFFL
        val up = uint(38)
        return mapOf("i_model" to text(6, 16), "i_hw" to text(22, 8), "i_sw" to text(30, 8),
            "i_uptime" to "${up / 86400} d ${up % 86400 / 3600} h", "i_poweron" to "${uint(42)}",
            "i_date" to text(78, 8), "i_serial" to text(86, 16),
            "i_uart1" to "${f[184].toInt() and 0xFF}", "i_can" to "${f[185].toInt() and 0xFF}",
            "i_lcdtrig" to "${f[234].toInt() and 0xFF}", "i_lcdon" to "${uint(238)}", "i_lcdoff" to "${uint(242)}",
            "i_period" to "${uint(262)} s")
    }

    private val alarms = listOf("Wire resistance", "MOSFET overtemperature", "Cell count mismatch", null, null, "Pack overvoltage", "Charge overcurrent", "Charge short circuit", "Charge overtemperature", "Charge undertemperature", "Coprocessor communication error", "Cell undervoltage", "Pack undervoltage", "Discharge overcurrent", "Discharge short circuit", "Discharge overtemperature", "Charge MOSFET fault", "Discharge MOSFET fault", "GPS disconnected", null, "Discharge could not start", "Battery overtemperature", "Temperature sensor fault", "PL module fault", "Short circuit release failed", "Discharge overcurrent II", "Discharge overcurrent III", "Discharge low temperature", "GPS remote lock")

    fun cells(f: ByteArray): Map<String, String> {
        val b = buffer(f)
        fun short(at: Int) = b.getShort(at).toInt()
        fun ushort(at: Int) = short(at) and 0xFFFF
        fun uint(at: Int) = b.getInt(at).toLong() and 0xFFFFFFFFL
        val volt = b.getInt(150) / 1000.0
        val amp = b.getInt(158) / 1000.0
        val run = uint(194)
        val d = mutableMapOf(
            "bsoc" to "${f[173].toInt() and 0xFF} %", "bvolt" to n(volt, " V", 2), "bcur" to n(amp, " A", 2),
            "bdiff" to n(ushort(76) / 1000.0, " V"), "brem" to n(b.getInt(174) / 1000.0, " Ah", 1),
            "btemp" to n(maxOf(short(162), short(164)) / 10.0, " °C", 1),
            "x_power" to n(volt * amp, " W", 1), "x_capacity" to n(uint(178) / 1000.0, " Ah"),
            "x_health" to "${f[190].toInt() and 0xFF} %", "x_cycles" to "${uint(182)}",
            "x_cycled" to n(uint(186) / 1000.0, " Ah"), "x_runtime" to "${run / 86400} d ${run % 86400 / 3600} h",
            "x_t1" to n(short(162) / 10.0, " °C", 1), "x_t2" to n(short(164) / 10.0, " °C", 1),
            "x_mos" to n(short(144) / 10.0, " °C", 1),
            "x_charge" to if (f[198] != 0.toByte()) "On" else "Off",
            "x_discharge" to if (f[199] != 0.toByte()) "On" else "Off",
            "x_balance" to n(short(170) / 1000.0, " A"), "x_errors" to "0x%08X".format(uint(166)),
            "x_avg" to n(ushort(74) / 1000.0, " V"))
        val errors = uint(166)
        d["x_alarms"] = alarms.indices.filter { errors and (1L shl it) != 0L }.mapNotNull { alarms[it] }.joinToString(" / ").ifEmpty { "None" }
        d["x_balaction"] = when (f[172].toInt()) { 1 -> "Charging balance"; 2 -> "Discharging balance"; else -> "Off" }
        d["x_precharging"] = if (f[200] != 0.toByte()) "On" else "Off"
        d["x_heating"] = if (f[215] != 0.toByte()) "On" else "Off"
        d["x_emergency"] = "${ushort(218)} s"
        d["x_chgstate"] = when (f[280].toInt()) { 0 -> "Bulk"; 1 -> "Absorption"; 2 -> "Float"; else -> "—" }
        d["x_chgtime"] = "${ushort(278)} s"
        val mask = uint(70)
        val present = (0 until 32).filter { mask and (1L shl it) != 0L }.associateWith { ushort(6 + it * 2) / 1000.0 }
        for ((i, v) in present) d["x_cell${i + 1}"] = n(v, " V") + "   |   " + ushort(80 + i * 2) + " mΩ"
        present.maxByOrNull { it.value }?.let { d["x_high"] = "#${it.key + 1}   " + n(it.value, " V") }
        present.minByOrNull { it.value }?.let { d["x_low"] = "#${it.key + 1}   " + n(it.value, " V") }
        return d
    }
}
