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
        "temp" to "الحرارة", "batt" to "فولتية البطارية", "status" to "الحالة")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val box = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL; setPadding(48, 48, 48, 48) }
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
        val views = fields.associate { (key, name) ->
            val v = TextView(this).apply { textSize = 20f; setTextColor(Color.WHITE); setPadding(0, 24, 0, 24); text = "$name: —" }
            box.addView(v); key to v
        }
        setContentView(ScrollView(this).apply { fitsSystemWindows = true; addView(box) })
        poll = {
            thread {
                while (running) {
                    val data = try {
                        val c = URL("http://$ip:8765/").openConnection() as HttpURLConnection
                        c.connectTimeout = 2000; c.readTimeout = 2000
                        JSONObject(c.inputStream.bufferedReader().use { it.readText() })
                    } catch (e: Exception) { null }
                    runOnUiThread {
                        for ((key, name) in fields) views[key]?.text = "$name: ${data?.optString(key, "—") ?: "—"}"
                        val f = data?.optString("flags", "") ?: ""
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
