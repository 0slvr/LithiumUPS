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
    @Volatile private var ip = ""
    private val fields = listOf(
        "in" to "الدخول", "out" to "الخروج", "load" to "الحمل", "freq" to "التردد",
        "temp" to "الحرارة", "batt" to "فولتية البطارية", "status" to "الحالة",
        "bsoc" to "نسبة البطارية", "bvolt" to "فولتية الـBMS", "bcur" to "التيار", "bdiff" to "فرق الخلايا",
        "btemp" to "حرارة البطارية", "brem" to "المتبقي")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(40, 40, 40, 40); setBackgroundColor(Color.rgb(18, 24, 38)) }
        box.addView(android.widget.ImageView(this).apply { setImageResource(R.drawable.logo_ups) }, LinearLayout.LayoutParams(180, 180).apply { gravity = android.view.Gravity.CENTER })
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
            box.addView(android.widget.Button(this).apply { text = label; setOnClickListener { action() } })
        }
        fun toast(s: String) = runOnUiThread { android.widget.Toast.makeText(this, s, android.widget.Toast.LENGTH_LONG).show() }
        button("البحث عن الحاسبة | Find PC") {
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
                } catch (e: Exception) { toast("ما لگيت الحاسبة | PC not found") }
            }
        }
        for ((label, cmd) in listOf("الصافرة | Beeper" to "Q", "فحص 10 ثواني | Test" to "T", "إلغاء الفحص | Cancel" to "CT")) {
            button(label) {
                val code = pin.text.toString().trim()
                prefs.edit().putString("pin", code).apply()
                android.app.AlertDialog.Builder(this).setMessage("$label ؟")
                    .setNegativeButton("لا", null)
                    .setPositiveButton("نعم") { _, _ ->
                        thread {
                            try {
                                val c = URL("http://$ip:8765/cmd?c=$cmd&pin=$code").openConnection() as HttpURLConnection
                                c.connectTimeout = 3000; c.readTimeout = 5000
                                toast(JSONObject(c.inputStream.bufferedReader().use { it.readText() }).optString("result"))
                            } catch (e: Exception) { toast("فشل الاتصال | Failed") }
                        }
                    }.show()
            }
        }
        val mac = EditText(this).apply {
            hint = "BMS MAC (AA:BB:CC:DD:EE:FF)"; setText(prefs.getString("mac", "")); setSingleLine()
            setTextColor(Color.WHITE); setHintTextColor(Color.GRAY)
        }
        box.addView(mac)
        button("تشغيل المراقبة | Monitoring ON") {
            prefs.edit().putString("mac", mac.text.toString().trim().uppercase())
                .putString("pin", pin.text.toString().trim()).apply()
            if (android.os.Build.VERSION.SDK_INT >= 31 &&
                checkSelfPermission("android.permission.BLUETOOTH_CONNECT") != android.content.pm.PackageManager.PERMISSION_GRANTED) {
                val wanted = mutableListOf("android.permission.BLUETOOTH_CONNECT")
                if (android.os.Build.VERSION.SDK_INT >= 33) wanted.add("android.permission.POST_NOTIFICATIONS")
                requestPermissions(wanted.toTypedArray(), 1)
                toast("وافق على الصلاحيات واضغط مرة ثانية")
                return@button
            }
            stopService(android.content.Intent(this, AlertService::class.java))
            if (android.os.Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 1)
            startForegroundService(android.content.Intent(this, AlertService::class.java))
        }
        button("إيقاف المراقبة | OFF") { stopService(android.content.Intent(this, AlertService::class.java)) }
        val views = fields.associate { (key, name) ->
            val v = TextView(this).apply { textSize = 20f; setTextColor(Color.WHITE); setPadding(40, 30, 40, 30); text = "$name: —"
                background = android.graphics.drawable.GradientDrawable().apply { setColor(Color.rgb(28, 36, 52)); cornerRadius = 36f }
            }
            box.addView(v, LinearLayout.LayoutParams(-1, -2).apply { topMargin = 20 }); key to v
        }
        setContentView(ScrollView(this).apply { setBackgroundColor(Color.rgb(18, 24, 38)); fitsSystemWindows = true; addView(box) })
        poll = {
            thread {
                var onMains = true
                while (running) {
                    val data = try {
                        val c = URL("http://$ip:8765/").openConnection() as HttpURLConnection
                        c.connectTimeout = 2000; c.readTimeout = 2000
                        JSONObject(c.inputStream.bufferedReader().use { it.readText() })
                    } catch (e: Exception) { null }
                    runOnUiThread {
                        for ((key, name) in fields) views[key]?.text = "$name: ${data?.optString(key, "—") ?: "—"}"
                        val f = data?.optString("flags", "") ?: ""
                        if (f.isNotEmpty()) {
                            val now = f[0] == '0'
                            if (now != onMains) toast(if (now) "رجعت الكهرباء" else "انقطعت الكهرباء")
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
