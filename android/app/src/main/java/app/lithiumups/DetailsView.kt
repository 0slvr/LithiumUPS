package app.lithiumups

import android.content.Context
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.view.Gravity
import android.view.View
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.TextView

// "All details": problems first, key numbers, cell bars, then folding groups. Read only.
class DetailsView(context: Context) : LinearLayout(context) {
    private class Issue(val bad: Boolean, val text: String, val group: String, val key: String)

    private val red = Color.rgb(240, 90, 90)
    private val amber = Color.rgb(252, 185, 0)
    private val green = Color.rgb(108, 203, 95)
    private val card = Color.rgb(13, 18, 26)
    private var items: List<Pair<String, String>> = listOf()
    private var all: Map<String, String> = mapOf()
    private val teal = Color.rgb(92, 242, 184)
    private val muted = Color.rgb(152, 163, 184)
    private val tile = Color.rgb(9, 13, 20)
    private var tab = ""
    private var cell: String? = null
    private var marked: String? = null

    // Only BMS setting advice can be ignored; live faults always show. A changed value brings the warning back.
    private val prefs = context.getSharedPreferences("warnings", Context.MODE_PRIVATE)
    private fun mark(issue: Issue) = issue.key + "=" + all[issue.key]
    private fun ignored() = prefs.getStringSet("ignored", emptySet()) ?: emptySet()

    val notes get() = if (all.isEmpty()) 0 else issues().size

    init { orientation = VERTICAL; show(listOf(), mapOf()) }

    private fun s(en: String, ar: String) = if (Tr.arabic) ar else en
    private fun dp(v: Int) = (v * resources.displayMetrics.density).toInt()
    private fun num(key: String) = all[key]?.trim()?.substringBefore(' ')?.toDoubleOrNull()
    private fun back(color: Int, radius: Int = 20) = GradientDrawable().apply { setColor(color); cornerRadius = dp(radius).toFloat(); setStroke(dp(1), Color.rgb(28, 37, 51)) }
    private fun tint(c: Int) = Color.argb(48, Color.red(c), Color.green(c), Color.blue(c))
    private fun text(value: String, size: Float = 14f, color: Int = Color.WHITE) = TextView(context).apply {
        text = value; textSize = size; setTextColor(color); gravity = Gravity.START
    }
    private fun box(color: Int) = LinearLayout(context).apply {
        orientation = VERTICAL; background = back(color); setPadding(dp(12), dp(10), dp(12), dp(10))
    }
    private fun gap() = LayoutParams(-1, -2).apply { topMargin = dp(8) }
    private fun bold(v: TextView) = v.apply { typeface = android.graphics.Typeface.DEFAULT_BOLD }

    fun open(id: String) { tab = id; marked = null; draw() }

    fun show(list: List<Pair<String, String>>, values: Map<String, String>) {
        if (childCount > 0 && list == items && values == all) return
        items = list; all = values.toMap(); draw()
    }

