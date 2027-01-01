package app.lithiumups

import android.app.AlertDialog
import android.app.Dialog
import android.content.Context
import android.content.Intent
import android.graphics.Color
import android.graphics.drawable.GradientDrawable
import android.text.Editable
import android.text.TextWatcher
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.ArrayAdapter
import android.widget.EditText
import android.widget.HorizontalScrollView
import android.widget.LinearLayout
import android.widget.ListView
import android.widget.TextView
import java.io.File
import java.text.SimpleDateFormat
import java.util.Date
import java.util.Locale

// Events kept on this phone only: one line each (time, kind, text, readings), newest last.
object EventLog {
    class Entry(val time: String, val kind: String, val text: String, val detail: String)

    private const val KEEP = 2000
    private fun file(c: Context) = File(c.filesDir, "events.log")
    private fun clean(t: String) = t.replace('\t', ' ').replace('\n', ' ')

    @Synchronized fun add(c: Context, kind: String, text: String, detail: String = "") {
        try {
            val f = file(c)
            val time = SimpleDateFormat("yyyy-MM-dd HH:mm:ss", Locale.US).format(Date())
            f.appendText(listOf(time, kind, clean(text), clean(detail)).joinToString("\t") + "\n")
            if (f.length() > 300_000) f.writeText(f.readLines().takeLast(KEEP).joinToString("\n", postfix = "\n"))
        } catch (e: java.io.IOException) {} // a full phone must not stop monitoring
    }

    @Synchronized fun read(c: Context): List<Entry> = try {
        file(c).readLines().mapNotNull { line ->
            val p = line.split('\t')
            if (p.size < 4) null else Entry(p[0], p[1], p[2], p[3])
        }.reversed()
    } catch (e: java.io.IOException) { emptyList() }

    @Synchronized fun clear(c: Context) { file(c).delete() }
}

// Full-screen log with a search box and one button per kind.
object LogScreen {
    private val kinds = listOf("All" to "الكل", "Power" to "الكهرباء", "Battery" to "البطارية",
        "UPS" to "UPS", "Connection" to "الاتصال", "Settings" to "الإعدادات")
    private val arabic = mapOf(
        "Bypass on" to "صار على الـBypass", "Bypass off" to "طلع من الـBypass",
        "Bluetooth battery connected" to "البطارية اتصلت بالبلوتوث", "Bluetooth battery disconnected" to "انقطع بلوتوث البطارية",
        "PC connected" to "اتصل بالكمبيوتر", "PC not reachable" to "الكمبيوتر ما يرد",
        "Charge switch" to "مفتاح الشحن", "Discharge switch" to "مفتاح التفريغ", "BMS alarm" to "إنذار الـBMS",
        "BMS setting changed" to "تغير إعداد بالـBMS", "UPS setting" to "إعداد UPS", "Signed in" to "سجل الدخول", "Signed out" to "سجل الخروج",
        "Ended" to "انتهى", "On" to "يعمل", "Off" to "مطفي", "None" to "ماكو")

    // "Ended: High load" is translated part by part.
    private fun t(text: String) = if (!Tr.arabic) text
        else text.split(": ").joinToString(": ") { arabic[it] ?: Tr.t(it) }

