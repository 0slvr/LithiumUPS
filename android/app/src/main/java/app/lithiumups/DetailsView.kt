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
    private val card = Color.rgb(20, 27, 43)
    private var items: List<Pair<String, String>> = listOf()
    private var all: Map<String, String> = mapOf()
    private val teal = Color.rgb(125, 255, 195)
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
    private fun back(color: Int) = GradientDrawable().apply { setColor(color); cornerRadius = dp(18).toFloat() }
    private fun tint(c: Int) = Color.argb(48, Color.red(c), Color.green(c), Color.blue(c))
    private fun text(value: String, size: Float = 14f, color: Int = Color.WHITE) = TextView(context).apply {
        text = value; textSize = size; setTextColor(color); gravity = Gravity.START
    }
    private fun box(color: Int) = LinearLayout(context).apply {
        orientation = VERTICAL; background = back(color); setPadding(dp(12), dp(10), dp(12), dp(10))
    }
    private fun gap() = LayoutParams(-1, -2).apply { topMargin = dp(8) }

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
        num("bdiff")?.let { if (it > 0.03) add(it > 0.1, "bdiff", "#Battery", "Cells are unbalanced: $it V", "الخلايا غير متوازنة: $it V") }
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
        addView(box(tint(color)).apply {
            addView(text(if (found.isEmpty()) s("✓ No problems found", "✓ ماكو مشاكل") else s("Needs attention: ${found.size}", "تحتاج انتباه: ${found.size}"), 18f, color))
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
            if (ignored().isNotEmpty()) addView(text(s("Show ignored warnings", "إظهار التنبيهات المتجاهلة"), 13f, Color.LTGRAY).apply {
                setPadding(0, dp(10), 0, dp(4))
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
        if (tab !in groups) tab = groups.keys.first()
        addView(LinearLayout(context).apply {
            background = back(card); setPadding(dp(4), dp(4), dp(4), dp(4))
            for (id in groups.keys) {
                val count = found.count { it.group == id || (id == "#Battery" && it.group == "#Cells") }
                val name = if (id == "#BMS settings") "BMS" else Tr.t(titles[id] ?: "")
                addView(text(name + (if (count > 0) "  ⚠ $count" else ""), 14f, if (id == tab) Color.rgb(6, 43, 27) else Color.WHITE).apply {
                    background = back(if (id == tab) teal else card); gravity = Gravity.CENTER; minHeight = dp(44); isFocusable = true
                    setOnClickListener { tab = id; marked = null; draw() }
                }, LayoutParams(0, -2, 1f))
            }
        }, 0, gap())

        fun value(key: String) = all[key]?.let { Tr.t(it) } ?: "—"
        fun rowsCard(title: String?, rows: List<Pair<String, String>>) = box(card).apply {
            if (title != null) addView(text(title, 14f, teal))
            for ((key, name) in rows) {
                val issue = found.firstOrNull { it.key == key }
                addView(LinearLayout(context).apply {
                    setPadding(0, dp(8), 0, dp(8))
                    if (issue != null || key == marked) background = back(tint(if (issue?.bad == true) red else amber))
                    addView(text(name, 12f, Color.LTGRAY), LayoutParams(0, -2, 1f))
                    addView(text(value(key), 13f).apply { gravity = Gravity.END })
                })
            }
        }
        var rest: List<Pair<String, String>> = groups[tab]!!.map { it.first to Tr.t(it.second) }
        if (tab == "#Battery") {
            val cells = (1..32).mapNotNull { i -> num("x_cell$i")?.let { i to it } }
            val high = cells.maxOfOrNull { it.second }
            val low = cells.minOfOrNull { it.second }
            fun shade(v: Double) = if (v < 2.8 || v > 3.55) red else if (high == low) Color.rgb(63, 207, 142)
                else if (v == high) Color.rgb(143, 180, 255) else if (v == low) Color.rgb(255, 184, 107) else Color.rgb(63, 207, 142)
            val amps = num("bcur")
            val flow = if (amps == null) "" else if (amps > 0.05) s(" charging", " شحن") else if (amps < -0.05) s(" discharging", " تفريغ") else ""
            addView(PackView(context, value("bsoc"), value("brem") + " / " + value("x_capacity"), value("bvolt"), value("bcur") + flow,
                cells.map { it.first to shade(it.second) }), gap())
            if (cells.isNotEmpty()) addView(box(card).apply {
                addView(text(s("Cell voltage", "فولتية الخلايا") + "   ·   " + s("difference ", "الفرق ") + value("bdiff"), 13f, teal))
                for (four in cells.chunked(4)) addView(LinearLayout(context).apply {
                    for ((i, v) in four) {
                        val c = shade(v)
                        addView(box(Color.rgb(15, 21, 36)).apply {
                            setPadding(dp(2), dp(4), dp(2), dp(4))
                            addView(text("$i", 10f, Color.LTGRAY).apply { gravity = Gravity.CENTER })
                            addView(text("%.3f".format(java.util.Locale.US, v), 15f, if (c == Color.rgb(63, 207, 142)) Color.WHITE else c).apply { gravity = Gravity.CENTER })
                        }, LayoutParams(0, -2, 1f).apply { setMargins(dp(2), dp(4), dp(2), 0) })
                    }
                    repeat(4 - four.size) { addView(View(context), LayoutParams(0, 0, 1f)) }
                })
                if (high != low) addView(text(s("Blue: highest cell    Orange: lowest cell", "الأزرق: أعلى خلية    البرتقالي: أوطأ خلية"), 11f, Color.LTGRAY).apply { setPadding(0, dp(8), 0, 0) })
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
        if (rest.isNotEmpty()) addView(rowsCard(null, rest), gap())
    }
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
            fill(color); paint.textSize = size; paint.textAlign = align; canvas.drawText(t, x, y, paint)
        }
        fun poly(color: Int, vararg p: Float) {
            fill(color)
            val path = android.graphics.Path(); path.moveTo(p[0], p[1])
            for (i in 2 until p.size step 2) path.lineTo(p[i], p[i + 1])
            path.close(); canvas.drawPath(path, paint)
        }
        fun mix(a: Int, b: Int, t: Float) = Color.rgb((Color.red(a) + (Color.red(b) - Color.red(a)) * t).toInt(),
            (Color.green(a) + (Color.green(b) - Color.green(a)) * t).toInt(), (Color.blue(a) + (Color.blue(b) - Color.blue(a)) * t).toInt())
        fill(Color.rgb(20, 27, 43)); canvas.drawRoundRect(0f, 0f, 358f, if (cells.isEmpty()) 90f else 262f, 18f, 18f, paint)
        text(charge, 14f, 44f, 34f, Color.WHITE)
        text(capacity, 14f, 66f, 11f, Color.LTGRAY)
        text(volts, 344f, 32f, 18f, Color.WHITE, android.graphics.Paint.Align.RIGHT)
        text(amps, 344f, 52f, 11f, Color.rgb(125, 255, 195), android.graphics.Paint.Align.RIGHT)
        if (cells.isEmpty()) return
        fill(Color.rgb(12, 17, 30)); canvas.drawOval(6f, 218f, 354f, 250f, paint)
        val step = 316f / cells.size
        val w = step * 0.82f
        val depth = minOf(24f, step * 0.7f)
        val rise = depth * 0.72f
        cells.forEachIndexed { i, (number, color) ->
            val x = 9f + i * step
            val y = 126f
            poly(mix(color, Color.WHITE, 0.5f), x, y, x + depth, y - rise, x + depth + w, y - rise, x + w, y)
            poly(mix(color, Color.BLACK, 0.3f), x + w, y, x + w + depth, y - rise, x + w + depth, y + 106f - rise, x + w, y + 106f)
            fill(color); canvas.drawRoundRect(x, y, x + w, y + 106f, 3f, 3f, paint)
            fill(Color.rgb(232, 237, 247)); canvas.drawOval(x + depth / 2 + w / 2 - 5f, y - rise / 2 - 3f, x + depth / 2 + w / 2 + 5f, y - rise / 2 + 3f, paint)
            if (cells.size <= 16) text("$number", x + w / 2, y + 60f, minOf(16f, w * 0.7f), Color.rgb(6, 33, 15), android.graphics.Paint.Align.CENTER)
        }
        // Copper bridges between neighbours, as a picture of a series pack.
        paint.style = android.graphics.Paint.Style.STROKE; paint.strokeWidth = 4f; paint.color = Color.rgb(224, 145, 90)
        for (i in 0 until cells.size - 1) {
            val x = 9f + i * step + depth / 2 + w / 2
            val y = 126f - rise / 2
            canvas.drawLine(x, y, x + step, y, paint)
        }
    }
}