    private fun issues(): List<Issue> {
        val out = mutableListOf<Issue>()
        fun add(bad: Boolean, key: String, group: String, en: String, ar: String) { out.add(Issue(bad, s(en, ar), group, key)) }
        all["x_alarms"]?.takeIf { it != "None" }?.let { add(true, "x_alarms", "#Live status", "BMS alarm: $it", "إنذار من الـBMS: $it") }
        // bit 4 = full, bit 19 = password reminder: not faults (same as BmsReader.fault)
        all["x_errors"]?.takeIf { e -> (e.removePrefix("0x").toLongOrNull(16) ?: 0L) and ((1L shl 4) or (1L shl 19)).inv() != 0L && all["x_alarms"] == "None" }?.let {
            add(false, "x_errors", "#Battery", "Unnamed BMS error bit $it: check the JK app", "بت خطأ غير معرّف $it: تأكد منه بتطبيق JK")
        }
        if (all["x_charge"] == "Off") add(true, "x_charge", "#Battery", "Charge switch is off", "مفتاح الشحن مطفي")
        if (all["x_discharge"] == "Off") add(true, "x_discharge", "#Battery", "Discharge switch is off", "مفتاح التفريغ مطفي")
        // The same limit as the slider in Settings, the colours and the alert.
        val limit = context.getSharedPreferences("MainActivity", Context.MODE_PRIVATE).getInt("diffLimit", 100) / 1000.0
        num("bdiff")?.let { if (it >= limit) add(true, "bdiff", "#Battery", "Cells are unbalanced: $it V", "الخلايا غير متوازنة: $it V") }
        all["u_warn"]?.takeIf { it != "None" }?.let { add(false, "u_warn", "#UPS", "UPS warning: $it", "تحذير من الـUPS: ${Tr.t(it)}") }
        all["u_fault"]?.let { add(true, "u_fault", "#UPS", it, Tr.t(it)) }
        for (key in listOf("btemp", "x_mos", "temp")) num(key)?.let {
            if (it > 45) add(it > 60, key, if (key == "temp") "#UPS" else "#Battery", "High temperature: $it °C", "حرارة عالية: $it °C")
        }
        num("load")?.let { if (it > 80) add(it > 100, "load", "#UPS", "High load: $it %", "الحمل عالي: $it %") }
        num("x_health")?.let { if (it < 80) add(false, "x_health", "#Battery", "Weak battery health: $it %", "صحة البطارية ضعيفة: $it %") }
        for (i in 1..32) num("x_cell$i")?.let {
            if (it < 2.8 || it > 3.55) add(it <= (num("s_uvp") ?: 2.5) || it >= (num("s_ovp") ?: 3.65), "x_cell$i", "#Cells", "Cell $i voltage: $it V", "فولتية الخلية $i: $it V")
        }
        // LiFePO4 setting advice. The app never writes to the BMS.
        num("s_cut")?.let { if (it < 0) add(false, "s_cut", "#BMS settings", "Charging is allowed below 0 °C ($it). This damages LiFePO4; set 0–5 °C in the JK app", "الشحن مسموح تحت الصفر ($it °C) وهذا يتلف خلايا LiFePO4. اضبطه 0 إلى 5 من تطبيق JK") }
        num("s_cot")?.let { if (it > 60) add(false, "s_cot", "#BMS settings", "Charge heat cutoff is high ($it °C)", "حد قطع الشحن للحرارة عالي ($it °C)") }
        val amps = num("s_chg"); val ah = num("s_capset")
        if (amps != null && ah != null && amps > ah) add(false, "s_chg", "#BMS settings", "Max charge current $amps A exceeds 1C for $ah Ah: check the cell datasheet", "أقصى تيار شحن $amps A أعلى من 1C لبطارية $ah Ah. راجع مواصفات الخلية")
        val hidden = ignored()
        return out.filter { it.group != "#BMS settings" || mark(it) !in hidden }.sortedByDescending { it.bad }
    }

