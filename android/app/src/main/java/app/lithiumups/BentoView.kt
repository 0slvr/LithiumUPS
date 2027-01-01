package app.lithiumups

import android.content.Context
import android.graphics.*
import android.view.MotionEvent
import android.view.View

// 3D energy flow, charging card and four tiles. Missing readings show a dash.
class BentoView(context: Context) : View(context) {
    private var all: Map<String, String> = mapOf()
    private var mains = false
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    var onTap: (String) -> Unit = {}
    private var pressedArea: RectF? = null

    private fun area(x: Float, y: Float): RectF {
        val column = (x / 119.4f).toInt().coerceIn(0, 2)
        val top = if (y < 497f) 408f else 500f
        val left = if (x < 179f) 0f else 184f
        return when {
            y < 162f -> RectF(column * 119.4f, 0f, (column + 1) * 119.4f, 158f)
            y < 265f -> RectF(0f, 162f, 358f, 262f)
            y < 405f -> RectF(0f, 266f, 358f, 398f)
            else -> RectF(left, top, left + 174f, top + 86f)
        }
    }

    // Same 358 x 674 grid as onDraw.
    override fun onTouchEvent(e: MotionEvent): Boolean {
        when (e.actionMasked) {
            MotionEvent.ACTION_DOWN -> { pressedArea = area(e.x * 358f / width, e.y * 358f / width); invalidate() }
            MotionEvent.ACTION_UP, MotionEvent.ACTION_CANCEL -> { pressedArea = null; invalidate() }
        }
        if (e.action == MotionEvent.ACTION_UP) {
            val x = e.x * 358f / width
            val y = e.y * 358f / width
            val left = x < 179f
            onTap(when {
                y < 162f -> if (x < 119f) "mains" else if (x < 239f) "ups" else "load"
                y < 265f -> "remaining"
                y < 405f -> "battery"
                y < 497f -> if (left != Tr.arabic) "temp" else "cells"
                else -> if (left != Tr.arabic) "battery" else "mains"
            })
            performClick()
        }
        return true
    }

    fun show(values: Map<String, String>, onMains: Boolean) { all = values.toMap(); mains = onMains; invalidate() }

    override fun onMeasure(w: Int, h: Int) {
        val width = MeasureSpec.getSize(w)
        setMeasuredDimension(width, width * 590 / 358)
    }

    private fun s(en: String, ar: String) = if (Tr.arabic) ar else en
    private fun v(key: String) = all[key]?.takeIf { it.isNotEmpty() } ?: "—"

