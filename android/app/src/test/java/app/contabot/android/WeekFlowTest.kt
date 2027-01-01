package app.contabot.android

import app.contabot.android.data.Tx
import app.contabot.android.data.TxType
import app.contabot.android.widget.WeekFlow
import org.junit.Assert.assertEquals
import org.junit.Assert.assertNull
import org.junit.Test
import java.math.BigDecimal
import java.time.LocalDate

class WeekFlowTest {
    private val today = LocalDate.of(2026, 12, 31)

    private fun tx(date: LocalDate, amount: String, type: TxType, currency: String = "DOP") =
        Tx("id", date, "", BigDecimal(amount), currency, type, "a", "A", "b", "B", null, null)

    @Test fun `siempre salen siete dias y acaban hoy`() {
        val flow = WeekFlow.of(emptyList(), today, "DOP", 1L)
        assertEquals(7, flow.days.size)
        assertEquals(today.minusDays(6), flow.days.first().date)
        assertEquals(today, flow.days.last().date)
    }

    @Test fun `suma ingresos y gastos por dia e ignora transferencias, otras monedas y fechas fuera de la semana`() {
        val txs = listOf(
            tx(today, "100", TxType.Income), tx(today, "40", TxType.Expense), tx(today, "10", TxType.Expense),
            tx(today, "999", TxType.Transfer), tx(today, "500", TxType.Expense, "USD"),
            tx(today.minusDays(7), "777", TxType.Income), tx(today.plusDays(1), "888", TxType.Expense),
        )
        val flow = WeekFlow.of(txs, today, "DOP", 1L)
        assertEquals(BigDecimal("100"), flow.days.last().income)
        assertEquals(BigDecimal("50"), flow.days.last().expense)
        assertEquals(BigDecimal("100"), flow.income)
        assertEquals(BigDecimal("50"), flow.expense)
    }

    @Test fun `lo guardado se lee igual que se escribio`() {
        val flow = WeekFlow.of(listOf(tx(today, "12.50", TxType.Expense)), today, "DOP", 42L)
        assertEquals(flow, WeekFlow.decode(flow.encode()))
    }

    @Test fun `un texto guardado roto o ausente no rompe el widget`() {
        assertNull(WeekFlow.decode(null))
        assertNull(WeekFlow.decode(""))
        assertNull(WeekFlow.decode("DOP|1|2026-12-31,1,2"))
        assertNull(WeekFlow.decode("DOP|tarde|x"))
    }
}