    fun open(c: Context) {
        fun dp(v: Int) = (v * c.resources.displayMetrics.density).toInt()
        fun s(en: String, ar: String) = if (Tr.arabic) ar else en
        val mint = Color.rgb(92, 242, 184); val panel = Color.rgb(13, 18, 26); val muted = Color.rgb(152, 163, 184)
        fun round(color: Int) = GradientDrawable().apply { setColor(color); cornerRadius = dp(99).toFloat(); setStroke(dp(1), Color.rgb(28, 37, 51)) }

        val dialog = Dialog(c, android.R.style.Theme_DeviceDefault_NoActionBar)
        var entries = EventLog.read(c)
        var kind = "All"
        var shown = listOf<EventLog.Entry>()
        val search = EditText(c).apply {
            hint = s("Search (word or date)", "بحث (كلمة أو تاريخ)"); setSingleLine(); setTextColor(Color.WHITE); setHintTextColor(Color.GRAY)
        }
        val count = TextView(c).apply { setTextColor(muted); textSize = 12f; setPadding(0, dp(6), 0, dp(6)) }
        val adapter = object : ArrayAdapter<CharSequence>(c, android.R.layout.simple_list_item_1, mutableListOf<CharSequence>()) {
            override fun getView(position: Int, convertView: View?, parent: ViewGroup): View =
                (super.getView(position, convertView, parent) as TextView).apply { setTextColor(Color.WHITE); textSize = 15f }
        }
        fun line(e: EventLog.Entry): CharSequence {
            val head = t(e.text)
            val all = head + "\n" + e.time + (if (e.detail.isEmpty()) "" else "  •  \u2068" + e.detail + "\u2069")
            return android.text.SpannableString(all).apply {
                setSpan(android.text.style.RelativeSizeSpan(0.8f), head.length, all.length, 33)
                setSpan(android.text.style.ForegroundColorSpan(muted), head.length, all.length, 33)
            }
        }
        fun refresh() {
            val words = search.text.toString().trim().lowercase().split(' ').filter { it.isNotEmpty() }
            shown = entries.filter { e ->
                (kind == "All" || e.kind == kind) && words.all { (t(e.text) + " " + e.text + " " + e.time + " " + e.detail).lowercase().contains(it) }
            }
            adapter.clear(); adapter.addAll(shown.map { line(it) })
            count.text = if (shown.isEmpty()) s("Nothing to show", "ماكو شي") else s("Events: ", "الأحداث: ") + shown.size
        }
        val chips = LinearLayout(c)
        fun paint() {
            for (i in 0 until chips.childCount) (chips.getChildAt(i) as TextView).apply {
                val on = kinds[i].first == kind
                background = round(if (on) mint else panel)
                setTextColor(if (on) Color.rgb(6, 43, 27) else Color.WHITE)
            }
        }
        fun chip(text: String, action: () -> Unit) = TextView(c).apply {
            this.text = text; gravity = Gravity.CENTER; textSize = 14f; minHeight = dp(40); minWidth = dp(72)
            setPadding(dp(14), 0, dp(14), 0); isFocusable = true; setOnClickListener { action() }
        }
        for ((id, ar) in kinds) chips.addView(chip(s(id, ar)) { kind = id; paint(); refresh() },
            LinearLayout.LayoutParams(-2, -2).apply { marginEnd = dp(6) })
        val actions = LinearLayout(c)
        fun action(text: String, run: () -> Unit) = actions.addView(chip(text, run).apply { background = round(panel); setTextColor(mint) },
            LinearLayout.LayoutParams(0, -2, 1f).apply { setMargins(dp(3), dp(8), dp(3), 0) })
        action(s("Share", "مشاركة")) {
            val text = shown.take(500).joinToString("\n") { it.time + "  " + t(it.text) + "  " + it.detail }
            if (text.isNotEmpty()) c.startActivity(Intent.createChooser(Intent(Intent.ACTION_SEND).setType("text/plain").putExtra(Intent.EXTRA_TEXT, text), null))
        }
        action(s("Clear", "مسح")) {
            AlertDialog.Builder(c).setMessage(s("Delete the whole log?", "تمسح السجل كله؟"))
                .setNegativeButton(s("No", "لا"), null)
                .setPositiveButton(s("Yes", "نعم")) { _, _ -> EventLog.clear(c); entries = emptyList(); refresh() }.show()
        }
        action(s("Close", "إغلاق")) { dialog.dismiss() }

        search.addTextChangedListener(object : TextWatcher {
            override fun afterTextChanged(e: Editable?) { refresh() }
            override fun beforeTextChanged(t: CharSequence?, a: Int, b: Int, d: Int) {}
            override fun onTextChanged(t: CharSequence?, a: Int, b: Int, d: Int) {}
        })
        val root = LinearLayout(c).apply {
            orientation = LinearLayout.VERTICAL; fitsSystemWindows = true; setBackgroundColor(Color.rgb(7, 9, 13))
            layoutDirection = if (Tr.arabic) View.LAYOUT_DIRECTION_RTL else View.LAYOUT_DIRECTION_LTR
            setPadding(dp(16), dp(8), dp(16), dp(8))
        }
        root.addView(search, LinearLayout.LayoutParams(-1, -2))
        root.addView(HorizontalScrollView(c).apply { isHorizontalScrollBarEnabled = false; addView(chips) }, LinearLayout.LayoutParams(-1, -2))
        root.addView(count)
        root.addView(ListView(c).apply { this.adapter = adapter }, LinearLayout.LayoutParams(-1, 0, 1f))
        root.addView(actions)
        paint(); refresh()
        dialog.setContentView(root)
        dialog.show()
        dialog.window?.setLayout(-1, -1)
    }
}
