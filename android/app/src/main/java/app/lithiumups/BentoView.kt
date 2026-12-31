package app.lithiumups

import android.content.Context
import android.graphics.*
import android.view.MotionEvent
import android.view.View

// Energy flow and three cards under the gauge. Missing readings show a dash.
class BentoView(context: Context) : View(context) {
    private var all: Map<String, String> = mapOf()
    private var mains = false
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)
    var onTap: (String) -> Unit = {}

    // Same 340-unit grid as onDraw.
    override fun onTouchEvent(e: MotionEvent): Boolean {
        if (e.action == MotionEvent.ACTION_UP) {
            val x = e.x * 340f / width
            val y = e.y * 340f / width
            val third = (x / (340f / 3)).toInt().coerceIn(0, 2)
            onTap(when {
                y < 96f -> listOf("mains", "ups", "load")[if (Tr.arabic) 2 - third else third]
                x < 194f -> "cells"
                y < 175f -> "temp"
                else -> "remaining"
            })
            performClick()
        }
        return true
    }

    fun show(values: Map<String, String>, onMains: Boolean) { all = values.toMap(); mains = onMains; invalidate() }

    override fun onMeasure(w: Int, h: Int) {
        val width = MeasureSpec.getSize(w)
        setMeasuredDimension(width, width * 250 / 340)
    }

    private fun s(en: String, ar: String) = if (Tr.arabic) ar else en
    private fun v(key: String) = all[key] ?: "—"

    override fun onDraw(canvas: Canvas) {
        canvas.scale(width / 340f, width / 340f)
        fun box(x: Float, y: Float, w: Float, h: Float, color: Int) {
            paint.style = Paint.Style.FILL; paint.color = color
            canvas.drawRoundRect(x, y, x + w, y + h, 22f, 22f, paint)
        }
        fun text(t: String, x: Float, y: Float, size: Float, color: Int) {
            paint.style = Paint.Style.FILL; paint.color = color; paint.textSize = size; paint.textAlign = Paint.Align.CENTER
            canvas.drawText(t, x, y, paint)
        }
        val panel = Color.rgb(17, 19, 28); val mint = Color.rgb(125, 255, 195); val ink = Color.rgb(6, 43, 27)
        box(0f, 0f, 340f, 92f, panel)
        if (mains) {
            paint.style = Paint.Style.STROKE; paint.strokeWidth = 3f; paint.color = mint
            paint.pathEffect = DashPathEffect(floatArrayOf(4f, 8f), (System.currentTimeMillis() / 80 % 12).toFloat())
            canvas.drawLine(82f, 36f, 140f, 36f, paint); canvas.drawLine(200f, 36f, 258f, 36f, paint)
            paint.pathEffect = null
            postInvalidateDelayed(100)
        }
        // Mains on the reading side: right in Arabic, left in English.
        val nodes = listOf(v("in") to s("Mains", "الوطنية"), "UPS" to v("temp"), v("load") to s("Load", "الحمل"))
        nodes.forEachIndexed { i, node ->
            val x = if (Tr.arabic) 286f - i * 116f else 54f + i * 116f
            paint.style = Paint.Style.FILL; paint.color = Color.rgb(28, 31, 46); canvas.drawCircle(x, 36f, 27f, paint)
            text(node.first, x, 40f, 11f, Color.WHITE); text(node.second, x, 80f, 11f, Color.LTGRAY)
        }
        box(0f, 100f, 190f, 150f, mint)
        text(s("Cells", "الخلايا"), 95f, 122f, 13f, ink)
        text(v("bdiff"), 95f, 152f, 24f, ink)
        val cells = (1..32).mapNotNull { all["x_cell$it"]?.substringBefore(' ')?.toDoubleOrNull() }
        cells.forEachIndexed { i, volt ->
            val w = 166f / cells.size
            paint.color = if (volt < 2.8 || volt > 3.55) Color.rgb(200, 60, 60) else ink
            val top = 236f - ((volt - 2.5) / 1.15).coerceIn(0.1, 1.0).toFloat() * 66f
            canvas.drawRoundRect(12f + i * w + 1, top, 12f + (i + 1) * w - 1, 236f, 4f, 4f, paint)
        }
        box(198f, 100f, 142f, 71f, panel)
        text(s("Temperature", "الحرارة"), 269f, 124f, 12f, Color.LTGRAY)
        text(v("btemp"), 269f, 153f, 20f, Color.WHITE)
        box(198f, 179f, 142f, 71f, Color.rgb(143, 123, 255))
        text(s("Remaining", "المتبقي"), 269f, 203f, 12f, Color.BLACK)
        text(v("brem"), 269f, 232f, 20f, Color.BLACK)
    }
}