    private fun draw() {
        removeAllViews()
        if (all.isEmpty()) { addView(text("—")); return }
        val found = issues()
        val color = if (found.any { it.bad }) red else if (found.isNotEmpty()) amber else green
        addView(box(if (found.isEmpty()) card else tint(color)).apply {
            addView(text(if (found.isEmpty()) s("✓ No problems found", "✓ ماكو مشاكل") else s("Needs attention: ${found.size}", "تحتاج انتباه: ${found.size}"), if (found.isEmpty()) 14f else 16f, if (found.isEmpty()) teal else color))
            for (issue in found) {
            addView(text("● " + issue.text, 14f, if (issue.bad) red else amber).apply {
                setPadding(0, dp(8), 0, 0)
                setOnClickListener { tab = issue.group; marked = issue.key; draw() }
            })
            if (issue.group == "#BMS settings") addView(text(s("Ignore", "تجاهل"), 14f, teal).apply {
                setPadding(0, dp(8), dp(24), dp(8))
                setOnClickListener {
                    android.app.AlertDialog.Builder(context)
                        .setMessage(issue.text + "\n\n" + s("Hide this warning? The BMS setting does not change.", "تخفي هذا التنبيه؟ إعداد الـBMS ما يتغير."))
                        .setNegativeButton(s("No", "لا"), null)
                        .setPositiveButton(s("Yes", "نعم")) { _, _ ->
                            prefs.edit().putStringSet("ignored", ignored() + mark(issue)).apply(); draw()
                        }.show()
                }
            })
            }
            if (ignored().isNotEmpty()) addView(text(s("Show ignored warnings", "إظهار التنبيهات المتجاهلة"), 12f, muted).apply {
                setPadding(0, dp(6), 0, 0)
                setOnClickListener { prefs.edit().remove("ignored").apply(); draw() }
            })
        }, gap())

        // Section tabs on top, then the chosen section.
        var group = ""
        val groups = linkedMapOf<String, MutableList<Pair<String, String>>>()
        val titles = mutableMapOf<String, String>()
        for ((key, name) in items) {
            if (key.startsWith("#")) { group = key; titles[key] = name } else if (key in all && group != "#Cells") groups.getOrPut(group) { mutableListOf() }.add(key to name)
        }
        if (groups.isEmpty()) return
        if (tab == "#Cells" || tab.isEmpty()) tab = "#Battery"
        val bms = listOf("#BMS settings", "#Live status", "#BMS information")
        fun home(g: String) = if (g == "#Cells") "#Battery" else if (g in bms) "#BMS settings" else g
        val tabs = groups.keys.map { home(it) }.distinct()
        tab = home(tab)
        if (tab !in tabs) tab = tabs.first()
        addView(LinearLayout(context).apply {
            background = back(card, 99); setPadding(dp(4), dp(4), dp(4), dp(4))
            for (id in tabs) {
                val count = found.count { home(it.group) == id }
                val name = if (id == "#BMS settings") "BMS" else Tr.t(titles[id] ?: "")
                addView(text(name + (if (count > 0) "  ⚠ $count" else ""), 14f, if (id == tab) Color.rgb(6, 43, 27) else Color.WHITE).apply {
                    background = back(if (id == tab) teal else card, 99).apply { if (id != tab) setStroke(0, 0) }; gravity = Gravity.CENTER; minHeight = dp(44); isFocusable = true; maxLines = 1; bold(this)
                    setOnClickListener { tab = id; marked = null; draw() }
                }, LayoutParams(0, -2, 1f))
            }
        }, 0, gap())

        fun value(key: String) = all[key]?.let { Tr.t(it) } ?: "—"
        fun rowsCard(title: String?, rows: List<Pair<String, String>>) = box(card).apply {
            setPadding(dp(16), dp(12), dp(16), dp(10))
            if (title != null) addView(bold(text(title, 15f, teal)).apply { setPadding(0, 0, 0, dp(4)) })
            for ((key, name) in rows) {
                val issue = found.firstOrNull { it.key == key }
                addView(LinearLayout(context).apply {
                    setPadding(0, dp(8), 0, dp(8))
                    if (issue != null || key == marked) background = back(tint(if (issue?.bad == true) red else amber))
                    addView(text(name, 13f, muted), LayoutParams(0, -2, 1f))
                    val heatKey = key == "temp" || key == "btemp" || key == "x_mos" || key == "x_t1" || key == "x_t2"
                    addView(bold(text(value(key), 14f, if (heatKey) heatColor(key, value(key)) else Color.WHITE)).apply { gravity = Gravity.END })
                })
            }
        }
        fun rows(g: String) = groups[g].orEmpty().map { it.first to Tr.t(it.second) }
        var rest = rows(tab)
        if (tab == "#Battery") {
            val cells = (1..32).mapNotNull { i -> num("x_cell$i")?.let { i to it } }
            val high = cells.maxOfOrNull { it.second }
            val low = cells.minOfOrNull { it.second }
            val limit = (context.getSharedPreferences("MainActivity", android.content.Context.MODE_PRIVATE).getInt("diffLimit", 100) / 1000.0)
            fun shade(v: Double) = if (v < 2.8 || v > 3.55) red else if ((high ?: 0.0) - (low ?: 0.0) < limit) Color.rgb(63, 207, 142)
                else if (v == high) Color.rgb(143, 180, 255) else if (v == low) Color.rgb(255, 184, 107) else Color.rgb(63, 207, 142)
            val amps = num("bcur")
            val flow = if (amps == null) "" else if (amps > 0.05) s(" charging", " شحن") else if (amps < -0.05) s(" discharging", " تفريغ") else ""
            addView(PackView(context, value("bsoc"), value("brem") + " / " + value("x_capacity"), value("bvolt"), value("bcur") + flow,
                cells.map { it.first to shade(it.second) }), gap())
            if (cells.isNotEmpty()) addView(box(card).apply {
                addView(LinearLayout(context).apply {
                    addView(bold(text(s("Cell voltage", "فولتية الخلايا"), 15f)), LayoutParams(0, -2, 1f))
                    addView(text(s("Difference ", "الفرق ") + value("bdiff"), 13f, teal))
                })
                // One row per cell with a bar (2.8 to 3.65 V), as in design v5.
                for ((i, v) in cells) addView(LinearLayout(context).apply {
                    layoutDirection = View.LAYOUT_DIRECTION_LTR
                    gravity = Gravity.CENTER_VERTICAL
                    setPadding(0, dp(6), 0, 0)
                    val c = shade(v)
                    val part = ((v - 2.8) / 0.85).coerceIn(0.0, 1.0).toFloat()
                    addView(text("Cell $i", 11f, Color.LTGRAY), LayoutParams(dp(52), -2))
                    addView(LinearLayout(context).apply {
                        background = back(tile, 99)
                        addView(View(context).apply { background = back(c, 99) }, LayoutParams(0, dp(6), part))
                        addView(View(context), LayoutParams(0, dp(6), 1f - part))
                    }, LayoutParams(0, -2, 1f))
                    addView(bold(text("%.3fV".format(java.util.Locale.US, v), 13f)).apply { gravity = Gravity.END }, LayoutParams(dp(64), -2))
                })
                if ((high ?: 0.0) - (low ?: 0.0) >= limit) addView(text(s("Blue: highest cell    Orange: lowest cell", "الأزرق: أعلى خلية    البرتقالي: أوطأ خلية"), 11f, Color.LTGRAY).apply { setPadding(0, dp(8), 0, 0) })
            }, gap())
            val health = listOf("x_health" to s("Health", "الصحة"), "x_cycles" to s("Cycles", "الدورات"), "x_power" to s("Power", "القدرة"))
            val heat = listOf("btemp" to s("Battery", "البطارية"), "x_t1" to s("Sensor 1", "حساس 1"), "x_t2" to s("Sensor 2", "حساس 2"), "x_mos" to "MOSFET")
            addView(LinearLayout(context).apply {
                addView(rowsCard(s("Health", "الصحة"), health), LayoutParams(0, -1, 1f).apply { marginEnd = dp(4) })
                addView(rowsCard(s("Temperature", "الحرارة"), heat), LayoutParams(0, -1, 1f).apply { marginStart = dp(4) })
            }, gap())
            val shown = setOf("bsoc", "bvolt", "bcur", "brem", "x_capacity", "bdiff") + health.map { it.first } + heat.map { it.first }
            rest = rest.filter { it.first !in shown }
        }
        fun section(title: String, list: List<Pair<String, String>>) { if (list.isNotEmpty()) addView(rowsCard(title, list), gap()) }
        when (tab) {
            "#Battery" -> section(s("More details", "تفاصيل أكثر"), rest)
            "#UPS" -> {
                // 3D scene in the same style as Home.
                addView(Scene3D(context, false, value("status"), (num("in") ?: 0.0) > 50,
                    listOf(s("Input", "الداخل") to value("in"), s("Output", "الخارج") to value("out"), s("Load", "الحمل") to value("load"))), gap())
                val device = setOf("u_model", "u_rating", "u_outrating", "u_serial", "u_fw")
                section(s("Readings", "القراءات"), rest.filter { it.first !in setOf("status", "in", "out", "load") && it.first !in device })
                section(s("Device", "الجهاز"), rest.filter { it.first in device })
            }
            else -> {
                addView(Scene3D(context, true, value("i_model"), all["x_alarms"] == "None",
                    listOf(s("Alarms", "الإنذارات") to value("x_alarms"), s("Balancing", "الموازنة") to value("x_balaction"), "MOSFET" to value("x_mos"))), gap())
                section(Tr.t("Live status"), rows("#Live status"))
                // Settings split by subject so the long list is easy to scan.
                val heatKeys = setOf("s_cot", "s_cotr", "s_dot", "s_dotr", "s_cut", "s_cutr", "s_mot", "s_motr", "s_dutp", "s_dutpr", "s_heat", "s_heaton", "s_heatoff", "s_notemp")
                val ampKeys = setOf("s_chg", "s_dis", "s_chgdelay", "s_chgrec", "s_disdelay", "s_disrec", "s_scprec", "s_scpdelay")
                val voltKeys = setOf("s_uvp", "s_uvpr", "s_ovp", "s_ovpr", "s_off", "s_soc100", "s_soc0", "s_rcv", "s_rfv", "s_sleepv")
                val balanceKeys = setOf("s_baltrig", "s_bal", "s_start", "s_swbal")
                val settings = rows("#BMS settings")
                section(s("Voltage limits", "حدود الفولتية"), settings.filter { it.first in voltKeys })
                section(s("Current protection", "حماية التيار"), settings.filter { it.first in ampKeys })
                section(s("Temperature limits", "حدود الحرارة"), settings.filter { it.first in heatKeys })
                section(s("Balancing", "الموازنة"), settings.filter { it.first in balanceKeys })
                section(s("Other settings", "إعدادات أخرى"), settings.filter { it.first !in voltKeys + ampKeys + heatKeys + balanceKeys })
                section(Tr.t("BMS information"), rows("#BMS information"))
            }
        }
    }
}

