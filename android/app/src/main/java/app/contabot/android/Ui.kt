package app.contabot.android

import android.content.Context
import android.graphics.Color
import android.graphics.Typeface
import android.graphics.drawable.GradientDrawable
import android.text.InputType
import android.view.Gravity
import android.view.View
import android.view.ViewGroup
import android.widget.Button
import android.widget.EditText
import android.widget.LinearLayout
import android.widget.TextView

/** Paleta de Contabot (oscuro, un solo acento). Las vistas se crean en código: sin XML ni librerías de UI. */
object Palette {
    val bg = Color.parseColor("#0B0E12")
    val card = Color.parseColor("#12171D")
    val raised = Color.parseColor("#1A2028")
    val line = Color.parseColor("#26ffffff")
    val text = Color.parseColor("#E7E9EC")
    val muted = Color.parseColor("#A0A8B1")
    val faint = Color.parseColor("#6B737C")
    val accent = Color.parseColor("#5EEAD4")
    val accentInk = Color.parseColor("#04201B")
    val negative = Color.parseColor("#F08A8A")
    val warn = Color.parseColor("#F2C26B")
}

class Ui(private val context: Context) {
    private val density = context.resources.displayMetrics.density
    fun dp(v: Int) = (v * density).toInt()

    private fun shape(color: Int, radius: Int, stroke: Int? = null) = GradientDrawable().apply {
        setColor(color); cornerRadius = dp(radius).toFloat(); stroke?.let { setStroke(dp(1), it) }
    }

    fun column(padding: Int = 0, gap: Int = 0): LinearLayout = LinearLayout(context).apply {
        orientation = LinearLayout.VERTICAL
        setPadding(dp(padding), dp(padding), dp(padding), dp(padding))
        if (gap > 0) {
            showDividers = LinearLayout.SHOW_DIVIDER_MIDDLE
            dividerDrawable = GradientDrawable().apply { setSize(1, dp(gap)); setColor(Color.TRANSPARENT) }
        }
    }

    fun row(gap: Int = 8): LinearLayout = LinearLayout(context).apply {
        orientation = LinearLayout.HORIZONTAL
        gravity = Gravity.CENTER_VERTICAL
        showDividers = LinearLayout.SHOW_DIVIDER_MIDDLE
        dividerDrawable = GradientDrawable().apply { setSize(dp(gap), 1); setColor(Color.TRANSPARENT) }
    }

    fun card(gap: Int = 10): LinearLayout = column(padding = 16, gap = gap).apply { background = shape(Palette.card, 16, Palette.line) }

    fun title(text: String, size: Float = 26f) = TextView(context).apply {
        this.text = text; textSize = size; setTextColor(Palette.text); typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        letterSpacing = -0.01f
    }

    fun heading(text: String) = TextView(context).apply {
        this.text = text; textSize = 13f; setTextColor(Palette.muted); isAllCaps = true; letterSpacing = 0.06f
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
    }

    fun body(text: String, color: Int = Palette.muted, size: Float = 15f) = TextView(context).apply {
        this.text = text; textSize = size; setTextColor(color); setLineSpacing(0f, 1.15f)
    }

    fun strong(text: String, size: Float = 16f) = body(text, Palette.text, size).apply { typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL) }

    fun note(text: String, color: Int = Palette.warn) = body(text, color, 13.5f).apply {
        setPadding(dp(12), dp(10), dp(12), dp(10)); background = shape(Palette.raised, 10)
    }

    fun field(hint: String, secret: Boolean = false) = EditText(context).apply {
        this.hint = hint; setHintTextColor(Palette.faint); setTextColor(Palette.text); textSize = 16f
        inputType = if (secret) InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_PASSWORD
        else InputType.TYPE_CLASS_TEXT or InputType.TYPE_TEXT_VARIATION_URI
        setSingleLine(); setPadding(dp(14), dp(12), dp(14), dp(12))
        background = shape(Palette.bg, 12, Palette.line)
    }

    fun primary(text: String, onClick: () -> Unit) = Button(context).apply {
        this.text = text; isAllCaps = false; textSize = 16f; setTextColor(Palette.accentInk)
        typeface = Typeface.create("sans-serif-medium", Typeface.NORMAL)
        background = shape(Palette.accent, 12); stateListAnimator = null; minHeight = dp(48)
        setOnClickListener { onClick() }
    }

    fun secondary(text: String, danger: Boolean = false, onClick: () -> Unit) = Button(context).apply {
        this.text = text; isAllCaps = false; textSize = 15f
        setTextColor(if (danger) Palette.negative else Palette.text)
        background = shape(Color.TRANSPARENT, 12, if (danger) Palette.negative else Palette.line); stateListAnimator = null; minHeight = dp(44)
        setOnClickListener { onClick() }
    }

    fun space(h: Int) = View(context).apply { layoutParams = LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, dp(h)) }

    fun LinearLayout.add(vararg views: View) = views.forEach { addView(it) }
}