    override fun onDraw(canvas: Canvas) {
        canvas.scale(width / 358f, width / 358f)
        val panel = Color.rgb(20, 27, 43); val dark = Color.rgb(15, 21, 36)
        val mint = Color.rgb(125, 255, 195); val grey = Color.rgb(154, 166, 188)
        fun poly(color: Int, vararg p: Float) {
            paint.style = Paint.Style.FILL; paint.color = color
            val path = Path(); path.moveTo(p[0], p[1])
            for (i in 2 until p.size step 2) path.lineTo(p[i], p[i + 1])
            path.close(); canvas.drawPath(path, paint)
        }
        fun cube(x: Float, y: Float, a: Float, h: Float, top: Int, l: Int, r: Int) {
            val q = a / 2
            poly(l, x - a, y, x, y + q, x, y + q + h, x - a, y + h)
            poly(r, x, y + q, x + a, y, x + a, y + h, x, y + q + h)
            poly(top, x, y - q, x + a, y, x, y + q, x - a, y)
        }
        fun card(x: Float, y: Float, w: Float, h: Float, color: Int) {
            paint.style = Paint.Style.FILL; paint.color = color
            canvas.drawRoundRect(x, y, x + w, y + h, 18f, 18f, paint)
        }
        fun text(t: String, x: Float, y: Float, size: Float, color: Int = Color.WHITE) {
            paint.style = Paint.Style.FILL; paint.color = color; paint.textSize = size; paint.textAlign = Paint.Align.CENTER
            canvas.drawText(t, x, y, paint)
        }

        // Scene: mains, UPS, load and battery as isometric blocks, slightly smaller to fit one screen.
        canvas.save(); canvas.translate(179f * 0.15f, -16f); canvas.scale(0.85f, 0.85f)
        poly(panel, 179f, 140f, 354f, 228f, 179f, 316f, 4f, 228f)
        paint.style = Paint.Style.STROKE; paint.strokeWidth = 4f; paint.strokeCap = Paint.Cap.ROUND
        paint.color = if (mains) mint else Color.rgb(58, 72, 106)
        paint.pathEffect = DashPathEffect(floatArrayOf(2f, 10f), if (mains) 12f - (System.currentTimeMillis() / 80 % 12) else 0f)
        canvas.drawLine(62f, 196f, 131f, 162f, paint); canvas.drawLine(227f, 162f, 296f, 196f, paint)
        canvas.drawLine(179f, 214f, 179f, 250f, paint)
        paint.pathEffect = null
        if (mains) postInvalidateDelayed(100)
        val top = Color.rgb(74, 90, 124); val l = Color.rgb(51, 65, 95); val r = Color.rgb(37, 48, 74)
        cube(62f, 115f, 34f, 50f, top, l, r)
        cube(179f, 110f, 48f, 80f, top, l, r)
        cube(296f, 115f, 34f, 50f, top, l, r)
        poly(mint, 142f, 142f, 170f, 156f, 170f, 178f, 142f, 164f)
        cube(179f, 255f, 44f, 34f, Color.rgb(165, 255, 214), Color.rgb(63, 207, 142), Color.rgb(41, 165, 110))
        text(s("Mains", "الوطنية"), 62f, 68f, 12f, grey); text(v("in"), 62f, 86f, 16f)
        text("UPS  " + v("temp"), 179f, 40f, 12f, grey); text(s("Output ", "الإخراج ") + v("out"), 179f, 62f, 15f)
        text(s("Load", "الحمل"), 296f, 68f, 12f, grey); text(v("load"), 296f, 86f, 16f)
        text(v("soc"), 68f, 274f, 30f); text(s("Battery", "البطارية"), 68f, 292f, 12f, grey)
        text(v("brem"), 292f, 272f, 19f); text(s("Remaining", "المتبقي"), 292f, 292f, 12f, grey)

        canvas.restore()

        // Charging card.
        canvas.save(); canvas.translate(0f, -64f)
        card(0f, 330f, 358f, 132f, panel)
        text(v("eta"), 179f, 356f, 18f)
        text(v("state"), 179f, 374f, 11f, mint)
        card(14f, 382f, 330f, 8f, Color.rgb(42, 52, 74))
        val percent = v("soc").filter { it.isDigit() }.toIntOrNull()?.coerceIn(0, 100) ?: 0
        if (percent > 0) card(14f, 382f, 3.3f * percent, 8f, mint)
        listOf(s("Voltage", "الفولتية") to v("volt"), s("Current", "التيار") to v("amp"), s("Power", "القدرة") to v("watt"))
            .forEachIndexed { i, item ->
                val column = if (Tr.arabic) 2 - i else i
                val x = 14f + column * 112.7f
                card(x, 400f, 104.6f, 50f, dark)
                text(item.second, x + 52.3f, 422f, 16f); text(item.first, x + 52.3f, 440f, 11f, grey)
            }

        // Four equal tiles.
        fun tile(i: Int, color: Int, name: String, value: String, note: String) {
            val x = if ((i % 2 == 0) != Tr.arabic) 0f else 184f
            val y = 472f + (i / 2) * 92f
            card(x, y, 174f, 86f, panel)
            card(x + 12f, y + 12f, 10f, 24f, color)
            text(name, x + 96f, y + 26f, 13f, grey)
            text(value, x + 87f, y + 56f, 22f)
            text(note, x + 87f, y + 76f, 11f, color)
        }
        val cells = (1..32).count { all["x_cell$it"] != null }
        val diff = all["bdiff"]?.substringBefore(' ')?.toDoubleOrNull()
        tile(0, Color.rgb(255, 184, 107), s("Temperature", "الحرارة"), v("btemp"), "")
        tile(1, mint, if (cells > 0) "$cells " + s("cells", "خلايا") else s("Cells", "الخلايا"), v("bdiff"),
            if (diff == null) "" else if (diff <= 0.03) s("Balanced", "متوازنة") else s("Check balance", "افحص التوازن"))
        tile(2, Color.rgb(255, 143, 177), s("Health", "صحة البطارية"), v("x_health"),
            all["x_cycles"]?.let { "$it " + s("cycles", "دورة") } ?: "")
        tile(3, Color.rgb(143, 180, 255), s("Mains input", "فولتية الوطنية"), v("in"), v("mainsNote"))
        canvas.restore()
        pressedArea?.let { paint.style = Paint.Style.FILL; paint.color = Color.argb(40, 255, 255, 255); canvas.drawRoundRect(it, 18f, 18f, paint) }
    }
}
