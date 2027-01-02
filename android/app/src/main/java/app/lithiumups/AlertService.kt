package app.lithiumups

import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.Service
import android.content.Intent
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

// Current drawn in an outage, for "if power cuts now". Only a discharge lasting 30 s counts (its median),
// so the small current while mains switches back is not saved.
object DrawMeter {
    private val samples = ArrayDeque<Pair<Long, Double>>()

    @Synchronized fun add(prefs: android.content.SharedPreferences, amp: Double) {
        if (amp >= -0.3) { samples.clear(); return }
        val now = System.currentTimeMillis()
        if (samples.isNotEmpty() && now - samples.last().first > 90000) samples.clear() // not one continuous discharge
        samples.addLast(now to -amp)
        while (samples.size > 60) samples.removeFirst()
        if (now - samples.first().first < 30000) return
        val median = samples.map { it.second }.sorted()[samples.size / 2]
        prefs.edit().putFloat("outageDraw", median.toFloat()).apply()
        // Start the next window.
        samples.clear()
    }
}

class AlertService : Service() {
    @Volatile private var running = false

    private var reader: BmsReader? = null

    private val warned = mutableSetOf<String>()

    // One notification per event; used by both the phone's BMS and the PC's.
    @Synchronized private fun check(nm: NotificationManager, on: Boolean, text: String) {
        if (on && warned.add(text)) { nm.notify(text.hashCode(), note("alert", text)); log("Battery", text) }
        if (!on && warned.remove(text)) log("Battery", "Ended: $text")
    }

    private fun saveDraw(amp: Double) = DrawMeter.add(getSharedPreferences("MainActivity", MODE_PRIVATE), amp)

    // The readings at the moment of an event, shown under it in the log.
    @Volatile private var readings = ""
    private fun log(kind: String, text: String) = EventLog.add(this, kind, text, readings)

    private val seen = mutableMapOf<String, String>()
    // Logs a value only when it changes; the first value after a start is not an event.
    private fun changed(key: String, value: String, kind: String, text: () -> String) {
        val old = seen.put(key, value)
        if (old != null && old != value) log(kind, text())
    }

    private fun track(json: JSONObject?, atHome: Boolean) {
        val prefs = getSharedPreferences("MainActivity", MODE_PRIVATE)
        val own = BmsState.data?.takeIf { System.currentTimeMillis() - it.time < 15000 }
        val soc = own?.soc?.toString() ?: json?.optString("bsoc", "")?.filter { it.isDigit() } ?: ""
        val volts = own?.let { "%.2f V".format(java.util.Locale.US, it.volt) } ?: json?.optString("bvolt", "") ?: ""
        val load = json?.optString("load", "") ?: ""
        readings = listOf(if (soc.isEmpty()) "" else "$soc%", volts, load.let { if (it.isEmpty()) "" else "Load $it" })
            .filter { it.isNotEmpty() }.joinToString(" • ")
        if (!prefs.getString("ip", "").isNullOrEmpty())
            changed("pc", atHome.toString(), "Connection") { if (atHome) "PC connected" else "PC not reachable" }
        if (prefs.getBoolean("phoneBt", false))
            changed("bt", (own != null).toString(), "Connection") { "Bluetooth battery " + if (own != null) "connected" else "disconnected" }
        val values = mutableMapOf<String, String>()
        json?.keys()?.forEach { values[it] = json.optString(it) }
        if (own != null) { values.putAll(BmsState.cells); values.putAll(BmsState.settings) }
        for ((key, value) in values) when {
            key == "x_charge" -> changed(key, value, "Battery") { "Charge switch: $value" }
            key == "x_discharge" -> changed(key, value, "Battery") { "Discharge switch: $value" }
            key == "x_alarms" -> changed(key, value, "Battery") { "BMS alarm: $value" }
            key.startsWith("s_") -> changed(key, value, "Settings") { "BMS setting changed: ${key.removePrefix("s_")} = $value" }
        }
    }

