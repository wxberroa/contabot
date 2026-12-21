package app.contabot.android.widget

import app.contabot.android.data.Fmt
import app.contabot.android.data.Summary
import java.math.BigDecimal

/** Lo último que se supo del servidor, para dibujar el widget sin red. Se guarda como texto plano separado por «|». */
data class WidgetSnapshot(val currency: String, val netWorth: BigDecimal, val spent: BigDecimal, val updatedAt: Long) {
    fun encode(): String = listOf(currency, netWorth.toPlainString(), spent.toPlainString(), updatedAt).joinToString("|")

    companion object {
        fun of(summary: Summary, now: Long) = WidgetSnapshot(summary.currency, summary.netWorth, summary.expenses, now)

        fun decode(text: String?): WidgetSnapshot? {
            val p = text?.split('|') ?: return null
            if (p.size != 4) return null
            return runCatching { WidgetSnapshot(p[0], BigDecimal(p[1]), BigDecimal(p[2]), p[3].toLong()) }.getOrNull()
        }
    }
}

/** Qué se escribe en el widget. Con los saldos ocultos o el PIN activo, las cifras no salen en la pantalla de inicio. */
data class WidgetContent(val netWorth: String, val spent: String, val hidden: Boolean, val empty: Boolean) {
    companion object {
        const val HIDDEN = "••••"

        fun of(snapshot: WidgetSnapshot?, hideBalances: Boolean, pinEnabled: Boolean): WidgetContent {
            val hidden = hideBalances || pinEnabled
            return when {
                snapshot == null -> WidgetContent("—", "—", hidden, empty = true)
                hidden -> WidgetContent(HIDDEN, HIDDEN, hidden = true, empty = false)
                else -> WidgetContent(Fmt.money(snapshot.netWorth, snapshot.currency), Fmt.money(snapshot.spent, snapshot.currency), hidden = false, empty = false)
            }
        }
    }
}