private fun heatColor(kind: String, value: String): Int {
    val t = value.substringBefore(' ').toDoubleOrNull() ?: return Color.WHITE
    val (warm, hot) = when (kind) { "x_mos" -> 60.0 to 70.0; "temp" -> 40.0 to 50.0; else -> 40.0 to 45.0 }
    val cold = if (kind == "x_mos" || kind == "temp") 0.0 else 5.0
    return if (t >= hot) Color.rgb(251, 113, 133) else if (t >= warm) Color.rgb(245, 158, 11)
        else if (t < cold) Color.rgb(56, 189, 248) else Color.rgb(92, 242, 184)
}

// The battery pack in 3D: one block per cell, coloured by how its voltage compares.
private class PackView(context: Context, private val charge: String, private val capacity: String, private val volts: String,
    private val amps: String, private val cells: List<Pair<Int, Int>>) : View(context) {
    private val paint = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG)

    override fun onMeasure(w: Int, h: Int) {
        val width = MeasureSpec.getSize(w)
        setMeasuredDimension(width, width * (if (cells.isEmpty()) 90 else 262) / 358)
    }

    override fun onDraw(canvas: android.graphics.Canvas) {
        canvas.scale(width / 358f, width / 358f)
        fun fill(color: Int) { paint.style = android.graphics.Paint.Style.FILL; paint.color = color }
        fun text(t: String, x: Float, y: Float, size: Float, color: Int, align: android.graphics.Paint.Align = android.graphics.Paint.Align.LEFT) {
            fill(color); paint.textSize = size; paint.textAlign = align; paint.isFakeBoldText = true; canvas.drawText(t, x, y, paint)
        }
        fun poly(color: Int, vararg p: Float) {
            fill(color)
            val path = android.graphics.Path(); path.moveTo(p[0], p[1])
            for (i in 2 until p.size step 2) path.lineTo(p[i], p[i + 1])
            path.close(); canvas.drawPath(path, paint)
        }
        fun mix(a: Int, b: Int, t: Float) = Color.rgb((Color.red(a) + (Color.red(b) - Color.red(a)) * t).toInt(),
            (Color.green(a) + (Color.green(b) - Color.green(a)) * t).toInt(), (Color.blue(a) + (Color.blue(b) - Color.blue(a)) * t).toInt())
        fill(Color.rgb(13, 18, 26)); canvas.drawRoundRect(0f, 0f, 358f, if (cells.isEmpty()) 90f else 262f, 20f, 20f, paint)
        paint.style = android.graphics.Paint.Style.STROKE; paint.strokeWidth = 1f; paint.color = Color.rgb(28, 37, 51); canvas.drawRoundRect(0.5f, 0.5f, 357.5f, (if (cells.isEmpty()) 90f else 262f) - 0.5f, 20f, 20f, paint)
        text(charge, 14f, 44f, 34f, Color.WHITE)
        text(capacity, 14f, 66f, 11f, Color.LTGRAY)
        text(volts, 344f, 32f, 18f, Color.WHITE, android.graphics.Paint.Align.RIGHT)
        text(amps, 344f, 52f, 11f, Color.rgb(92, 242, 184), android.graphics.Paint.Align.RIGHT)
        if (cells.isEmpty()) return
        val edge = Color.rgb(58, 76, 106)
        fun face(color: Int, vararg p: Float) {
            poly(color, *p)
            paint.style = android.graphics.Paint.Style.STROKE; paint.strokeWidth = 0.8f; paint.color = edge
            val path = android.graphics.Path(); path.moveTo(p[0], p[1])
            for (i in 2 until p.size step 2) path.lineTo(p[i], p[i + 1])
            path.close(); canvas.drawPath(path, paint)
        }
        poly(Color.rgb(12, 18, 28), 179f, 176f, 352f, 214f, 179f, 252f, 6f, 214f)
        val step = 316f / cells.size
        val w = step * 0.72f
        val depth = minOf(20f, step * 0.5f)
        val rise = depth * 0.6f
        cells.forEachIndexed { i, (number, color) ->
            val x = 14f + i * step
            val y = 118f
            face(Color.rgb(38, 51, 72), x, y, x + depth, y - rise, x + depth + w, y - rise, x + w, y)
            face(Color.rgb(14, 20, 31), x + w, y, x + w + depth, y - rise, x + w + depth, y + 100f - rise, x + w, y + 100f)
            face(Color.rgb(21, 30, 44), x, y, x + w, y, x + w, y + 100f, x, y + 100f)
            fill(Color.rgb(7, 10, 16)); canvas.drawRoundRect(x + w * 0.2f, y + 10f, x + w * 0.8f, y + 70f, 3f, 3f, paint)
            fill(color); canvas.drawRoundRect(x + w * 0.32f, y + 15f, x + w * 0.68f, y + 65f, 2f, 2f, paint)
            paint.style = android.graphics.Paint.Style.STROKE; paint.strokeWidth = 1.5f; paint.color = color
            canvas.drawOval(x + depth / 2 + w / 2 - 4f, y - rise / 2 - 2.5f, x + depth / 2 + w / 2 + 4f, y - rise / 2 + 2.5f, paint)
            if (cells.size <= 16) text("$number", x + w / 2, y + 89f, minOf(13f, w * 0.7f), Color.rgb(140, 154, 176), android.graphics.Paint.Align.CENTER)
        }
        // Dashed links, as the energy lines on Home.
        paint.style = android.graphics.Paint.Style.STROKE; paint.strokeWidth = 2f; paint.color = Color.rgb(92, 242, 184)
        paint.pathEffect = android.graphics.DashPathEffect(floatArrayOf(4f, 6f), 0f)
        for (i in 0 until cells.size - 1) {
            val x = 14f + i * step + depth / 2 + w / 2
            canvas.drawLine(x + 5f, 118f - rise / 2, x + step - 5f, 118f - rise / 2, paint)
        }
        paint.pathEffect = null
    }
}