    // A refused key is not sent again for 5 minutes: 10 wrong keys lock the PC.
    @Volatile private var refusedKey = ""
    @Volatile private var refusedAt = 0L

    private fun limit(key: String, def: Int) = getSharedPreferences("MainActivity", MODE_PRIVATE).getInt(key, def)
    private fun socLimit() = limit("socLimit", 20)

    private var diffSince = 0L
    private var diffAlarm = false

    // Power cuts make cells differ for a moment: warn above the limit for 2 minutes, clear 30 mV below it.
    @Synchronized private fun cellDiffHigh(diff: Double): Boolean {
        val now = System.currentTimeMillis()
        val high = limit("diffLimit", 100) / 1000.0
        if (diff < high - 0.03) { diffSince = 0L; diffAlarm = false }
        else if (diff <= high) diffSince = 0L
        else {
            if (diffSince == 0L) diffSince = now
            if (now - diffSince >= 120000) diffAlarm = true
        }
        return diffAlarm
    }

    // Battery alerts when the PC reads the BMS and this phone does not.
    private fun checkPc(nm: NotificationManager, json: JSONObject) {
        val own = BmsState.data
        if (own != null && System.currentTimeMillis() - own.time < 15000) return
        fun num(key: String) = json.optString(key).substringBefore(' ').toDoubleOrNull()
        num("bsoc")?.let { check(nm, it <= socLimit(), "Battery charge low") }
        num("bdiff")?.let { check(nm, cellDiffHigh(it), "High cell voltage difference") }
        num("btemp")?.let { check(nm, it >= 45, "Battery temperature high") }
        num("berr")?.let { check(nm, it > 0, "BMS reports a fault, open the JK app") }
    }

    private fun startBms(nm: NotificationManager) {
        val prefs = getSharedPreferences("MainActivity", MODE_PRIVATE)
        val mac = prefs.getString("mac", "") ?: ""
        if (!prefs.getBoolean("phoneBt", false)) return
        var sent = 0L
        reader = BmsReader(this, mac) { b ->
            BmsState.data = b
            saveDraw(b.amp)
            check(nm, b.soc <= socLimit(), "Battery charge low")
            check(nm, cellDiffHigh(b.diff), "High cell voltage difference")
            check(nm, b.temp >= 45, "Battery temperature high")
            check(nm, b.fault, "BMS reports a fault, open the JK app")
            if (System.currentTimeMillis() - sent > 2000) {
                sent = System.currentTimeMillis()
                thread {
                    try {
                        if (prefs.getString("pin", "").isNullOrEmpty()) Cloud.get(this, 60)
                        val key = prefs.getString("pin", "") ?: ""
                        if (key.isEmpty()) return@thread
                        if (key == refusedKey && System.currentTimeMillis() - refusedAt < 300_000) {
                            Cloud.get(this, 60)
                            return@thread
                        }
                        val url = "http://${prefs.getString("ip", "")}:8765/bms?" + b.query(key)
                        val c = URL(url).openConnection() as HttpURLConnection
                        c.connectTimeout = 2000; c.readTimeout = 2000
                        // Everything else the BMS said, so the PC shows as much as this phone.
                        val more = JSONObject()
                        for (map in listOf(BmsState.cells, BmsState.settings, BmsState.info))
                            for ((k, v) in map) if (k.startsWith("x_") || k.startsWith("s_") || k.startsWith("i_")) more.put(k, v)
                        val bytes = more.toString().toByteArray()
                        c.requestMethod = "POST"; c.doOutput = true
                        c.setRequestProperty("Content-Type", "application/json; charset=utf-8")
                        c.setFixedLengthStreamingMode(bytes.size)
                        c.outputStream.use { it.write(bytes) }
                        val reply = c.inputStream.bufferedReader().use { it.readText() }
                        if (reply.contains("bad pin")) { refusedKey = key; refusedAt = System.currentTimeMillis(); Cloud.get(this, 60) }
                        BmsState.pc = if (reply.contains("bad pin")) "Sign in to the same account on the PC and phone" else ""
                    } catch (e: Exception) { BmsState.pc = "Cannot reach the PC" }
                }
            }
        }.also { it.start() }
    }

