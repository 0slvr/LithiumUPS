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
    private var touchX = 0f
    private var touchY = 0f

    override fun dispatchTouchEvent(e: android.view.MotionEvent): Boolean {
        touchX = e.rawX; touchY = e.rawY
        return super.dispatchTouchEvent(e)
    }

    // A card that grows out of the tapped point and shrinks back into it.
    private fun grow(title: String, rows: List<String>) {
        val d = resources.displayMetrics.density
        fun dp(v: Int) = (v * d).toInt()
        val fromX = touchX
        val fromY = touchY
        val card = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; isClickable = true; alpha = 0f
            background = android.graphics.drawable.GradientDrawable().apply { setColor(Color.rgb(18, 25, 36)); cornerRadius = 24 * d }
            setPadding(dp(24), dp(20), dp(24), dp(20))
        }
        fun line(t: String, size: Float, color: Int) = card.addView(TextView(this).apply {
            text = t; textSize = size; setTextColor(color); setPadding(0, dp(6), 0, dp(6))
        })
        line(title, 22f, Color.rgb(92, 242, 184))
        for (row in rows.ifEmpty { listOf("—") }) line(row, 17f, Color.WHITE)
        val scroll = android.widget.ScrollView(this).apply { addView(card); isVerticalScrollBarEnabled = false }
        val root = android.widget.FrameLayout(this).apply {
            setPadding(dp(16), dp(48), dp(16), dp(48))
            addView(scroll, android.widget.FrameLayout.LayoutParams(-1, -2, android.view.Gravity.CENTER))
        }
        fun away(v: android.view.ViewPropertyAnimator) = v.alpha(0f).scaleX(0.3f).scaleY(0.3f)
            .translationX(fromX - resources.displayMetrics.widthPixels / 2f)
            .translationY(fromY - resources.displayMetrics.heightPixels / 2f)
        val dialog = object : android.app.Dialog(this, android.R.style.Theme_Translucent_NoTitleBar) {
            var closing = false
            override fun cancel() {
                if (closing) return
                closing = true
                away(card.animate()).setDuration(200).withEndAction { dismiss() }.start()
            }
        }
        dialog.setContentView(root)
        dialog.window?.apply {
            setLayout(-1, -1)
            addFlags(android.view.WindowManager.LayoutParams.FLAG_DIM_BEHIND)
            setDimAmount(0.7f)
            setWindowAnimations(0)
        }
        root.setOnClickListener { dialog.cancel() }
        card.setOnClickListener { dialog.cancel() }
        dialog.show()
        card.post {
            card.scaleX = 0.3f; card.scaleY = 0.3f
            card.translationX = fromX - resources.displayMetrics.widthPixels / 2f
            card.translationY = fromY - resources.displayMetrics.heightPixels / 2f
            card.animate().alpha(1f).scaleX(1f).scaleY(1f).translationX(0f).translationY(0f)
                .setDuration(280).setInterpolator(android.view.animation.DecelerateInterpolator(2f)).start()
        }
    }

    @Volatile private var running = false
    @Volatile private var generation = 0
    @Volatile private var ip = ""
    private val fields = listOf(
        "in" to "Input", "out" to "Output", "load" to "Load", "freq" to "Frequency",
        "temp" to "UPS temperature", "batt" to "UPS battery", "status" to "Status", "line" to "Input source (estimate)",
        "bsoc" to "Charge", "bvolt" to "BMS voltage", "bcur" to "Current", "bdiff" to "Cell difference",
        "btemp" to "Battery temperature", "brem" to "Remaining")

    // Never shown or shared.
    private val secret = setOf("pin", "ip", "t")
    // Used by the app itself, not readings to list.
    private val appOnly = secret + setOf("flags", "bnom", "watts", "bsrc", "psoc", "msoc", "mode", "berr")

    private var closeSettings: () -> Boolean = { false }

    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()

    private fun shape(color: Int, stroke: Int = 0, radius: Int = 20) = GradientDrawable().apply {
        setColor(color); cornerRadius = dp(radius).toFloat()
        if (stroke != 0) setStroke(dp(2), stroke) else setStroke(dp(1), Color.rgb(28, 37, 51))
    }

    // Visible press (touch), hover (mouse) and focus (keyboard) states.
    private fun interactive(v: View, color: Int, radius: Int = 20) {
        val states = StateListDrawable().apply {
            addState(intArrayOf(android.R.attr.state_focused), shape(color, Color.rgb(92, 242, 184), radius))
            addState(intArrayOf(android.R.attr.state_hovered), shape(color, Color.rgb(120, 130, 150), radius))
            addState(intArrayOf(), shape(color, radius = radius))
        }
        v.background = RippleDrawable(ColorStateList.valueOf(Color.argb(60, 255, 255, 255)), states, null)
        v.isFocusable = true
        v.pointerIcon = PointerIcon.getSystemIcon(this, PointerIcon.TYPE_HAND)
    }

    private var afterPermission: () -> Unit = {}
    override fun onRequestPermissionsResult(code: Int, permissions: Array<out String>, grantResults: IntArray) {
        super.onRequestPermissionsResult(code, permissions, grantResults)
        // Carry on by itself once Bluetooth or location is allowed.
        val denied = permissions.indices.any { !permissions[it].endsWith("POST_NOTIFICATIONS") && grantResults.getOrNull(it) != PackageManager.PERMISSION_GRANTED }
        if (code == 2 && permissions.isNotEmpty() && !denied) afterPermission()
    }

    // Back goes one step (close the zoomed part, then the previous tab); it leaves only from the start.
    @Deprecated("Deprecated in Java")
    @Suppress("DEPRECATION")
    override fun onBackPressed() { if (!closeSettings()) super.onBackPressed() }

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
        val bg = Color.rgb(7, 9, 13)
        window.statusBarColor = bg; window.navigationBarColor = bg
        val panel = Color.rgb(13, 18, 26)
        val accent = Color.rgb(92, 242, 184) // one mint everywhere

        fun column() = LinearLayout(this).apply { orientation = LinearLayout.VERTICAL }
        fun row() = LinearLayout(this)
        fun gap() = LinearLayout.LayoutParams(-1, -2).apply { topMargin = dp(8) }
        fun share() = LinearLayout.LayoutParams(0, -1, 1f).apply { setMargins(dp(4), 0, dp(4), 0) }
        fun label(size: Float, color: Int) = TextView(this).apply {
            textSize = size; setTextColor(color); gravity = Gravity.CENTER; setPadding(dp(6), dp(4), dp(6), dp(4))
        }
        fun button(box: LinearLayout, text: String, color: Int, params: LinearLayout.LayoutParams = gap(), action: () -> Unit): Button {
            val b = Button(this).apply {
                this.text = Tr.t(text); isAllCaps = false; setTextColor(if (color == accent) Color.rgb(6, 43, 27) else Color.WHITE); minHeight = dp(52)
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

        val ui = column().apply { setPadding(dp(16), dp(8), dp(16), dp(8)) }
        val hero = column().apply { background = shape(panel); setPadding(dp(16), dp(20), dp(16), dp(16)) }
        val battery = BatteryView(this)
        val state = label(16f, Color.LTGRAY)
        val soc = label(52f, Color.WHITE)
        val line = label(17f, Color.WHITE)
        val info = label(12f, Color.GRAY)
        hero.addView(battery, LinearLayout.LayoutParams(-1, dp(190)))
        listOf(state, soc, line, info).forEach { hero.addView(it) }
        ui.addView(hero)
        // The 3D view shows these; only the connection notes stay visible here.
        listOf(battery, state, soc, line).forEach { it.visibility = View.GONE }
        hero.background = null; hero.setPadding(0, 0, 0, 0)
        // The Home design is a local page; it only draws the readings handed to it.
        val web = android.webkit.WebView(this)
        web.settings.javaScriptEnabled = true
        web.settings.domStorageEnabled = true // remembers the last outage draw
        web.setBackgroundColor(bg)
        web.isVerticalScrollBarEnabled = false
        ui.addView(web, gap())
        val review = label(15f, Color.rgb(255, 197, 107)).apply { background = shape(Color.rgb(42, 33, 16)); visibility = View.GONE; setPadding(dp(12), dp(14), dp(12), dp(14)) }
        ui.addView(review, gap())
        val views = mutableMapOf<String, TextView>()
        fields.filter { it.first !in listOf("bsoc", "bvolt", "bcur", "status") }.chunked(2).forEach { pair ->
            val r = row()
            for ((key, name) in pair) {
                val v = label(16f, Color.WHITE).apply { background = shape(panel); text = Tr.t("$name\n—"); setPadding(dp(8), dp(12), dp(8), dp(12)) }
                views[key] = v
                r.addView(v, share())
            }
            if (pair.size == 1) r.addView(View(this), share())
            r.visibility = View.GONE // all of these are under Details
            ui.addView(r, gap().apply { leftMargin = -dp(4); rightMargin = -dp(4) })
        }

        val settings = column().apply { visibility = View.GONE }
        fun section(title: String): LinearLayout {
            val box = column().apply { background = shape(panel); setPadding(dp(16), dp(12), dp(16), dp(16)) }
            box.addView(label(15f, Color.rgb(92, 242, 184)).apply { text = Tr.t(title); gravity = Gravity.START; typeface = android.graphics.Typeface.DEFAULT_BOLD; setPadding(0, 0, 0, 0) }, LinearLayout.LayoutParams(-1, -2))
            settings.addView(box, gap())
            return box
        }

        val btBox = section("Settings")
        val phoneBt = android.widget.Switch(this).apply {
            text = Tr.t("Use this phone's Bluetooth"); setTextColor(Color.WHITE); textSize = 17f; minHeight = dp(52)
            isChecked = prefs.getBoolean("phoneBt", false)
            pointerIcon = PointerIcon.getSystemIcon(this@MainActivity, PointerIcon.TYPE_HAND)
        }
        val mac = field(btBox, "BMS MAC (found automatically)", "mac")
        mac.visibility = View.GONE // found automatically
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
        languages.orientation = android.widget.RadioGroup.HORIZONTAL
        for (i in 0 until languages.childCount) (languages.getChildAt(i) as android.widget.RadioButton).apply {
            val on = Tr.arabic == (i == 1)
            buttonDrawable = null; gravity = Gravity.CENTER
            interactive(this, if (on) Color.rgb(92, 242, 184) else Color.rgb(9, 13, 20))
            setTextColor(if (on) Color.rgb(6, 43, 27) else Color.WHITE)
            layoutParams = android.widget.RadioGroup.LayoutParams(0, -2, 1f).apply { setMargins(dp(3), 0, dp(3), 0) }
        }
        btBox.addView(languages, gap())
        val cloudBox = section("Remote access")
        val account = label(14f, Color.WHITE)
        fun showAccount() {
            val signed = !prefs.getString("uid", "").isNullOrEmpty()
            val name = prefs.getString("email", "") ?: ""
            account.text = if (signed && name.isNotEmpty()) name else Tr.t(if (signed) "Signed in" else "Not signed in")
            account.gravity = Gravity.START; account.setPadding(0, 0, 0, 0)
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
        button(cloudBox, "Sign out", Color.rgb(18, 25, 36), LinearLayout.LayoutParams(-1, dp(44))) {
            Cloud.signOut(this); showAccount(); toast("Done"); EventLog.add(this, "Settings", "Signed out")
        }.apply { tag = "out"; textSize = 13f; minHeight = 0; minimumHeight = 0 }
        showAccount()
        val controlBox = section("UPS control")
        val batteryBox = section("Battery")
        val advancedBox = section("Advanced")
        val hardwareBox = column() // battery setup from the UPS
        advancedBox.addView(hardwareBox, gap())
        val bleState = TextView(this).apply { setTextColor(Color.WHITE); textSize = 15f }
        batteryBox.addView(bleState, gap())

        fun startMonitoring() {
            prefs.edit().putString("mac", mac.text.toString().trim().uppercase()).apply()
            val wanted = mutableListOf<String>()
            if (prefs.getBoolean("phoneBt", false)) {
                if (Build.VERSION.SDK_INT >= 31) wanted += listOf("android.permission.BLUETOOTH_CONNECT", "android.permission.BLUETOOTH_SCAN")
                else wanted += "android.permission.ACCESS_FINE_LOCATION"
            }
            val missing = wanted.filter { checkSelfPermission(it) != PackageManager.PERMISSION_GRANTED }.toMutableList()
            if (missing.isNotEmpty()) {
                if (Build.VERSION.SDK_INT >= 33) missing += "android.permission.POST_NOTIFICATIONS"
                afterPermission = { startMonitoring() }
                requestPermissions(missing.toTypedArray(), 2)
                return
            }
            if (Build.VERSION.SDK_INT >= 33) requestPermissions(arrayOf("android.permission.POST_NOTIFICATIONS"), 1)
            if (Build.VERSION.SDK_INT < 31 && prefs.getBoolean("phoneBt", false) && mac.text.isEmpty()) toast("Turn Location on to search")
            stopService(Intent(this, AlertService::class.java))
            prefs.edit().putBoolean("monitor", true).apply()
            startForegroundService(Intent(this, AlertService::class.java))
        }
        // Phone Bluetooth: a small chip, since many people do not need it.
        phoneBt.text = if (Tr.arabic) "بلوتوث الموبايل" else "Phone Bluetooth"
        phoneBt.textSize = 13f; phoneBt.minHeight = dp(48); phoneBt.switchPadding = dp(8)
        val btCard = column().apply { background = shape(panel); setPadding(dp(14), 0, dp(10), 0) }
        btCard.addView(phoneBt, LinearLayout.LayoutParams(-2, -2))
        val btChip = label(14f, Color.rgb(92, 242, 184)).apply {
            interactive(this, panel); minHeight = dp(44); setPadding(dp(16), 0, dp(16), 0)
            text = if (Tr.arabic) "البلوتوث" else "Bluetooth"
            setOnClickListener {
                (btCard.parent as? android.view.ViewGroup)?.removeView(btCard)
                android.app.AlertDialog.Builder(this@MainActivity).setView(btCard)
                    .setPositiveButton(if (Tr.arabic) "إغلاق" else "Close", null).show()
            }
        }
        btChip.visibility = View.GONE // the BT pill in the page opens it
        button(batteryBox, "Bluetooth settings", Color.rgb(18, 25, 36)) { btChip.performClick() }
        ui.addView(btChip, 0, LinearLayout.LayoutParams(-2, -2).apply { gravity = Gravity.END })
        (ui.getChildAt(1).layoutParams as LinearLayout.LayoutParams).topMargin = dp(8)
        val alerts = android.widget.Switch(this).apply {
            text = if (Tr.arabic) "التنبيهات ومراقبة البطارية" else "Alerts and battery monitoring"
            setTextColor(Color.WHITE); textSize = 16f; minHeight = dp(52)
            isChecked = prefs.getBoolean("monitor", true)
        }
        btBox.addView(alerts, gap())
        fun slider(en: String, ar: String, unit: String, key: String, def: Int, min: Int, max: Int) {
            val name = TextView(this).apply { setTextColor(Color.WHITE) }
            fun draw(v: Int) { name.text = (if (Tr.arabic) ar else en) + ":  \u2068" + v + " " + unit + "\u2069" }
            val bar = android.widget.SeekBar(this).apply { this.max = max - min; progress = prefs.getInt(key, def) - min }
            bar.setOnSeekBarChangeListener(object : android.widget.SeekBar.OnSeekBarChangeListener {
                override fun onProgressChanged(s: android.widget.SeekBar, p: Int, user: Boolean) { draw(p + min); if (user) prefs.edit().putInt(key, p + min).apply() }
                override fun onStartTrackingTouch(s: android.widget.SeekBar) {}
                override fun onStopTrackingTouch(s: android.widget.SeekBar) {}
            })
            draw(prefs.getInt(key, def)); batteryBox.addView(name, gap()); batteryBox.addView(bar, gap())
        }
        slider("Low battery alert", "تنبيه انخفاض البطارية", "%", "socLimit", 20, 5, 50)
        slider("Cell difference limit", "حد فرق الخلايا", "mV", "diffLimit", 100, 50, 200)
        advancedBox.addView(android.widget.Switch(this).apply {
            text = if (Tr.arabic) "إيقاف الحركة للأجهزة الضعيفة" else "Stop animation on slow devices"
            setTextColor(Color.WHITE); isChecked = prefs.getBoolean("still", false)
            setOnCheckedChangeListener { _, on -> prefs.edit().putBoolean("still", on).apply() }
        }, gap())
        alerts.setOnCheckedChangeListener { _, on ->
            if (on) startMonitoring()
            else {
                prefs.edit().putBoolean("monitor", false).apply()
                stopService(Intent(this, AlertService::class.java))
            }
        }
        fun monitor() { if (alerts.isChecked) startMonitoring() else alerts.isChecked = true }
        // Lists nearby Bluetooth devices; likely batteries are coloured and listed first.
        @android.annotation.SuppressLint("MissingPermission")
        fun pickDevice() {
            val needed = if (Build.VERSION.SDK_INT >= 31) listOf("android.permission.BLUETOOTH_CONNECT", "android.permission.BLUETOOTH_SCAN")
                else listOf("android.permission.ACCESS_FINE_LOCATION")
            val missing = needed.filter { checkSelfPermission(it) != PackageManager.PERMISSION_GRANTED }
            if (missing.isNotEmpty()) {
                afterPermission = { pickDevice() }
                requestPermissions(missing.toTypedArray(), 2)
                return
            }
            val scanner = getSystemService(android.bluetooth.BluetoothManager::class.java).adapter?.bluetoothLeScanner
            if (scanner == null) { toast("Turn Bluetooth on"); return }
            stopService(Intent(this, AlertService::class.java)) // a connected battery does not advertise
            val found = mutableListOf<Triple<String, String, Boolean>>() // address, name, likely BMS
            val list = object : android.widget.ArrayAdapter<String>(this, android.R.layout.simple_list_item_1) {
                override fun getView(position: Int, convertView: View?, parent: android.view.ViewGroup): View {
                    val v = super.getView(position, convertView, parent) as TextView
                    v.setTextColor(if (found[position].third) Color.rgb(92, 242, 184) else Color.WHITE)
                    return v
                }
            }
            val callback = object : android.bluetooth.le.ScanCallback() {
                override fun onScanResult(type: Int, result: android.bluetooth.le.ScanResult) {
                    val address = result.device.address
                    val name = result.scanRecord?.deviceName ?: ""
                    val likely = name.startsWith("JK", true) || result.scanRecord?.serviceUuids?.any { it.uuid.toString().startsWith("0000ffe0") } == true
                    if ((name.isEmpty() && !likely) || found.any { it.first == address }) return
                    val at = if (likely) 0 else found.size
                    found.add(at, Triple(address, name.ifEmpty { address }, likely))
                    list.setNotifyOnChange(false); list.clear()
                    list.addAll(found.map { it.second + if (it.third) (if (Tr.arabic) "  ● مرشح BMS" else "  ● likely BMS") else "" })
                    list.notifyDataSetChanged()
                }
            }
            var chosen = false
            val dialog = AlertDialog.Builder(this).setTitle(if (Tr.arabic) "اختر البطارية" else "Choose the battery")
                .setAdapter(list) { _, at ->
                    chosen = true
                    mac.setText(found[at].first)
                    monitor()
                }
                .setNegativeButton(Tr.t("Close"), null).create()
            dialog.setOnDismissListener {
                try { scanner.stopScan(callback) } catch (e: Exception) {}
                if (!chosen) monitor()
            }
            dialog.show()
            scanner.startScan(callback)
            dialog.listView.postDelayed({ try { scanner.stopScan(callback) } catch (e: Exception) {} }, 15000)
        }
        val change = label(13f, Color.rgb(92, 242, 184)).apply {
            text = if (Tr.arabic) "تغيير الجهاز" else "Change device"
            minHeight = dp(40); isClickable = true; isFocusable = true
            visibility = if (phoneBt.isChecked) View.VISIBLE else View.GONE
            setOnClickListener { pickDevice() }
        }
        // Two equal full-width rows under a title, inside the app-styled dialog.
        btCard.background = null; btCard.setPadding(dp(20), dp(20), dp(20), dp(4))
        btCard.addView(label(18f, Color.WHITE).apply { text = if (Tr.arabic) "إعدادات البلوتوث" else "Bluetooth settings"; gravity = Gravity.START; setPadding(0, 0, 0, dp(4)) }, 0, LinearLayout.LayoutParams(-1, -2))
        phoneBt.textSize = 16f; phoneBt.background = shape(Color.rgb(18, 25, 36)); phoneBt.setPadding(dp(16), 0, dp(16), 0)
        phoneBt.layoutParams = LinearLayout.LayoutParams(-1, dp(52)).apply { topMargin = dp(8) }
        change.textSize = 16f; interactive(change, Color.rgb(18, 25, 36))
        btCard.addView(change, LinearLayout.LayoutParams(-1, dp(52)).apply { topMargin = dp(8) })
        phoneBt.setOnCheckedChangeListener { _, on ->
            prefs.edit().putBoolean("phoneBt", on).apply()
            change.visibility = if (on) View.VISIBLE else View.GONE
            if (on) pickDevice()
            else if (prefs.getBoolean("monitor", true)) startMonitoring()
        }

        // The control key comes from the account, so there is nothing to type.
        fun request(path: String, done: (JSONObject) -> Unit) {
            thread {
                fun send(): JSONObject? {
                    val key = prefs.getString("pin", "") ?: ""
                    if (key.isEmpty()) return null // never send a guess: the PC locks after 10 wrong keys
                    val c = URL("http://$ip:8765/$path&pin=$key").openConnection() as HttpURLConnection
                    c.connectTimeout = 3000; c.readTimeout = 20000
                    return JSONObject(c.inputStream.bufferedReader().use { it.readText() })
                }
                fun refused(r: JSONObject?) = r == null || r.optString("result").contains("pin", true)
                try {
                    var reply = send()
                    if (refused(reply)) { Cloud.get(this, 0); reply = send() }
                    val result = reply
                    if (result == null || refused(result)) toast("Sign in to the same account on the PC and phone")
                    else runOnUiThread { if (!isFinishing) done(result) }
                } catch (e: Exception) { toast("Control works on home Wi-Fi only") }
            }
        }
        // UPS options; the PC decides what the phone may change.
        val names = mapOf("E" to "ECO mode", "N" to "Advanced ECO", "A" to "Buzzer", "B" to "Alarm on battery", "P" to "Alarm on bypass",
            "R" to "Auto restart", "C" to "Cold start", "D" to "Battery check", "S" to "Deep discharge protection",
            "O" to "Bypass when off", "F" to "Forbid bypass", "G" to "Green mode", "V" to "Converter mode",
            "L" to "Site fault detection", "J" to "Programmable outlets", "W" to "Limited runtime on battery")
        val warnings = mapOf("E" to "Output comes straight from mains.", "N" to "Inverter turns off; switching to battery is slower.",
            "S" to "Turning it off can damage the battery.", "O" to "Output stays live while the UPS is off.",
            "F" to "Output cuts on overload or fault.", "G" to "May cut output when load is low.", "V" to "Changes output frequency.",
            "J" to "May turn outlets off on battery.", "W" to "May cut output after a set time.")
        val values = listOf("HEL" to "ECO voltage - Min", "HEH" to "ECO voltage - Max",
            "FREL" to "ECO frequency - Min", "FREH" to "ECO frequency - Max",
            "PLV" to "Bypass voltage - Min", "PHV" to "Bypass voltage - Max",
            "PSF" to "Bypass frequency - Min", "PGF" to "Bypass frequency - Max",
            "BATN" to "Batteries in series", "BATGN" to "Parallel groups")
        val optionsBox = column()
        controlBox.addView(optionsBox, gap())
        // The PC checks the key and refuses the test on battery or with a low battery.
        controlBox.addView(TextView(this).apply {
            text = Tr.t("Battery test"); textSize = 13f; setTextColor(Color.WHITE)
            typeface = android.graphics.Typeface.DEFAULT_BOLD; setPadding(dp(4), dp(10), dp(4), dp(2))
        })
        val tests = row()
        for ((name, command) in listOf("10-second test" to "T", "Cancel test" to "CT")) {
            button(tests, name, Color.rgb(9, 13, 20), LinearLayout.LayoutParams(0, -2, 1f).apply { setMargins(dp(3), dp(6), dp(3), 0) }) {
                AlertDialog.Builder(this).setTitle(Tr.t(name)).setMessage(Tr.t("Send this to the UPS?"))
                    .setNegativeButton(Tr.t("No"), null)
                    .setPositiveButton(Tr.t("Yes")) { _, _ ->
                        request("cmd?c=$command") {
                            toast(it.optString("result"))
                            EventLog.add(this, "UPS", name, it.optString("result"))
                        }
                    }.show()
            }
        }
        controlBox.addView(tests)
        fun loadOptions() {
            request("opt?") { reply ->
                val options = reply.optJSONObject("options")
                if (options == null) toast(reply.optString("result"))
                else {
                    // Update the buttons in place so the list never jumps.
                    // Tiles like the Details page: value on top, name under it, two in a line.
                    fun styled(value: String): CharSequence {
                        val at = value.lastIndexOf(": ")
                        if (at < 0) return value
                        val state = value.substring(at + 2)
                        return android.text.SpannableString(state + "\n" + value.substring(0, at)).apply {
                            setSpan(android.text.style.ForegroundColorSpan(if (state == Tr.t("Off")) Color.rgb(152, 163, 184) else Color.rgb(92, 242, 184)), 0, state.length, 33)
                            setSpan(android.text.style.RelativeSizeSpan(1.25f), 0, state.length, 33)
                            setSpan(android.text.style.ForegroundColorSpan(Color.rgb(152, 163, 184)), state.length, length, 33)
                            setSpan(android.text.style.RelativeSizeSpan(0.85f), state.length, length, 33)
                        }
                    }
                    fun header(en: String, ar: String, into: LinearLayout = optionsBox) {
                        if (into.findViewWithTag<View>(en) != null) return
                        into.addView(TextView(this).apply {
                            tag = en; text = if (Tr.arabic) ar else en; textSize = 13f; setTextColor(Color.WHITE)
                            typeface = android.graphics.Typeface.DEFAULT_BOLD; setPadding(dp(4), dp(10), dp(4), dp(2))
                        })
                    }
                    fun item(id: String, text: String, into: LinearLayout = optionsBox, action: () -> Unit) {
                        val old = into.findViewWithTag<Button>(id)
                        if (old != null) { old.text = styled(Tr.t(text)); old.setOnClickListener { action() }; return }
                        val last = into.getChildAt(into.childCount - 1) as? LinearLayout
                        val line = if (id != "PF" && last != null && last.childCount < 2) last
                            else LinearLayout(this).also { into.addView(it) }
                        val cell = LinearLayout.LayoutParams(0, -2, 1f).apply { setMargins(dp(3), dp(6), dp(3), 0) }
                        button(line, text, Color.rgb(9, 13, 20), cell, action).apply {
                            tag = id; this.text = styled(Tr.t(text)); gravity = Gravity.CENTER
                            stateListAnimator = null; minHeight = dp(64); setPadding(dp(4), dp(8), dp(4), dp(8))
                        }
                    }
                    fun change(title: String, warning: String, command: String) {
                        AlertDialog.Builder(this).setTitle(title)
                            .setMessage((if (warning.isEmpty()) "" else Tr.t(warning) + "\n\n") + Tr.t("Change this setting?"))
                            .setNegativeButton(Tr.t("No"), null)
                            .setPositiveButton(Tr.t("Yes")) { _, _ ->
                                request("set?c=$command") { toast(it.optString("result")); EventLog.add(this, "Settings", "UPS setting: $title", it.optString("result")); loadOptions() }
                            }.show()
                    }
                    header("Modes", "الأوضاع")
                    for (code in options.keys()) {
                        val on = options.getBoolean(code)
                        val name = names[code] ?: code
                        val text = Tr.t(name) + ": " + Tr.t(if (on) "On" else "Off")
                        item(code, text) {
                            change(text, warnings[code] ?: "", (if (on) "PD" else "PE") + code)
                        }
                    }
                    val limits = reply.optJSONObject("limits")
                    for ((command, name) in values) {
                        if (limits?.has(command) != true) continue
                        val now = limits.optString(command)
                        when {
                            command.startsWith("BAT") -> header("Battery setup", "إعداد البطارية", hardwareBox)
                            command.startsWith("HE") || command.startsWith("FRE") -> header("ECO limits", "حدود ECO")
                            else -> header("Bypass limits", "حدود الـBypass")
                        }
                        item(command, Tr.t(name) + ": " + now, if (command.startsWith("BAT")) hardwareBox else optionsBox) {
                            val number = EditText(this).apply {
                                setText(now)
                                inputType = InputType.TYPE_CLASS_NUMBER or InputType.TYPE_NUMBER_FLAG_DECIMAL
                            }
                            AlertDialog.Builder(this).setTitle(Tr.t(name)).setView(number)
                                .setNegativeButton(Tr.t("Close"), null)
                                .setPositiveButton(Tr.t("Set")) { _, _ ->
                                    val v = number.text.toString().toDoubleOrNull()
                                    val formatted = when {
                                        v == null -> null
                                        !(command.startsWith("FRE") || command == "PSF" || command == "PGF") && v % 1.0 != 0.0 -> null
                                        command == "BATN" -> "%d".format(java.util.Locale.US, v.toInt())
                                        command == "BATGN" -> "%02d".format(java.util.Locale.US, v.toInt())
                                        command.startsWith("FRE") || command == "PSF" || command == "PGF" -> "%04.1f".format(java.util.Locale.US, v)
                                        else -> "%03d".format(java.util.Locale.US, v.toInt())
                                    }
                                    val warning = if (command.startsWith("BAT")) "Changes charge and runtime estimates. Your 24 V unit = 2 batteries."
                                        else "Check the value; it affects equipment protection."
                                    if (formatted == null) toast("Invalid value") else change(Tr.t(name) + ": " + formatted, warning, command + formatted)
                                }.show()
                        }
                    }
                }
            }
        }

        // Entries starting with "#" are group titles.
        val details = listOf(
            "#UPS" to "UPS",
            "status" to "Status",
            "in" to "Input",
            "out" to "Output",
            "load" to "Load",
            "freq" to "Frequency",
            "temp" to "UPS temperature",
            "batt" to "UPS battery",
            "line" to "Input source (estimate)",
            "linestat" to "Last minute",
            "usoc" to "Charge from UPS voltage",
            "u_mode" to "UPS mode",
            "u_warn" to "UPS warnings",
            "u_outfreq" to "Output frequency",
            "u_outamp" to "Output current",
            "u_bus" to "Internal DC voltage",
            "infault" to "Input voltage at last fault",
            "u_pct" to "Charge (UPS estimate)",
            "u_mins" to "Runtime (UPS estimate)",
            "u_count" to "Batteries in series",
            "u_test" to "Battery test",
            "u_shutdown" to "Scheduled shutdown",
            "u_beeper" to "Buzzer",
            "u_fault" to "UPS fault code",
            "u_model" to "Model",
            "u_rating" to "Rated power",
            "u_outrating" to "Rated output",
            "u_serial" to "Serial number",
            "u_fw" to "Firmware",
            "#Battery" to "Battery",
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
            "#BMS settings" to "BMS settings (read only)",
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
            "s_start" to "Balance start voltage",
            "s_soc100" to "SOC 100% voltage",
            "s_soc0" to "SOC 0% voltage",
            "s_rcv" to "Charge request voltage (RCV)",
            "s_chgdelay" to "Charge overcurrent delay",
            "s_chgrec" to "Charge overcurrent recovery",
            "s_disdelay" to "Discharge overcurrent delay",
            "s_disrec" to "Discharge overcurrent recovery",
            "s_scprec" to "Short circuit recovery",
            "s_cotr" to "Charge high temperature recovery",
            "s_dotr" to "Discharge high temperature recovery",
            "s_cutr" to "Charge low temperature recovery",
            "s_motr" to "MOSFET temperature recovery",
            "s_swchg" to "Charging allowed",
            "s_swdis" to "Discharging allowed",
            "s_swbal" to "Balancer",
            "s_capset" to "Set capacity",
            "s_scpdelay" to "Short circuit delay",
            "s_sleepv" to "Smart sleep voltage",
            "s_rfv" to "Float voltage (RFV)",
            "s_dutp" to "Discharge low temperature cutoff",
            "s_dutpr" to "Discharge low temperature recovery",
            "s_addr" to "Device address",
            "s_precharge" to "Precharge time",
            "s_heaton" to "Heating start temperature",
            "s_heatoff" to "Heating stop temperature",
            "s_sleeph" to "Smart sleep time",
            "s_heat" to "Heating enabled",
            "s_notemp" to "Temperature sensors disabled",
            "s_lcd" to "Display always on",
            "s_spchg" to "Special charger",
            "s_sleep" to "Smart sleep",
            "s_store" to "Timed stored data",
            "s_float" to "Charging float mode",
            "s_wr1" to "Set wire resistance 1",
            "s_wr2" to "Set wire resistance 2",
            "s_wr3" to "Set wire resistance 3",
            "s_wr4" to "Set wire resistance 4",
            "s_wr5" to "Set wire resistance 5",
            "s_wr6" to "Set wire resistance 6",
            "s_wr7" to "Set wire resistance 7",
            "s_wr8" to "Set wire resistance 8",
            "s_wr9" to "Set wire resistance 9",
            "s_wr10" to "Set wire resistance 10",
            "s_wr11" to "Set wire resistance 11",
            "s_wr12" to "Set wire resistance 12",
            "s_wr13" to "Set wire resistance 13",
            "s_wr14" to "Set wire resistance 14",
            "s_wr15" to "Set wire resistance 15",
            "s_wr16" to "Set wire resistance 16",
            "s_wr17" to "Set wire resistance 17",
            "s_wr18" to "Set wire resistance 18",
            "s_wr19" to "Set wire resistance 19",
            "s_wr20" to "Set wire resistance 20",
            "s_wr21" to "Set wire resistance 21",
            "s_wr22" to "Set wire resistance 22",
            "s_wr23" to "Set wire resistance 23",
            "s_wr24" to "Set wire resistance 24",
            "s_wr25" to "Set wire resistance 25",
            "s_wr26" to "Set wire resistance 26",
            "s_wr27" to "Set wire resistance 27",
            "s_wr28" to "Set wire resistance 28",
            "s_wr29" to "Set wire resistance 29",
            "s_wr30" to "Set wire resistance 30",
            "s_wr31" to "Set wire resistance 31",
            "s_wr32" to "Set wire resistance 32",
            "#Live status" to "Live status",
            "x_alarms" to "Active alarms",
            "x_balaction" to "Balancing now",
            "x_precharging" to "Precharging",
            "x_heating" to "Heating",
            "x_emergency" to "Emergency time left",
            "x_chgstate" to "Charge stage",
            "x_chgtime" to "Time in charge stage",
            "#BMS information" to "BMS information",
            "i_uptime" to "Device uptime",
            "i_poweron" to "Power on count",
            "i_date" to "Manufacturing date",
            "i_serial" to "Serial number",
            "i_uart1" to "UART1 protocol",
            "i_can" to "CAN protocol",
            "i_lcdtrig" to "Buzzer trigger (code)",
            "i_lcdon" to "Buzzer trigger value",
            "i_lcdoff" to "Buzzer release value",
            "i_period" to "Data store period",
            "#Cells" to "Cells") + (1..32).map { "x_cell$it" to "Cell $it" }
        val detailsBox = section("Details")
        (detailsBox.getChildAt(0) as TextView).apply { visibility = View.GONE }
        detailsBox.background = null; detailsBox.setPadding(0, 0, 0, 0) // its cards sit on the page
        val detailsView = DetailsView(this)
        detailsBox.addView(detailsView, gap())

        // Tapping a Home card lists the readings behind it.
        var latest: Map<String, String> = mapOf()
        fun open(card: String) {
            val (title, keys) = when (card) {
                "battery" -> "Battery" to listOf("bsoc", "bvolt", "bcur", "x_power", "x_health", "x_cycles", "x_chgstate", "x_charge", "x_discharge")
                "mains" -> "Mains" to listOf("status", "in", "freq")
                "ups" -> "UPS" to listOf("status", "in", "out", "freq", "temp", "load")
                "load" -> "Load" to listOf("load", "out")
                "cells" -> "Cells" to listOf("bdiff", "x_avg", "x_high", "x_low", "x_balaction") + (1..32).map { "x_cell$it" }
                "temp" -> "Temperature" to listOf("btemp", "x_t1", "x_t2", "x_mos", "temp")
                else -> "Remaining" to listOf("brem", "x_capacity", "bsoc", "x_cycled")
            }
            val names = details.toMap()
            val rows = keys.mapNotNull { key -> latest[key]?.let { Tr.t(names[key] ?: key) + ":  \u2068" + Tr.t(it) + "\u2069" } }
            grow(Tr.t(title), rows)
        }
        var zoomed = false
        web.addJavascriptInterface(object {
            @android.webkit.JavascriptInterface
            fun zoomed(on: Boolean) { runOnUiThread { zoomed = on } }
            @android.webkit.JavascriptInterface
            fun tap(card: String) { runOnUiThread { if (card == "bt") btChip.performClick() else open(card) } }
        }, "app")
        web.loadUrl("file:///android_asset/home.html")
        hero.setOnClickListener { open("battery") }
        for ((key, view) in views) view.setOnClickListener {
            open(when (key) { "bdiff" -> "cells"; "btemp" -> "temp"; "brem" -> "remaining"; "load" -> "load"; else -> "ups" })
        }

        // UPS options are shown directly in Settings, as in design v5.
        // Alerts start by themselves the first time; "Stop monitoring" is remembered.
        if (!prefs.contains("monitor")) startMonitoring()
        // Switched on, but the service may be gone after a phone restart. A running one is left as it is.
        else if (prefs.getBoolean("monitor", true) && (!prefs.getBoolean("phoneBt", false) ||
                checkSelfPermission(if (Build.VERSION.SDK_INT >= 31) "android.permission.BLUETOOTH_CONNECT" else "android.permission.ACCESS_FINE_LOCATION") == PackageManager.PERMISSION_GRANTED))
            startForegroundService(Intent(this, AlertService::class.java))

        val logBox = section("Log")
        (logBox.getChildAt(0) as TextView).text = if (Tr.arabic) "السجل" else "Log"
        button(logBox, "Open log", Color.rgb(18, 25, 36)) { LogScreen.open(this) }
            .text = if (Tr.arabic) "فتح السجل" else "Open log"

        // One page per tab, so each screen holds one kind of thing.
        fun page(vararg boxes: View) = column().apply {
            setPadding(dp(16), dp(4), dp(16), dp(24))
            boxes.forEach { settings.removeView(it); addView(it, gap()) }
        }
        (btBox.getChildAt(0) as TextView).apply {
            text = if (Tr.arabic) "عام" else "General"; setTextColor(Color.rgb(92, 242, 184))
        }
        // Settings in sections, one shown at a time, as on the PC (PC shutdown is PC only).
        val groups = listOf(page(btBox, cloudBox, logBox), page(controlBox), page(batteryBox), page(advancedBox))
        val chips = row().apply { setPadding(dp(13), dp(8), dp(13), 0) }
        val chipButtons = mutableListOf<Button>()
        fun pick(at: Int) {
            groups.forEachIndexed { i, g -> g.visibility = if (i == at) View.VISIBLE else View.GONE }
            chipButtons.forEachIndexed { i, b ->
                interactive(b, if (i == at) Color.rgb(92, 242, 184) else panel, 99)
                b.setTextColor(if (i == at) Color.rgb(6, 43, 27) else Color.WHITE)
            }
        }
        listOf("General", "UPS device", "Battery", "Advanced").forEachIndexed { i, name ->
            val b = button(chips, name, panel, share()) { pick(i) }
            b.textSize = 13f; b.maxLines = 1; b.minWidth = 0; b.minimumWidth = 0; b.stateListAnimator = null; b.setPadding(0, 0, 0, 0)
            chipButtons.add(b)
        }
        val settingsPage = column()
        settingsPage.addView(chips)
        groups.forEach { settingsPage.addView(it) }
        pick(0)
        val pages = listOf(ui, page(detailsBox), settingsPage)
        val tabs = row()
        val tabButtons = mutableListOf<Button>()
        var current = 0
        val history = mutableListOf<Int>()
        fun show(index: Int) {
            current = index
            if (index == 2) loadOptions()
            pages.forEachIndexed { i, p -> p.visibility = if (i == index) View.VISIBLE else View.GONE }
            tabButtons.forEachIndexed { i, b ->
                interactive(b, if (i == index) Color.rgb(92, 242, 184) else panel, 99)
                b.setTextColor(if (i == index) Color.rgb(6, 43, 27) else Color.LTGRAY)
                if (i != index) b.background = RippleDrawable(ColorStateList.valueOf(Color.argb(60, 255, 255, 255)), null, shape(Color.WHITE, radius = 99))
            }
        }
        listOf("Home", "Details", "Settings").forEachIndexed { index, name ->
            val b = button(tabs, name, panel, share()) {
                if (index != current) { history.remove(current); history.add(current) }
                show(index)
            }
            b.textSize = 12f
            b.minHeight = dp(48); b.minimumHeight = dp(48); b.minWidth = 0; b.minimumWidth = 0
            b.stateListAnimator = null; b.setPadding(0, 0, 0, 0); b.maxLines = 1
            tabButtons.add(b)
        }
        review.setOnClickListener { history.add(current); show(1) }
        closeSettings = {
            when {
                current == 0 && zoomed -> { zoomed = false; web.evaluateJavascript("zoom(null)", null); true }
                history.isNotEmpty() -> { show(history.removeAt(history.lastIndex)); true }
                current != 0 -> { show(0); true }
                else -> false
            }
        }

        // Keeps the column readable on tablets, desktop mode and external screens.
        val wrap = android.widget.FrameLayout(this)
        // Measured on every layout, so rotating or resizing the window keeps the limit.
        val stack = object : LinearLayout(this) {
            override fun onMeasure(w: Int, h: Int) {
                val max = dp(600)
                super.onMeasure(if (MeasureSpec.getSize(w) > max) MeasureSpec.makeMeasureSpec(max, MeasureSpec.EXACTLY) else w, h)
            }
        }.apply { orientation = LinearLayout.VERTICAL }
        pages.forEach { stack.addView(it) }
        wrap.addView(stack, android.widget.FrameLayout.LayoutParams(-1, -2, Gravity.CENTER_HORIZONTAL))
        val scroll = ScrollView(this).apply { isSmoothScrollingEnabled = true; addView(wrap) }
        setContentView(column().apply {
            setBackgroundColor(bg); fitsSystemWindows = true
            addView(scroll, LinearLayout.LayoutParams(-1, 0, 1f))
            tabs.background = shape(panel, radius = 99); tabs.setPadding(dp(2), dp(6), dp(2), dp(6))
            addView(tabs, LinearLayout.LayoutParams(-1, -2).apply { setMargins(dp(16), dp(6), dp(16), dp(10)) })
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
                    // At home, fetch the control key from the account if it is still missing.
                    if (home != null && prefs.getString("pin", "").isNullOrEmpty()) Cloud.get(this, 60)
                    // The cloud is used only when the PC is out of reach, once a minute at most.
                    val data = home ?: Cloud.get(this, 60)
                    val cloudNote = if (home != null) "" else if (data != null) Cloud.note(data) else Cloud.problem(this)
                    runOnUiThread {
                        // Learn the PC's address from the account.
                        val cloudIp = if (home == null) data?.optString("ip", "") ?: "" else ""
                        if (cloudIp.isNotEmpty() && cloudIp != ip) {
                            ip = cloudIp
                            prefs.edit().putString("ip", ip).apply()
                        }
                        for ((key, name) in fields) views[key]?.text = Tr.t(name) + "\n\u2068" + Tr.t(data?.optString(key, "—") ?: "—") + "\u2069"
                        val src = data?.optString("bsrc", "") ?: ""
                        // The PC's own Bluetooth wins over this phone's.
                        val b = BmsState.data?.takeIf { src != "pc" && System.currentTimeMillis() - it.time < 15000 }
                        if (b != null) {
                            views["bdiff"]?.text = Tr.t("Cell difference\n%.3f V".format(java.util.Locale.US, b.diff))
                            views["btemp"]?.text = Tr.t("Battery temperature\n${b.temp} °C")
                            views["brem"]?.text = Tr.t("Remaining\n%.1f Ah".format(java.util.Locale.US, b.remaining))
                        }
                        // This phone's readings (when in use) fill in and replace what the PC sent.
                        val all = mutableMapOf<String, String>()
                        for ((key, _) in details) if (data?.has(key) == true) all[key] = data.optString(key)
                        if (b != null) { all.putAll(BmsState.cells); all.putAll(BmsState.settings); all.putAll(BmsState.info) }
                        // A reading nobody listed yet (a new device type) still shows, under its own key.
                        val everything = mutableMapOf<String, String>()
                        data?.keys()?.forEach { if (it !in secret) everything[it] = data.optString(it) }
                        everything.putAll(all)
                        val known = details.map { it.first }.toSet()
                        val extras = everything.keys.filter { it !in known && it !in appOnly && !it.startsWith("_") }.sorted()
                        val (bmsExtra, upsExtra) = extras.partition { it.startsWith("x_") || it.startsWith("s_") || it.startsWith("i_") }
                        fun named(keys: List<String>) = keys.map { it to (everything["_n_$it"] ?: it) }
                        val rows = details.toMutableList()
                        if (upsExtra.isNotEmpty()) rows.addAll(rows.indexOfFirst { it.first == "#Battery" }, named(upsExtra))
                        if (bmsExtra.isNotEmpty()) rows.addAll(rows.indexOfFirst { it.first == "#Cells" }, named(bmsExtra))
                        for (key in extras) all[key] = everything.getValue(key)
                        detailsView.show(rows, all)
                        latest = all
                        val count = detailsView.notes
                        review.visibility = if (count > 0) View.VISIBLE else View.GONE
                        review.text = if (Tr.arabic) "تحتاج مراجعة: $count" else "Needs review: $count"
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
                        // Charging speed: watts, percent per hour and a rough time to full.
                        fun number(t: String?) = t?.substringBefore(' ')?.toDoubleOrNull()
                        val volts = b?.volt?.toDouble() ?: number(data?.optString("bvolt"))
                        val rate = b?.amp?.toDouble() ?: number(data?.optString("bcur"))
                        if (volts != null && rate != null && rate > 0.05) {
                            var speed = (if (Tr.arabic) "سرعة الشحن: " else "Charging speed: ") + "%.0f W".format(java.util.Locale.US, volts * rate)
                            val capacity = number(all["x_capacity"])
                            val left = number(all["brem"])
                            if (capacity != null && capacity > 0) {
                                speed += "  |  %.1f %%/h".format(java.util.Locale.US, rate / capacity * 100)
                                if (left != null && capacity - left > 0.05) speed += "\n" + (if (Tr.arabic) "للامتلاء تقريباً: " else "Full in about: ") +
                                    "%d min".format(java.util.Locale.US, Math.round((capacity - left) / rate * 60))
                            }
                            line.text = line.text.toString() + "\n" + speed
                        }
                        info.text = Tr.t(listOf(cloudNote, BmsState.status, BmsState.pc).filter { it.isNotEmpty() && it != "Battery connected" }.joinToString("\n"))
                        info.visibility = if (info.text.isEmpty()) View.GONE else View.VISIBLE
                        bleState.text = if (prefs.getBoolean("phoneBt", false)) Tr.t(BmsState.status)
                            else if (Tr.arabic) "بلوتوث الموبايل مطفي، قراءة البطارية من الحاسبة" else "Phone Bluetooth is off; the battery is read by the PC"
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
                        val low = (hasUps && f[1] == '1') || ((b?.soc ?: pcSoc.takeWhile { it.isDigit() }.toIntOrNull()) ?: 100) <= prefs.getInt("socLimit", 20)
                        state.text = Tr.t(when {
                            fault -> "Fault"
                            charging -> if (bypass) "Charging (ECO / bypass)" else if (hasUps) "Charging (mains on)" else "Charging"
                            !hasUps -> "UPS not connected"
                            low -> "On battery, low"
                            else -> "On battery"
                        })
                        // Also saved while the app is open with monitoring off.
                        if (onBattery && amps != null && amps < -0.3) prefs.edit().putFloat("lastDraw", (-amps).toFloat()).apply()
                        // Everything the 3D view draws, with a dash for anything missing.
                        val shown = all.toMutableMap()
                        shown["soc"] = soc.text.toString()
                        shown["state"] = state.text.toString()
                        if (volts != null) shown["volt"] = "%.2f V".format(java.util.Locale.US, volts)
                        if (rate != null) shown["amp"] = "%.2f A".format(java.util.Locale.US, rate)
                        if (volts != null && rate != null) shown["watt"] = "%.0f W".format(java.util.Locale.US, volts * rate)
                        val capacity = number(all["x_capacity"])
                        val left = number(all["brem"])
                        shown["eta"] = if (rate != null && rate > 0.05 && capacity != null && left != null && capacity - left > 0.05) {
                            val minutes = Math.round((capacity - left) / rate * 60)
                            if (Tr.arabic) "للامتلاء: ${minutes / 60} س ${minutes % 60} د" else "Full in ${minutes / 60} h ${minutes % 60} min"
                        } else if (Tr.arabic) "البطارية" else "Battery"
                        if (f.isNotEmpty()) shown["mainsNote"] = if (f[0] == '0') { if (Tr.arabic) "موجودة" else "On" } else { if (Tr.arabic) "مقطوعة" else "Lost" }
                        fun flag(on: Boolean) = if (on) "1" else "0"
                        shown["ar"] = flag(Tr.arabic)
                        shown["hasUps"] = flag(hasUps)
                        shown["onBattery"] = flag(onBattery)
                        shown["bypass"] = flag(bypass)
                        shown["fault"] = flag(fault)
                        shown["low"] = flag(low)
                        shown["bt"] = flag(b != null)
                        shown["lineText"] = data?.optString("line", "")?.let { Tr.t(it) } ?: ""
                        shown["diffLimit"] = prefs.getInt("diffLimit", 100).toString()
                        shown["lastDraw"] = prefs.getFloat("lastDraw", 0f).toString()
                        shown["outAt"] = prefs.getLong("outAt", 0L).toString()
                        shown["still"] = if (prefs.getBoolean("still", false)) "1" else "0"
                        web.evaluateJavascript("window.render&&render(${JSONObject(shown as Map<*, *>)})", null)
                        btChip.text = if (b != null) { if (Tr.arabic) "البلوتوث متصل" else "Bluetooth connected" }
                            else if (phoneBt.isChecked) { if (Tr.arabic) "البلوتوث يبحث" else "Bluetooth on" }
                            else { if (Tr.arabic) "البلوتوث مطفي" else "Bluetooth off" }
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
