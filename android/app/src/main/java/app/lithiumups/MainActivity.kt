package app.lithiumups

import android.app.Activity
import android.graphics.Color
import android.os.Bundle
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView

class MainActivity : Activity() {
    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        val box = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL
            setPadding(48, 48, 48, 48)
        }
        fun text(s: String, size: Float, color: Int) = box.addView(TextView(this).apply {
            text = s; textSize = size; setTextColor(color); setPadding(0, 16, 0, 16)
        })
        text("LithiumUPS", 28f, Color.WHITE)
        text("غير متصل | Not connected", 16f, Color.rgb(255, 165, 0))
        text("UPS", 22f, Color.CYAN)
        listOf("فولتية الدخول", "فولتية الخروج", "الحمل", "التردد", "الحرارة", "الحالة")
            .forEach { text("$it: —", 18f, Color.WHITE) }
        text("البطارية | Battery", 22f, Color.CYAN)
        listOf("النسبة", "الفولتية", "التيار", "فرق الخلايا", "الحرارة")
            .forEach { text("$it: —", 18f, Color.WHITE) }
        setContentView(ScrollView(this).apply { fitsSystemWindows = true; addView(box) })
    }
}
