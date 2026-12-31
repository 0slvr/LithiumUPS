package app.lithiumups

import androidx.credentials.CredentialManager
import androidx.credentials.CredentialManagerCallback
import androidx.credentials.GetCredentialRequest
import androidx.credentials.GetCredentialResponse
import androidx.credentials.exceptions.GetCredentialException
import com.google.android.libraries.identity.googleid.GetSignInWithGoogleOption
import com.google.android.libraries.identity.googleid.GoogleIdTokenCredential
import android.app.Activity
import android.app.AlertDialog
import android.content.Intent
import android.content.pm.PackageManager
import android.content.res.ColorStateList
import android.graphics.drawable.GradientDrawable
import android.graphics.drawable.RippleDrawable
import android.graphics.drawable.StateListDrawable
import android.os.Build
import android.text.InputType
import android.view.Gravity
import android.view.KeyEvent
import android.view.PointerIcon
import android.view.View
import android.view.inputmethod.EditorInfo
import android.widget.Button
import android.widget.CheckBox
import android.widget.Toast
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
        "temp" to "UPS temperature", "batt" to "UPS battery", "status" to "Status", "line" to "Input source (estimate)",
        "bsoc" to "Charge", "bvolt" to "BMS voltage", "bcur" to "Current", "bdiff" to "Cell difference",
        "btemp" to "Battery temperature", "brem" to "Remaining")

    private var closeSettings: () -> Boolean = { false }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    private fun shape(color: Int, stroke: Int = 0) = GradientDrawable().apply {
        setColor(color); cornerRadius = dp(14).toFloat()
        if (stroke != 0) setStroke(dp(2), stroke)
    }

    // Visible press (touch), hover (mouse) and focus (keyboard) states.
    private fun interactive(v: View, color: Int) {
        val states = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_focused), shape(color, Color.rgb(96, 205, 255)))
            addState(intArrayOf(android.R.attr.state_hovered), shape(color, Color.rgb(120, 130, 150)))
            addState(intArrayOf(), shape(color))
        }
        v.background = RippleDrawable(ColorStateList.valueOf(Color.argb(60, 255, 255, 255)), states, null)
        v.isFocusable = true
        v.pointerIcon = PointerIcon.getSystemIcon(this, PointerIcon.TYPE_HAND)
    }

    override fun dispatchKeyEvent(event: KeyEvent): Boolean {
        if (event.keyCode == KeyEvent.KEYCODE_ESCAPE && event.action == KeyEvent.ACTION_UP && closeSettings()) return true
        return super.dispatchKeyEvent(event)
    }

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val prefs = getPreferences(MODE_PRIVATE)
        Tr.load(this)
        window.decorView.layoutDirection = if (Tr.arabic) View.LAYOUT_DIRECTION_RTL else View.LAYOUT_DIRECTION_LTR
        ip = prefs.getString("ip", "") ?: ""
        val bg = Color.rgb(18, 24, 38)
        val panel = Color.rgb(28, 36, 52)
        val accent = Color.rgb(37, 99, 235)

        fun column() = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        fun row() = LinearLayout(this)
        fun gap() = LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) }
        fun share() = LinearLayout.LayoutParams(0, -1, 1f).apply { setMargins(dp(4), 0, dp(4), 0) }
        fun label(size: Float, color: Int) = TextView(this).apply {
            textSize = size; setTextColor(color); gravity = Gravity.CENTER; setPadding(dp(6), dp(4), dp(6), dp(4))
        }
        fun button(box: LinearLayout, text: String, color: Int, params: LinearLayout.LayoutParams = gap(), action: () -> Unit): Button {
            val b = Button(this).apply {
                this.text = Tr.t(text); isAllCaps = false; setTextColor(Color.WHITE); minHeight = dp(52)
                setOnClickListener { action() }
            }
            interactive(b, color)
            box.addView(b, params)
            return b
        }
        fun field(box: LinearLayout, hintText: String, key: String, type: Int = InputType.TYPE_CLASS_TEXT): EditText {
            val e = EditText(this).apply {
                hint = Tr.t(hintText); setText(prefs.getString(key, "")); setSingleLine(); inputType = type
                imeOptions = EditorInfo.IME_ACTION_DONE; minHeight = dp(52)
                setTextColor(Color.WHITE); setHintTextColor(Color.GRAY)
            }
            box.addView(e, gap())
            return e
        }
        fun toast(s: String) = runOnUiThread { Toast.makeText(this, Tr.t(s), Toast.LENGTH_LONG).show() }

        val ui = column().apply { setPadding(dp(16), dp(16), dp(16), dp(24)) }
        val hero = column().apply { background = shape(panel); setPadding(dp(16), dp(20), dp(16), dp(16)) }
        val battery = BatteryView(this)
        val state = label(16f, Color.LTGRAY)
        val soc = label(52f, Color.WHITE)
        val line = label(17f, Color.WHITE)
        val info = label(12f, Color.GRAY)
        hero.addView(battery, LinearLayout.LayoutParams(-1, dp(110)))
        listOf(state, soc, line, info).forEach { hero.addView(it) }
        ui.addView(hero)
        val views = mutableMapOf<String, TextView>()
        fields.filter { it.first !in listOf("bsoc", "bvolt", "bcur", "status") }.chunked(2).forEach { pair ->
            val r = row()
            for ((key, name) in pair) {
                val v = label(16f, Color.WHITE).apply { background = shape(panel); text = Tr.t("$name\n—"); setPadding(dp(8), dp(12), dp(8), dp(12)) }
                views[key] = v
                r.addView(v, share())
            }
            if (pair.size == 1) r.addView(View(this), share())
            ui.addView(r, gap().apply { leftMargin = -dp(4); rightMargin = -dp(4) })
        }

        val settings = column().apply { visibility = View.GONE }
        fun section(title: String): LinearLayout {
            val box = column().apply { background = shape(panel); setPadding(dp(16), dp(12), dp(16), dp(16)) }
            box.addView(label(15f, Color.rgb(96, 205, 255)).apply { text = Tr.t(title); gravity = Gravity.START })
            settings.addView(box, gap())
            return box
        }

        val pcBox = section("PC connection")
        val input = field(pcBox, "PC IP (192.168.x.x)", "ip", InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI)
        input.addTextChangedListener(object : android.text.TextWatcher {
            override fun afterTextChanged(s: android.text.Editable) {
                ip = s.toString().trim(); prefs.edit().putString("ip", ip).apply()
            }
            override fun beforeTextChanged(s: CharSequence, a: Int, b: Int, c: Int) {}
            override fun onTextChanged(s: CharSequence, a: Int, b: Int, c: Int) {}
        })
        button(pcBox, "Find PC", accent) {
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

        val btBox = section("Settings")
        val phoneBt = CheckBox(this).apply {
            text = Tr.t("Use this phone's Bluetooth"); setTextColor(Color.WHITE); minHeight = dp(52)
            isChecked = prefs.getBoolean("phoneBt", false)
            pointerIcon = PointerIcon.getSystemIcon(this@MainActivity, PointerIcon.TYPE_HAND)
            setOnCheckedChangeListener { _, on -> prefs.edit().putBoolean("phoneBt", on).apply() }
        }
        btBox.addView(phoneBt, gap())
        val mac = field(btBox, "BMS MAC (found automatically)", "mac")
        btBox.addView(TextView(this).apply { text = "Language / اللغة"; setTextColor(Color.WHITE) }, gap())
        val languages = android.widget.RadioGroup(this)
        listOf("English", "العربية").forEachIndexed { index, name ->
            languages.addView(android.widget.RadioButton(this).apply {
                id = View.generateViewId(); text = name; setTextColor(Color.WHITE); minHeight = dp(48)
                isChecked = Tr.arabic == (index == 1)
                setOnClickListener {
                    if (Tr.arabic == (index == 1)) return@setOnClickListener
                    prefs.edit().putBoolean("arabic", index == 1).apply()
                    recreate()
                }
            })
        }
        btBox.addView(languages, gap())
        val cloudBox = section("Remote access")
        val account = label(14f, Color.WHITE)
        fun showAccount() {
            val signed = !prefs.getString("uid", "").isNullOrEmpty()
            val name = prefs.getString("email", "") ?: ""
            account.text = Tr.t(if (signed) "Signed in" else "Not signed in") + (if (signed && name.isNotEmpty()) "\n$name" else "")
            // Only what applies to the current state is shown.
            for (i in 0 until cloudBox.childCount) {
                val v = cloudBox.getChildAt(i)
                if (i > 0 && v !== account) v.visibility = if ((v.tag == "out") == signed) View.VISIBLE else View.GONE
            }
        }
        cloudBox.addView(account, gap())
        val email = field(cloudBox, "Email", "email", InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_EMAIL_ADDRESS)
        val password = field(cloudBox, "Password", "password", InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD)
        button(cloudBox, "Sign in", accent) {
            val e = email.text.toString().trim()
            val p = password.text.toString()
            password.setText("")
            prefs.edit().putString("email", e).remove("password").apply()
            thread { toast(Cloud.signIn(this, e, p).ifEmpty { "Done" }); runOnUiThread { showAccount() } }
        }
        button(cloudBox, "Sign in with Google", accent) {
            val option = GetSignInWithGoogleOption.Builder(Cloud.WEB_CLIENT_ID).build()
            CredentialManager.create(this).getCredentialAsync(this,
                GetCredentialRequest.Builder().addCredentialOption(option).build(), null, mainExecutor,
                object : CredentialManagerCallback<GetCredentialResponse, GetCredentialException> {
                    override fun onResult(result: GetCredentialResponse) {
                        val data = result.credential.data
                        thread {
                            val error = try { Cloud.signInGoogle(this@MainActivity, GoogleIdTokenCredential.createFrom(data).idToken) }
                                catch (e: Exception) { "Google sign-in failed" }
                            toast(error.ifEmpty { "Done" })
                            runOnUiThread { showAccount() }
                        }
                    }
                    override fun onError(e: GetCredentialException) { toast("Google sign-in failed") }
                })
        }
        button(cloudBox, "Sign out", Color.rgb(55, 65, 81)) { Cloud.signOut(this); showAccount(); toast("Done") }.tag = "out"
        showAccount()
        val pinBox = section("UPS control")
        pinBox.addView(label(13f, Color.LTGRAY).apply { text = Tr.t("Control works on home Wi-Fi only") }, gap())
        val pin = field(pinBox, "PIN", "pin", InputType.TYPE_CLASS_NUMBER)

        fun startMonitoring() {
            prefs.edit().putString("mac", mac.text.toString().trim().uppercase())
                .putString("pin", pin.text.toString().trim()).apply()
            val wanted = mutableListOf<String>()
            if (prefs.getBoolean("phoneBt", false)) {
                if (Build.VERSION.SDK_INT >= 31) wanted += listOf("android.permission.BLUETOOTH_CONNECT", "android.permission.BLUETOOTH_SCAN")
                else wanted += "android.permission.ACCESS_FINE_LOCATION"
            }
            val missing = wanted.filter { checkSelfPermission(it) != PackageManager.PERMISSION_GRANTED }.toMutableList()
            if (missing.isNotEmpty()) {
                if (Build.VERSION.SDK_INT >= 33) missing += "android.permission.POST_NOTIFICATIONS"
                requestPermissions(missing.toTypedArray(), 1)
                toast("Allow the permissions, then tap again")
                return
            }
            if (Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 1)
            if (Build.VERSION.SDK_INT < 31 && prefs.getBoolean("phoneBt", false) && mac.text.isEmpty()) toast("Turn Location on to search")
            stopService(Intent(this, AlertService::class.java))
            prefs.edit().putBoolean("monitor", true).apply()
            startForegroundService(Intent(this, AlertService::class.java))
        }
        button(btBox, "Search again", accent) {
            mac.setText("")
            startMonitoring()
        }
        button(btBox, "Start monitoring", accent) { startMonitoring() }
        button(btBox, "Stop monitoring", Color.rgb(55, 65, 81)) {
            prefs.edit().putBoolean("monitor", false).apply()
            stopService(Intent(this, AlertService::class.java))
        }

        for ((name, cmd) in listOf("10-second test" to "T", "Cancel test" to "CT")) {
            button(pinBox, name, accent) {
                val code = pin.text.toString().trim()
                prefs.edit().putString("pin", code).apply()
                AlertDialog.Builder(this).setMessage(Tr.t("$name?"))
                    .setNegativeButton(Tr.t("No"), null)
                    .setPositiveButton(Tr.t("Yes")) { _, _ ->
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

        // UPS options; the PC decides what the phone may change.
        fun request(path: String, done: (JSONObject) -> Unit) {
            val code = pin.text.toString().trim()
            prefs.edit().putString("pin", code).apply()
            thread {
                try {
                    val c = URL("http://$ip:8765/$path&pin=$code").openConnection() as HttpURLConnection
                    c.connectTimeout = 3000; c.readTimeout = 8000
                    val reply = JSONObject(c.inputStream.bufferedReader().use { it.readText() })
                    runOnUiThread { if (!isFinishing) done(reply) }
                } catch (e: Exception) { toast("Connection failed") }
            }
        }
        val names = mapOf("A" to "Buzzer", "B" to "Alarm on battery", "P" to "Alarm on bypass",
            "R" to "Auto restart", "C" to "Cold start", "D" to "Battery check", "L" to "Site fault detection")
        button(pinBox, "UPS options", accent) {
            request("opt?") { reply ->
                val options = reply.optJSONObject("options")
                if (options == null) toast(reply.optString("result"))
                else {
                    val codes = options.keys().asSequence().toList()
                    val rows = codes.map { Tr.t("${names[it] ?: it}: ${if (options.getBoolean(it)) "On" else "Off"}") }.toTypedArray()
                    AlertDialog.Builder(this).setTitle(Tr.t("UPS options")).setItems(rows) { _, i ->
                        val on = options.getBoolean(codes[i])
                        AlertDialog.Builder(this).setMessage(Tr.t("Turn ${if (on) "off" else "on"}") + " " + Tr.t(names[codes[i]] ?: codes[i]) + "?")
                            .setNegativeButton(Tr.t("No"), null)
                            .setPositiveButton(Tr.t("Yes")) { _, _ ->
                                request("set?c=${if (on) "PD" else "PE"}${codes[i]}") { toast(it.optString("result")) }
                            }.show()
                    }.setNegativeButton(Tr.t("Close"), null).show()
                }
            }
        }

        val details = listOf(
            "status" to "Status",
            "in" to "Input",
            "out" to "Output",
            "load" to "Load",
            "freq" to "Frequency",
            "temp" to "UPS temperature",
            "batt" to "UPS battery",
            "bsoc" to "Charge",
            "bvolt" to "BMS voltage",
            "bcur" to "Current",
            "brem" to "Remaining capacity",
            "bdiff" to "Cell difference",
            "btemp" to "Battery temperature",
            "x_power" to "Power",
            "x_capacity" to "Rated capacity",
            "x_health" to "Battery health",
            "x_cycles" to "Charge cycles",
            "x_cycled" to "Total cycled capacity",
            "x_runtime" to "BMS running time",
            "x_t1" to "Sensor 1",
            "x_t2" to "Sensor 2",
            "x_mos" to "MOSFET temperature",
            "x_charge" to "Charge switch",
            "x_discharge" to "Discharge switch",
            "x_balance" to "Balance current",
            "x_errors" to "Error bits",
            "x_avg" to "Average cell",
            "x_high" to "Highest cell",
            "x_low" to "Lowest cell",
            "i_model" to "BMS model",
            "i_hw" to "Hardware version",
            "i_sw" to "Software version",
            "s_uvp" to "Cell undervoltage cutoff",
            "s_uvpr" to "Undervoltage recovery",
            "s_ovp" to "Cell overvoltage cutoff",
            "s_ovpr" to "Overvoltage recovery",
            "s_baltrig" to "Balance trigger difference",
            "s_off" to "Power off voltage",
            "s_chg" to "Max charge current",
            "s_dis" to "Max discharge current",
            "s_bal" to "Max balance current",
            "s_cot" to "Charge high temperature cutoff",
            "s_dot" to "Discharge high temperature cutoff",
            "s_cut" to "Charge low temperature cutoff",
            "s_mot" to "MOSFET temperature cutoff",
            "s_cells" to "Cell count",
            "s_start" to "Balance start voltage") + (1..32).map { "x_cell$it" to "Cell $it" }
        button(pinBox, "All details", accent) {
            request("?") { reply ->
                val text = details.filter { reply.has(it.first) }
                    .joinToString("\n") { "${Tr.t(it.second)}: ${reply.optString(it.first)}" }
                AlertDialog.Builder(this).setTitle(Tr.t("All details")).setMessage(text.ifEmpty { "—" })
                    .setNegativeButton(Tr.t("Close"), null).show()
            }
        }

        // Set once, then out of the way: manual settings stay hidden until asked for.
        pcBox.visibility = View.GONE
        val manual = listOf(phoneBt, mac) + (0 until btBox.childCount).map { btBox.getChildAt(it) }
            .filter { it is Button }
        manual.forEach { it.visibility = View.GONE }
        button(btBox, "Advanced settings", Color.rgb(55, 65, 81)) {
            val show = if (pcBox.visibility == View.GONE) View.VISIBLE else View.GONE
            pcBox.visibility = show
            manual.forEach { it.visibility = show }
        }
        // Alerts start by themselves the first time; "Stop monitoring" is remembered.
        if (!prefs.contains("monitor")) startMonitoring()

        // One page per tab, so each screen holds one kind of thing.
        fun page(vararg boxes: View) = column().apply {
            setPadding(dp(16), dp(4), dp(16), dp(24))
            boxes.forEach { settings.removeView(it); addView(it, gap()) }
        }
        val pages = listOf(ui, page(cloudBox), page(pinBox), page(pcBox, btBox))
        val tabs = row()
        val tabButtons = mutableListOf<Button>()
        var current = 0
        fun show(index: Int) {
            current = index
            pages.forEachIndexed { i, p -> p.visibility = if (i == index) View.VISIBLE else View.GONE }
            tabButtons.forEachIndexed { i, b -> b.setTextColor(if (i == index) Color.rgb(96, 205, 255) else Color.LTGRAY) }
        }
        listOf("Home", "Account", "Control", "Settings").forEachIndexed { index, name ->
            val b = button(tabs, name, panel, share()) { show(index) }
            b.textSize = 12f
            tabButtons.add(b)
        }
        closeSettings = {
            val away = current != 0
            if (away) show(0)
            away
        }

        // Keeps the column readable on tablets, desktop mode and external screens.
        val wrap = android.widget.FrameLayout(this)
        val width = minOf(resources.displayMetrics.widthPixels, dp(600))
        val wide = resources.displayMetrics.widthPixels > dp(600)
        val stack = column()
        pages.forEach { stack.addView(it) }
        wrap.addView(stack, android.widget.FrameLayout.LayoutParams(if (wide) width else -1, -2, Gravity.CENTER_HORIZONTAL))
        val scroll = ScrollView(this).apply { isSmoothScrollingEnabled = true; addView(wrap) }
        setContentView(column().apply {
            setBackgroundColor(bg); fitsSystemWindows = true
            addView(scroll, LinearLayout.LayoutParams(-1, 0, 1f))
            addView(tabs, LinearLayout.LayoutParams(-1, -2))
        })
        show(0)
        poll = {
            val mine = ++generation
            thread {
                var onMains = true
                while (running && mine == generation) {
                    val home = try {
                        val c = URL("http://$ip:8765/").openConnection() as HttpURLConnection
                        c.connectTimeout = 2000; c.readTimeout = 2000
                        JSONObject(c.inputStream.bufferedReader().use { it.readText() })
                    } catch (e: Exception) { null }
                    // The cloud is used only when the PC is out of reach, once a minute at most.
                    val data = home ?: Cloud.get(this, 60)
                    val cloudNote = if (home != null) "" else if (data != null) Cloud.note(data) else Cloud.problem(this)
                    runOnUiThread {
                        // Learn the PC's address from the account.
                        val cloudIp = if (home == null) data?.optString("ip", "") ?: "" else ""
                        if (cloudIp.isNotEmpty() && cloudIp != ip && !input.hasFocus()) input.setText(cloudIp)
                        for ((key, name) in fields) views[key]?.text = Tr.t("$name\n${data?.optString(key, "—") ?: "—"}")
                        val src = data?.optString("bsrc", "") ?: ""
                        // The PC's own Bluetooth wins over this phone's.
                        val b = BmsState.data?.takeIf { src != "pc" && System.currentTimeMillis() - it.time < 15000 }
                        if (b != null) {
                            views["bdiff"]?.text = Tr.t("Cell difference\n%.3f V".format(java.util.Locale.US, b.diff))
                            views["btemp"]?.text = Tr.t("Battery temperature\n${b.temp} °C")
                            views["brem"]?.text = Tr.t("Remaining\n%.1f Ah".format(java.util.Locale.US, b.remaining))
                        }
                        // No BMS on this phone: show what the PC reads.
                        val pcSoc = data?.optString("bsoc", "") ?: ""
                        val estimate = data?.optString("usoc", "")?.replace(" ", "") ?: ""
                        if (mac.text.isEmpty() && !mac.hasFocus()) prefs.getString("mac", "")?.takeIf { it.isNotEmpty() }?.let { mac.setText(it) }
                        soc.text = if (b != null) "${b.soc}%" else pcSoc.replace(" ", "")
                            .ifEmpty { if (estimate.isEmpty()) "—" else "≈ $estimate" }
                        line.text = Tr.t(when {
                            b != null -> "%.2f V   |   %.2f A".format(java.util.Locale.US, b.volt, b.amp)
                            pcSoc.isNotEmpty() -> "${data?.optString("bvolt", "—")}   |   ${data?.optString("bcur", "—")}"
                            estimate.isNotEmpty() -> "Estimated from UPS voltage"
                            else -> "Battery"
                        })
                        val sources = listOf("psoc" to "PC Bluetooth", "msoc" to "Phone", "usoc" to "UPS estimate")
                            .joinToString("   |   ") { (k, n) -> "$n: ${data?.optString(k, "—") ?: "—"}" }
                        info.text = Tr.t(listOf(cloudNote, sources, BmsState.status, BmsState.pc).filter { it.isNotEmpty() }.joinToString("\n"))
                        val f = data?.optString("flags", "") ?: ""
                        if (f.isNotEmpty()) {
                            val now = f[0] == '0'
                            if (now != onMains) toast(if (now) "Mains back" else "Mains lost")
                            onMains = now
                        }
                        val hasUps = f.length >= 4
                        val onBattery = hasUps && f[0] == '1'
                        val percent = b?.soc ?: (pcSoc.ifEmpty { estimate }).takeWhile { it.isDigit() }.toIntOrNull()
                        val amps = b?.amp ?: data?.optString("bcur", "")?.substringBefore(' ')?.toDoubleOrNull()
                        val fault = (hasUps && f[3] == '1') || b?.fault == true || data?.optString("berr", "") == "1"
                        val bypass = hasUps && !onBattery && f[2] == '1'
                        // Mains present means charging, even when the percentage is not rising.
                        val charging = if (hasUps) !onBattery else (amps ?: 0.0) > 0.05
                        val low = (hasUps && f[1] == '1') || ((b?.soc ?: pcSoc.takeWhile { it.isDigit() }.toIntOrNull()) ?: 100) <= 20
                        state.text = Tr.t(when {
                            fault -> "Fault"
                            charging -> if (bypass) "Charging (ECO / bypass)" else if (hasUps) "Charging (mains on)" else "Charging"
                            !hasUps -> "UPS not connected"
                            low -> "On battery, low"
                            else -> "On battery"
                        })
                        battery.show(percent, if (fault) '!' else if (charging) 'c' else if (!hasUps) '?' else ' ',
                            when {
                                fault -> Color.rgb(232, 72, 72)
                                charging -> Color.rgb(108, 203, 95)
                                low -> Color.rgb(232, 72, 72)
                                onBattery -> Color.rgb(252, 185, 0)
                                else -> Color.WHITE
                            })
                    }
                    // Away from home, look for the PC less often.
                    Thread.sleep(if (home == null) 10000 else 2000)
                }
            }
        }
    }

    private var poll: () -> Unit = {}
    override fun onStart() { super.onStart(); running = true; poll() }
    override fun onStop() { running = false; super.onStop() }
}
