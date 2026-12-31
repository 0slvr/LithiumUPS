package app.lithiumups

import android.content.Context
import android.graphics.*
import android.view.View

// Same shapes and colours as the Windows icon: bolt = charging, "!" = fault, "?" = no UPS.
class BatteryView(context: Context) : View(context) {
    private var soc: Int? = null
    private var mark = '?'
    private var color = Color.GRAY
    private val paint = Paint(Paint.ANTI_ALIAS_FLAG)

    fun show(soc: Int?, mark: Char, color: Int) {
        if (soc == this.soc && mark == this.mark && color == this.color) return
        this.soc = soc; this.mark = mark; this.color = color
        invalidate()
    }

    // Segmented half-circle gauge with the percentage inside.
    override fun onDraw(canvas: Canvas) {
        val u = minOf(width / 300f, height / 180f)
        canvas.translate((width - 300 * u) / 2, (height - 180 * u) / 2)
        canvas.scale(u, u)
        paint.style = Paint.Style.STROKE; paint.strokeWidth = 5f; paint.strokeCap = Paint.Cap.ROUND
        val lit = ((soc ?: 0) * 40 + 50) / 100
        for (i in 0 until 40) {
            val a = Math.PI * (1 - i / 39.0)
            val x = Math.cos(a).toFloat(); val y = Math.sin(a).toFloat()
            paint.color = if (i < lit) color else Color.rgb(28, 31, 46)
            canvas.drawLine(150 + 112 * x, 145 - 112 * y, 150 + 136 * x, 145 - 136 * y, paint)
        }
        paint.style = Paint.Style.FILL; paint.color = Color.WHITE
        paint.textAlign = Paint.Align.CENTER; paint.textSize = 60f; paint.typeface = Typeface.DEFAULT_BOLD
        canvas.drawText(soc?.let { "$it%" } ?: "—", 150f, 138f, paint)
        if (mark == '!' || mark == '?') { paint.textSize = 28f; paint.color = color; canvas.drawText(mark.toString(), 150f, 72f, paint) }
    }
}
