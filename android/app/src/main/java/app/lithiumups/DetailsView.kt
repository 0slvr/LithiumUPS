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
    private val card = Color.rgb(17, 19, 28)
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
    private fun back(color: Int) = GradientDrawable().apply { setColor(color); cornerRadius = dp(12).toFloat() }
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

        val tiles = listOf("bsoc" to s("Charge", "الشحن"), "bvolt" to s("Voltage", "الفولتية"), "bcur" to s("Current", "التيار"),
            "btemp" to s("Battery temp", "حرارة البطارية"), "bdiff" to s("Cell difference", "فرق الخلايا"), "load" to s("Load", "الحمل")).filter { it.first in all }
        for (three in tiles.chunked(3)) addView(LinearLayout(context).apply {
            for ((key, name) in three) addView(box(card).apply {
                val c = found.firstOrNull { it.key == key }
                addView(text(all[key]!!, 17f, if (c == null) Color.WHITE else if (c.bad) red else amber))
                addView(text(name, 12f, Color.LTGRAY))
            }, LayoutParams(0, -1, 1f).apply { setMargins(dp(3), 0, dp(3), 0) })
        }, gap())

        val cells = (1..32).mapNotNull { i -> num("x_cell$i")?.let { i to it } }
        if (cells.isNotEmpty()) addView(box(card).apply {
            addView(text(s("Cells (tap for details)", "الخلايا (اضغط للتفاصيل)"), 15f))
            for (four in cells.chunked(4)) addView(LinearLayout(context).apply {
                for ((i, v) in four) {
                    val issue = found.firstOrNull { it.key == "x_cell$i" }
                    val c = if (issue == null) green else if (issue.bad) red else amber
                    addView(box(tint(c)).apply {
                        setPadding(dp(4), dp(6), dp(4), dp(6))
                        addView(text("$i", 11f, Color.LTGRAY).apply { gravity = Gravity.CENTER })
                        addView(text("%.3f".format(java.util.Locale.US, v), 14f, c).apply { gravity = Gravity.CENTER })
                        setOnClickListener { cell = "x_cell$i"; draw() }
                    }, LayoutParams(0, -2, 1f).apply { setMargins(dp(2), dp(4), dp(2), 0) })
                }
                repeat(4 - four.size) { addView(View(context), LayoutParams(0, 0, 1f)) }
            })
            cell?.let { key -> all[key]?.let { addView(text(s("Cell ", "خلية ") + key.removePrefix("x_cell") + ":  " + it, 14f).apply { setPadding(0, dp(8), 0, 0) }) } }
        }, gap())

        var group = ""
        val groups = linkedMapOf<String, MutableList<Pair<String, String>>>()
        val titles = mutableMapOf<String, String>()
        for ((key, name) in items) {
            if (key.startsWith("#")) { group = key; titles[key] = name } else if (key in all && group != "#Cells") groups.getOrPut(group) { mutableListOf() }.add(key to name)
        }
        if (groups.isEmpty()) return
        if (tab !in groups) tab = groups.keys.first()
        // One row of section chips; only the chosen section is listed below it.
        addView(HorizontalScrollView(context).apply {
            isHorizontalScrollBarEnabled = false
            addView(LinearLayout(context).apply {
                for (id in groups.keys) {
                    val count = found.count { it.group == id }
                    addView(text(Tr.t(titles[id] ?: "") + (if (count > 0) "  ⚠ $count" else ""), 14f, if (id == tab) Color.BLACK else Color.WHITE).apply {
                        background = back(if (id == tab) teal else card); setPadding(dp(14), dp(12), dp(14), dp(12))
                        isFocusable = true
                        setOnClickListener { tab = id; marked = null; draw() }
                    }, LayoutParams(-2, -2).apply { marginEnd = dp(8) })
                }
            })
        }, gap())
        addView(box(card).apply {
            for ((key, name) in groups[tab]!!) {
                val issue = found.firstOrNull { it.key == key }
                addView(LinearLayout(context).apply {
                    setPadding(dp(4), dp(10), dp(4), dp(10))
                    if (issue != null || key == marked) background = back(tint(if (issue?.bad == true) red else amber))
                    addView(text(Tr.t(name), 13f, Color.LTGRAY), LayoutParams(0, -2, 1f))
                    addView(text("\u2068" + Tr.t(all[key]!!) + "\u2069", 14f).apply { gravity = Gravity.END }, LayoutParams(0, -2, 1f))
                })
                addView(View(context).apply { setBackgroundColor(Color.rgb(55, 57, 66)) }, LayoutParams(-1, 1))
            }
        }, gap())
    }
}