// Isometric blocks: the UPS tower with its readings, or the BMS board.
private class Scene3D(context: Context, private val board: Boolean, private val title: String, private val ok: Boolean,
    private val tiles: List<Pair<String, String>>) : View(context) {
    private val paint = android.graphics.Paint(android.graphics.Paint.ANTI_ALIAS_FLAG)

    override fun onMeasure(w: Int, h: Int) {
        val width = MeasureSpec.getSize(w)
        setMeasuredDimension(width, width * (if (board) 286 else 206) / 358)
    }

    override fun onDraw(canvas: android.graphics.Canvas) {
        canvas.scale(width / 358f, width / 358f)
        val mint = Color.rgb(92, 242, 184); val grey = Color.rgb(154, 166, 188)
        fun fill(color: Int) { paint.style = android.graphics.Paint.Style.FILL; paint.color = color }
        fun card(x: Float, y: Float, w: Float, h: Float, color: Int) { fill(color); canvas.drawRoundRect(x, y, x + w, y + h, 18f, 18f, paint) }
        fun text(t: String, x: Float, y: Float, size: Float, color: Int = Color.WHITE) {
            fill(color); paint.textSize = size; paint.textAlign = android.graphics.Paint.Align.CENTER; paint.isFakeBoldText = true; canvas.drawText(t, x, y, paint)
        }
        fun poly(color: Int, vararg p: Float) {
            fill(color)
            val path = android.graphics.Path(); path.moveTo(p[0], p[1])
            for (i in 2 until p.size step 2) path.lineTo(p[i], p[i + 1])
            path.close(); canvas.drawPath(path, paint)
        }
        fun cube(x: Float, y: Float, a: Float, h: Float, top: Int, l: Int, r: Int) {
            val q = a / 2
            poly(l, x - a, y, x, y + q, x, y + q + h, x - a, y + h)
            poly(r, x, y + q, x + a, y, x + a, y + h, x, y + q + h)
            poly(top, x, y - q, x + a, y, x, y + q, x - a, y)
        }
        val top = Color.rgb(38, 51, 72); val left = Color.rgb(21, 30, 44); val right = Color.rgb(14, 20, 31)
        card(0f, 0f, 358f, if (board) 286f else 206f, Color.rgb(28, 37, 51))
        card(1f, 1f, 356f, if (board) 284f else 204f, Color.rgb(13, 18, 26))
        if (!board) {
            // One UPS tower beside its readings, so it does not repeat the Home scene.
            poly(Color.rgb(12, 18, 28), 92f, 138f, 164f, 170f, 92f, 202f, 20f, 170f)
            cube(92f, 52f, 46f, 100f, top, left, right)
            val glow = if (ok) mint else Color.rgb(245, 158, 11)
            poly(Color.rgb(7, 10, 16), 54f, 66f, 84f, 81f, 84f, 142f, 54f, 127f)
            poly(glow, 59f, 76f, 79f, 86f, 79f, 98f, 59f, 88f)
            poly(Color.rgb(16, 41, 35), 61f, 79f, 77f, 87f, 77f, 95f, 61f, 87f)
            paint.style = android.graphics.Paint.Style.STROKE; paint.strokeWidth = 2.5f; paint.color = glow
            canvas.drawCircle(69f, 115f, 6f, paint)
            for (i in 0..3) poly(Color.rgb(48, 63, 90), 102f, 128f + i * 9f, 128f, 115f + i * 9f, 128f, 118f + i * 9f, 102f, 131f + i * 9f)
            val rtl = Tr.arabic
            fun side(t: String, atStart: Boolean, y: Float, size: Float, color: Int) {
                fill(color); paint.textSize = size
                val onLeft = atStart != rtl
                paint.textAlign = if (onLeft) android.graphics.Paint.Align.LEFT else android.graphics.Paint.Align.RIGHT
                canvas.drawText(t, if (onLeft) 178f else 342f, y, paint)
            }
            side(title, true, 40f, 22f, Color.WHITE)
            tiles.forEachIndexed { i, (name, value) ->
                val y = 78f + i * 36f
                side(name, true, y, 13f, grey); side(value, false, y, 16f, Color.WHITE)
            }
            card(178f, 166f, 164f, 8f, Color.rgb(42, 52, 74))
            val load = tiles.lastOrNull()?.second?.substringBefore(' ')?.toFloatOrNull()?.coerceIn(0f, 100f) ?: 0f
            if (load > 0f) {
                val w = maxOf(8f, 1.64f * load)
                card(if (rtl) 342f - w else 178f, 166f, w, 8f, mint)
            }
            return
        }
        fill(mint); paint.textSize = 15f; paint.typeface = android.graphics.Typeface.DEFAULT_BOLD
        paint.textAlign = if (Tr.arabic) android.graphics.Paint.Align.RIGHT else android.graphics.Paint.Align.LEFT
        canvas.drawText(title, if (Tr.arabic) 342f else 16f, 30f, paint)
        paint.typeface = android.graphics.Typeface.DEFAULT
        poly(Color.rgb(12, 18, 28), 179f, 66f, 339f, 140f, 179f, 214f, 19f, 140f)
        cube(179f, 122f, 112f, 14f, top, left, right)
        cube(179f, 104f, 42f, 20f, Color.rgb(51, 69, 97), left, right)
        text("BMS", 179f, 109f, 13f, if (ok) mint else Color.rgb(240, 90, 90))
        for (i in 0..3) {
            cube(104f + i * 17f, 124f + i * 8.5f, 7f, 8f, mint, Color.rgb(49, 160, 120), Color.rgb(35, 115, 88))
            cube(203f + i * 17f, 149.5f - i * 8.5f, 7f, 8f, Color.rgb(56, 189, 248), Color.rgb(38, 128, 170), Color.rgb(28, 95, 128))
        }
        tiles.forEachIndexed { i, (name, value) ->
            val x = 12f + (if (Tr.arabic) 2 - i else i) * 113f
            card(x, 222f, 108f, 52f, Color.rgb(9, 13, 20))
            text(value, x + 54f, 245f, if (value.length > 12) 10f else 15f, if (name == "MOSFET") heatColor("x_mos", value) else Color.WHITE)
            text(name, x + 54f, 263f, 11f, grey)
        }
    }
}
