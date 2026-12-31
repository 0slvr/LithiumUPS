package app.lithiumups

import android.app.Activity
import android.graphics.Color
import android.os.Bundle
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import org.json.JSONObject
import java.net.HttpURLConnection
import java.net.URL
import kotlin.concurrent.thread

class MainActivity : Activity() {
    @Volatile private var running = false
    @Volatile private var generation = 0
    @Volatile private var ip = ""
    private val fields = listOf(
        "in" to "Input", "out" to "Output", "load" to "Load", "freq" to "Frequency",
        "temp" to "UPS temperature", "batt" to "UPS battery", "status" to "Status",
        "bsoc" to "Charge", "bvolt" to "BMS voltage", "bcur" to "Current", "bdiff" to "Cell difference",
        "btemp" to "Battery temperature", "brem" to "Remaining")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(40, 40, 40, 40); setBackgroundColor(Color.rgb(18, 24, 38)) }
        val prefs = getPreferences(MODE_PRIVATE)
        ip = prefs.getString("ip", "") ?: ""
        val input = EditText(this).apply {
            hint = "PC IP (192.168.x.x)"; setText(ip); setSingleLine()
            setTextColor(Color.WHITE); setHintTextColor(Color.GRAY)
        }
        box.addView(input)
        input.addTextChangedListener(object : android.text.TextWatcher {
            override fun afterTextChanged(s: android.text.Editable) {
                ip = s.toString().trim(); prefs.edit().putString("ip", ip).apply()
            }
            override fun beforeTextChanged(s: CharSequence, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence, a: Int, b: Int, c: Int) {}
        })
        val pin = EditText(this).apply {
            hint = "PIN"; setText(prefs.getString("pin", "")); setSingleLine()
            inputType = android.text.InputType.TYPE_CLASS_NUMBER
            setTextColor(Color.WHITE); setHintTextColor(Color.GRAY)
        }
        box.addView(pin)
        fun button(label: String, action: () -> Unit) {
            box.addView(android.widget.Button(this).apply {
                text = label; isAllCaps = false; setTextColor(Color.WHITE)
                backgroundTintList = android.content.res.ColorStateList.valueOf(Color.rgb(37, 99, 235))
                setOnClickListener { action() }
            })
        }
        fun toast(s: String) = runOnUiThread { android.widget.Toast.makeText(this, s, android.widget.Toast.LENGTH_LONG).show() }
        button("Find PC") {
            thread {
                try {
                    java.net.DatagramSocket().use { s ->
                        s.broadcast = true; s.soTimeout = 3000
                        val q = "LITHIUMUPS?".toByteArray()
                        s.send(java.net.DatagramPacket(q, q.size, java.net.InetAddress.getByName("255.255.255.255"), 8766))
                        val r = java.net.DatagramPacket(ByteArray(64), 64)
                        s.receive(r)
                        if (String(r.data, 0, r.length) == "LITHIUMUPS") runOnUiThread { input.setText(r.address.hostAddress) }
                    }
                } catch (e: Exception) { toast("PC not found") }
            }
        }
        for ((label, cmd) in listOf("Beeper" to "Q", "10-second test" to "T", "Cancel test" to "CT")) {
            button(label) {
                val code = pin.text.toString().trim()
                prefs.edit().putString("pin", code).apply()
                android.app.AlertDialog.Builder(this).setMessage("$label?")
                    .setNegativeButton("No", null)
                    .setPositiveButton("Yes") { _, _ ->
                        thread {
                            try {
                                val c = URL("http://$ip:8765/cmd?c=$cmd&pin=$code").openConnection() as HttpURLConnection
                                c.connectTimeout = 3000; c.readTimeout = 5000
                                toast(JSONObject(c.inputStream.bufferedReader().use { it.readText() }).optString("result"))
                            } catch (e: Exception) { toast("Connection failed") }
                        }
                    }.show()
            }
        }
        val mac = EditText(this).apply {
            hint = "BMS MAC (AA:BB:CC:DD:EE:FF)"; setText(prefs.getString("mac", "")); setSingleLine()
            setTextColor(Color.WHITE); setHintTextColor(Color.GRAY)
        }
        box.addView(mac)
        val phoneBt = android.widget.CheckBox(this).apply {
            text = "Use this phone's Bluetooth (backup only)"; setTextColor(Color.WHITE)
            isChecked = prefs.getBoolean("phoneBt", false)
            setOnCheckedChangeListener { _, on -> prefs.edit().putBoolean("phoneBt", on).apply() }
        }
        box.addView(phoneBt)
        button("Start monitoring") {
            prefs.edit().putString("mac", mac.text.toString().trim().uppercase())
                .putString("pin", pin.text.toString().trim()).apply()
            if (android.os.Build.VERSION.SDK_INT >= 31 &&
                checkSelfPermission("android.permission.BLUETOOTH_CONNECT") != android.content.pm.PackageManager.PERMISSION_GRANTED) {
                val wanted = mutableListOf("android.permission.BLUETOOTH_CONNECT")
                if (android.os.Build.VERSION.SDK_INT >= 33) wanted.add("android.permission.POST_NOTIFICATIONS")
                requestPermissions(wanted.toTypedArray(), 1)
                toast("Allow the permissions, then tap again")
                return@button
            }
            stopService(android.content.Intent(this, AlertService::class.java))
            if (android.os.Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 1)
            prefs.edit().putBoolean("monitor", true).apply()
            startForegroundService(android.content.Intent(this, AlertService::class.java))
        }
        button("Stop monitoring") {
            prefs.edit().putBoolean("monitor", false).apply()
            stopService(android.content.Intent(this, AlertService::class.java))
        }
        val ui = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(32, 32, 32, 32) }
        fun card() = android.graphics.drawable.GradientDrawable().apply { setColor(Color.rgb(28, 36, 52)); cornerRadius = 48f }
        fun label(size: Float, color: Int) = TextView(this).apply {
            textSize = size; setTextColor(color); gravity = android.view.Gravity.CENTER; setPadding(12, 16, 12, 16)
        }
        val hero = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; background = card(); setPadding(32, 40, 32, 40) }
        val soc = label(56f, Color.rgb(163, 230, 53))
        val line = label(18f, Color.WHITE)
        val state = label(13f, Color.LTGRAY)
        listOf(soc, line, state).forEach { hero.addView(it) }
        ui.addView(hero)
        val views = mutableMapOf<String, TextView>()
        fields.filter { it.first !in listOf("bsoc", "bvolt", "bcur") }.chunked(2).forEach { pair ->
            val row = LinearLayout(this)
            for ((key, name) in pair) {
                val v = label(17f, Color.WHITE).apply { background = card(); text = "$name\n—" }
                views[key] = v
                row.addView(v, LinearLayout.LayoutParams(0, -2, 1f).apply { setMargins(8, 12, 8, 4) })
            }
            ui.addView(row)
        }
        box.setPadding(0, 16, 0, 0)
        box.visibility = android.view.View.GONE
        ui.addView(android.widget.Button(this).apply {
            text = "Settings and control"; setTextColor(Color.WHITE)
            backgroundTintList = android.content.res.ColorStateList.valueOf(Color.rgb(28, 36, 52))
            setOnClickListener { box.visibility = if (box.visibility == android.view.View.GONE) android.view.View.VISIBLE else android.view.View.GONE }
        })
        ui.addView(box)
        setContentView(ScrollView(this).apply { setBackgroundColor(Color.rgb(18, 24, 38)); fitsSystemWindows = true; addView(ui) })
        poll = {
            val mine = ++generation
            thread {
                var onMains = true
                while (running && mine == generation) {
                    val data = try {
                        val c = URL("http://$ip:8765/").openConnection() as HttpURLConnection
                        c.connectTimeout = 2000; c.readTimeout = 2000
                        JSONObject(c.inputStream.bufferedReader().use { it.readText() })
                    } catch (e: Exception) { null }
                    runOnUiThread {
                        for ((key, name) in fields) views[key]?.text = "$name\n${data?.optString(key, "—") ?: "—"}"
                        val src = data?.optString("bsrc", "") ?: ""
                        // The PC's own Bluetooth wins over this phone's.
                        val b = BmsState.data?.takeIf { src != "pc" && System.currentTimeMillis() - it.time < 15000 }
                        if (b != null) {
                            views["bdiff"]?.text = "Cell difference\n%.3f V".format(java.util.Locale.US, b.diff)
                            views["btemp"]?.text = "Battery temperature\n${b.temp} °C"
                            views["brem"]?.text = "Remaining\n%.1f Ah".format(java.util.Locale.US, b.remaining)
                        }
                        // No BMS on this phone: show what the PC reads.
                        val pcSoc = data?.optString("bsoc", "") ?: ""
                        val estimate = data?.optString("usoc", "")?.replace(" ", "") ?: ""
                        soc.text = if (b != null) "${b.soc}%" else pcSoc.replace(" ", "")
                            .ifEmpty { if (estimate.isEmpty()) "—" else "≈ $estimate" }
                        line.text = when {
                            b != null -> "%.2f V   |   %.2f A".format(java.util.Locale.US, b.volt, b.amp)
                            pcSoc.isNotEmpty() -> "${data?.optString("bvolt", "—")}   |   ${data?.optString("bcur", "—")}"
                            estimate.isNotEmpty() -> "Estimated from UPS voltage"
                            else -> "Battery"
                        }
                        val sources = listOf("psoc" to "PC Bluetooth", "msoc" to "Phone", "usoc" to "UPS estimate")
                            .joinToString("   |   ") { (k, n) -> "$n: ${data?.optString(k, "—") ?: "—"}" }
                        state.text = listOf(sources, BmsState.status, BmsState.pc).filter { it.isNotEmpty() }.joinToString("\n")
                        val f = data?.optString("flags", "") ?: ""
                        if (f.isNotEmpty()) {
                            val now = f[0] == '0'
                            if (now != onMains) toast(if (now) "Mains back" else "Mains lost")
                            onMains = now
                        }
                        val bad = f.length >= 4 && (f[0] == '1' || f[1] == '1' || f[3] == '1')
                        views["status"]?.setTextColor(if (bad) Color.RED else Color.WHITE)
                    }
                    Thread.sleep(2000)
                }
            }
        }
    }

    private var poll: () -> Unit = {}
    override fun onStart() { super.onStart(); running = true; poll() }
    override fun onStop() { running = false; super.onStop() }
}
