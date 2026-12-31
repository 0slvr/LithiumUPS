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

class AlertService : Service() {
    @Volatile private var running = false

    private var reader: BmsReader? = null

    private val warned = mutableSetOf<String>()

    // One notification per event; used by both the phone's BMS and the PC's.
    @Synchronized private fun check(nm: NotificationManager, on: Boolean, text: String) {
        if (on && warned.add(text)) nm.notify(text.hashCode(), note("alert", text))
        if (!on) warned.remove(text)
    }

    // Battery alerts when the PC reads the BMS and this phone does not.
    private fun checkPc(nm: NotificationManager, json: JSONObject) {
        val own = BmsState.data
        if (own != null && System.currentTimeMillis() - own.time < 15000) return
        fun num(key: String) = json.optString(key).substringBefore(' ').toDoubleOrNull()
        num("bsoc")?.let { check(nm, it <= 20, "شحن البطارية واطي") }
        num("bdiff")?.let { check(nm, it > 0.05, "فرق الخلايا عالي") }
        num("btemp")?.let { check(nm, it >= 45, "حرارة البطارية عالية") }
        num("berr")?.let { check(nm, it > 0, "الـBMS يبلغ عن خطأ، افتح تطبيق JK") }
    }

    private fun startBms(nm: NotificationManager) {
        val prefs = getSharedPreferences("MainActivity", MODE_PRIVATE)
        val mac = prefs.getString("mac", "") ?: ""
        if (mac.isEmpty()) return
        var sent = 0L
        reader = BmsReader(this, mac) { b ->
            BmsState.data = b
            check(nm, b.soc <= 20, "شحن البطارية واطي")
            check(nm, b.diff > 0.05, "فرق الخلايا عالي")
            check(nm, b.temp >= 45, "حرارة البطارية عالية")
            check(nm, b.fault, "الـBMS يبلغ عن خطأ، افتح تطبيق JK")
            if (System.currentTimeMillis() - sent > 2000) {
                sent = System.currentTimeMillis()
                thread {
                    try {
                        val url = "http://${prefs.getString("ip", "")}:8765/bms?" + b.query(prefs.getString("pin", "") ?: "")
                        val c = URL(url).openConnection() as HttpURLConnection
                        c.connectTimeout = 2000; c.readTimeout = 2000
                        val reply = c.inputStream.bufferedReader().use { it.readText() }
                        BmsState.pc = if (reply.contains("bad pin")) "الحاسبة رفضت: الـPIN غلط" else ""
                    } catch (e: Exception) { BmsState.pc = "ما توصل للحاسبة" }
                }
            }
        }.also { it.start() }
    }

    override fun onBind(intent: Intent?) = null

    private fun note(channel: String, text: String): Notification =
        Notification.Builder(this, channel).setSmallIcon(R.drawable.logo_ups)
            .setContentTitle("LithiumUPS").setContentText(text).build()

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val nm = getSystemService(NotificationManager::class.java)
        nm.createNotificationChannel(NotificationChannel("watch", "Monitoring", NotificationManager.IMPORTANCE_LOW))
        nm.createNotificationChannel(NotificationChannel("alert", "Alerts", NotificationManager.IMPORTANCE_HIGH))
        startForeground(1, note("watch", "المراقبة شغالة"))
        if (running) return START_STICKY
        running = true
        startBms(nm)
        thread {
            var last = ""
            var misses = 0
            while (running) {
                val ip = getSharedPreferences("MainActivity", MODE_PRIVATE).getString("ip", "")
                val f = try {
                    val c = URL("http://$ip:8765/").openConnection() as HttpURLConnection
                    c.connectTimeout = 3000; c.readTimeout = 3000
                    val json = JSONObject(c.inputStream.bufferedReader().use { it.readText() })
                    checkPc(nm, json)
                    json.optString("flags", "")
                } catch (e: Exception) { "" }
                if (f.length >= 8) {
                    misses = 0
                    fun turned(i: Int) = f[i] == '1' && (last.isEmpty() || last[i] != '1')
                    if (turned(0)) nm.notify(2, note("alert", "انقطعت الكهرباء"))
                    if (last.isNotEmpty() && last[0] == '1' && f[0] == '0') nm.notify(2, note("alert", "رجعت الكهرباء"))
                    if (turned(1)) nm.notify(3, note("alert", "البطارية ضعيفة"))
                    if (turned(3)) nm.notify(4, note("alert", "عطل باليو بي اس"))
                    last = f
                } else if (++misses == 6) {
                    nm.notify(5, note("alert", "انقطع الاتصال بالحاسبة أو اليو بي اس"))
                }
                Thread.sleep(5000)
            }
        }
        return START_STICKY
    }

    override fun onDestroy() { running = false; reader?.stop(); BmsState.data = null; BmsState.status = "المراقبة متوقفة"; super.onDestroy() }
}
