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

    override fun onDraw(canvas: Canvas) {
        val u = minOf(width / 32f, height / 32f)
        canvas.translate((width - 32 * u) / 2, (height - 32 * u) / 2)
        canvas.scale(u, u)
        val body = Path().apply { addRoundRect(0f, 7f, 29f, 25f, 5.5f, 5.5f, Path.Direction.CW) }
        paint.style = Paint.Style.FILL
        paint.color = color; paint.alpha = 80
        canvas.drawPath(body, paint)
        paint.color = Color.WHITE; paint.alpha = 150
        canvas.drawRoundRect(30f, 12f, 32f, 20f, 1f, 1f, paint)
        soc?.takeIf { it > 0 }?.let {
            canvas.save()
            canvas.clipRect(0f, 7f, maxOf(4f, 29f * minOf(it, 100) / 100), 25f)
            paint.color = color
            canvas.drawPath(body, paint)
            canvas.restore()
        }
        if (mark == ' ') return
        val shape = Path()
        if (mark == 'c') {
            shape.moveTo(17f, 3f); shape.lineTo(7f, 18f); shape.lineTo(13.5f, 18f); shape.lineTo(11.5f, 29f)
            shape.lineTo(22f, 13.5f); shape.lineTo(15.5f, 13.5f); shape.close()
        } else {
            paint.textSize = 24f; paint.typeface = Typeface.DEFAULT_BOLD
            paint.getTextPath(mark.toString(), 0, 1, 15f - paint.measureText(mark.toString()) / 2, 25f, shape)
        }
        paint.style = Paint.Style.STROKE; paint.strokeWidth = 2.5f; paint.strokeJoin = Paint.Join.ROUND
        paint.color = Color.BLACK
        canvas.drawPath(shape, paint)
        paint.style = Paint.Style.FILL; paint.color = Color.WHITE
        canvas.drawPath(shape, paint)
    }
}