    override fun onBind(intent: Intent?) = null

    private fun note(channel: String, text: String): Notification =
        Notification.Builder(this, channel).setSmallIcon(R.drawable.ic_notify)
            .setContentTitle("LithiumUPS").setContentText(Tr.t(text)).build()

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val nm = getSystemService(NotificationManager::class.java)
        Tr.load(this)
        nm.createNotificationChannel(NotificationChannel("watch", Tr.t("Monitoring"), NotificationManager.IMPORTANCE_LOW))
        nm.createNotificationChannel(NotificationChannel("alert", Tr.t("Alerts"), NotificationManager.IMPORTANCE_HIGH))
        startForeground(1, note("watch", "Monitoring is running"))
        if (running) return START_STICKY
        running = true
        getSharedPreferences("MainActivity", MODE_PRIVATE).edit().remove("outAt").apply() // start of an old outage
        startBms(nm)
        thread {
            var last = ""
            var misses = 0
            while (running) {
                val ip = getSharedPreferences("MainActivity", MODE_PRIVATE).getString("ip", "")
                val home = try {
                    val c = URL("http://$ip:8765/").openConnection() as HttpURLConnection
                    c.connectTimeout = 3000; c.readTimeout = 3000
                    JSONObject(c.inputStream.bufferedReader().use { it.readText() })
                } catch (e: Exception) { null }
                // In the background the cloud is read every 5 minutes at most.
                val json = home ?: Cloud.get(this, 300)
                track(json, home != null)
                if (json != null) checkPc(nm, json)
                val f = json?.optString("flags", "") ?: ""
                if (f.length >= 8) {
                    misses = 0
                    if (f[0] == '1') json?.optString("bcur")?.substringBefore(' ')?.toDoubleOrNull()?.let { saveDraw(it) }
                    fun turned(i: Int) = f[i] == '1' && (last.isEmpty() || last[i] != '1')
                    if (turned(0)) { nm.notify(2, note("alert", "Mains lost")); log("Power", "Mains lost") }
                    if (last.isNotEmpty() && last[0] == '1' && f[0] == '0') { nm.notify(2, note("alert", "Mains back")); log("Power", "Mains back") }
                    if (turned(1)) { nm.notify(3, note("alert", "Battery low")); log("Battery", "Battery low") }
                    if (turned(3)) { nm.notify(4, note("alert", "UPS fault")); log("UPS", "UPS fault") }
                    changed("bypass", f[2].toString(), "UPS") { if (f[2] == '1') "Bypass on" else "Bypass off" }
                    val saved = getSharedPreferences("MainActivity", MODE_PRIVATE).edit()
                    if (f[0] == '0') saved.remove("outAt").apply()
                    else if (last.isNotEmpty() && last[0] == '0') saved.putLong("outAt", System.currentTimeMillis()).apply()
                    last = f
                } else if (++misses == 6) {
                    nm.notify(5, note("alert", "Lost connection to the PC or UPS"))
                    log("Connection", "Lost connection to the PC or UPS")
                }
                Thread.sleep(if (home == null) 60000 else 5000)
            }
        }
        return START_STICKY
    }

    override fun onDestroy() { getSharedPreferences("MainActivity", MODE_PRIVATE).edit().remove("outAt").apply(); running = false; reader?.stop(); BmsState.data = null; BmsState.cells = emptyMap(); BmsState.settings = emptyMap(); BmsState.info = emptyMap(); BmsState.status = "Monitoring stopped"; super.onDestroy() }
}
