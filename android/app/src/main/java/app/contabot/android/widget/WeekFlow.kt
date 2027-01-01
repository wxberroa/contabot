package app.contabot.android.widget

import app.contabot.android.data.Tx
import app.contabot.android.data.TxType
import java.math.BigDecimal
import java.time.LocalDate

/** Ingresos y gastos de un día, en la moneda de la gráfica. */
data class DayFlow(val date: LocalDate, val income: BigDecimal, val expense: BigDecimal)

/** Los últimos 7 días (hoy incluido) para la gráfica del widget. Se guarda como texto para dibujarla sin red. */
data class WeekFlow(val currency: String, val days: List<DayFlow>, val updatedAt: Long) {
    val income: BigDecimal get() = days.fold(BigDecimal.ZERO) { a, d -> a + d.income }
    val expense: BigDecimal get() = days.fold(BigDecimal.ZERO) { a, d -> a + d.expense }

    /** «moneda|hora|fecha,ingresos,gastos;fecha,ingresos,gastos;…» */
    fun encode(): String = listOf(currency, updatedAt, days.joinToString(";") { "${it.date},${it.income.toPlainString()},${it.expense.toPlainString()}" }).joinToString("|")

    companion object {
        const val DAYS = 7

        /** Suma por día los ingresos y gastos de [currency]; las transferencias no cuentan ni como ingreso ni como gasto. */
        fun of(txs: List<Tx>, today: LocalDate, currency: String, now: Long): WeekFlow {
            val days = (DAYS - 1 downTo 0).map { today.minusDays(it.toLong()) }
            val flows = days.map { day ->
                val own = txs.filter { it.date == day && it.currency == currency }
                DayFlow(
                    day,
                    own.filter { it.type == TxType.Income }.fold(BigDecimal.ZERO) { a, t -> a + t.amount },
                    own.filter { it.type == TxType.Expense }.fold(BigDecimal.ZERO) { a, t -> a + t.amount },
                )
            }
            return WeekFlow(currency, flows, now)
        }

        fun decode(text: String?): WeekFlow? {
            val p = text?.split('|') ?: return null
            if (p.size != 3) return null
            return runCatching {
                val days = p[2].split(';').map { row ->
                    val c = row.split(',')
                    require(c.size == 3)
                    DayFlow(LocalDate.parse(c[0]), BigDecimal(c[1]), BigDecimal(c[2]))
                }
                require(days.size == DAYS)
                WeekFlow(p[0], days, p[1].toLong())
            }.getOrNull()
        }
    }
}
