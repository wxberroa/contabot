package app.contabot.android

import app.contabot.android.data.BudgetLine
import app.contabot.android.data.Budgets
import app.contabot.android.data.Currency
import app.contabot.android.data.Fmt
import app.contabot.android.data.Upcoming
import app.contabot.android.data.UpcomingPayment
import org.junit.Assert.assertEquals
import org.junit.Assert.assertTrue
import org.junit.Before
import org.junit.Test
import java.math.BigDecimal
import java.time.LocalDate

class AlertsTest {
    private val today = LocalDate.of(2026, 12, 18)

    @Before fun currencies() { Fmt.load(listOf(Currency("DOP", "Peso dominicano", "RD$", 2))) }

    private fun line(id: String, spent: Int, limit: Int) =
        BudgetLine(id, "Comida", BigDecimal(limit), BigDecimal(spent), BigDecimal(limit - spent), spent * 100.0 / limit)

    private fun budgets(vararg l: BudgetLine) = Budgets("2026-12", "DOP", l.toList())

    private fun pay(name: String, date: LocalDate, overdue: Boolean = false, card: Boolean = false) =
        UpcomingPayment(date, name, BigDecimal("1500.00"), "DOP", card, null, overdue)

    @Test fun `un presupuesto por debajo del 80 no avisa`() {
        assertTrue(Alerts.plan(listOf(budgets(line("c1", 79, 100))), null, today, emptySet()).isEmpty)
    }

    @Test fun `al 80 avisa de casi agotado y al 100 del limite, no de los dos a la vez`() {
        assertEquals(80, Alerts.level(line("c1", 80, 100)))
        assertEquals(100, Alerts.level(line("c1", 100, 100)))
        assertEquals(100, Alerts.level(line("c1", 250, 100)))

        val jump = Alerts.plan(listOf(budgets(line("c1", 130, 100))), null, today, emptySet()).budgets
        assertEquals(1, jump.size)
        assertTrue(jump.single().key.endsWith(":100"))
        assertTrue(jump.single().text.startsWith("Límite alcanzado"))
    }

    @Test fun `un presupuesto sin limite no avisa nunca`() {
        val none = BudgetLine("c1", "Otros", BigDecimal.ZERO, BigDecimal(500), BigDecimal(-500), 0.0)
        assertTrue(Alerts.plan(listOf(budgets(none)), null, today, emptySet()).isEmpty)
    }

    @Test fun `lo ya avisado no se repite pero el siguiente umbral si`() {
        val first = Alerts.plan(listOf(budgets(line("c1", 85, 100))), null, today, emptySet())
        assertEquals(1, first.budgets.size)

        assertTrue(Alerts.plan(listOf(budgets(line("c1", 90, 100))), null, today, first.keys.toSet()).isEmpty)
        assertEquals(1, Alerts.plan(listOf(budgets(line("c1", 101, 100))), null, today, first.keys.toSet()).budgets.size)
    }

    @Test fun `el mes siguiente vuelve a avisar`() {
        val december = Alerts.plan(listOf(budgets(line("c1", 85, 100))), null, today, emptySet())
        val january = Budgets("2027-01", "DOP", listOf(line("c1", 85, 100)))
        assertEquals(1, Alerts.plan(listOf(january), null, today, december.keys.toSet()).budgets.size)
    }

    @Test fun `avisa de pagos que vencen hoy, manana o en tres dias y no de los lejanos`() {
        val up = Upcoming(listOf(
            pay("Alquiler", today), pay("Netflix", today.plusDays(1)), pay("Luz", today.plusDays(3)), pay("Seguro", today.plusDays(4)),
        ), emptyList())

        val texts = Alerts.plan(emptyList(), up, today, emptySet()).payments.map { it.text }

        assertEquals(3, texts.size)
        assertTrue(texts[0].startsWith("Hoy · Alquiler: RD$1,500.00"))
        assertTrue(texts[1].startsWith("Mañana · Netflix"))
        assertTrue(texts[2].startsWith("En 3 días") && texts[2].contains("Luz"))
    }

    @Test fun `el mismo pago avisa de nuevo al acercarse y no al repetir la comprobacion`() {
        val soon = Upcoming(listOf(pay("Alquiler", today.plusDays(3))), emptyList())
        val first = Alerts.plan(emptyList(), soon, today, emptySet())
        assertEquals(1, first.payments.size)
        assertTrue(Alerts.plan(emptyList(), soon, today, first.keys.toSet()).isEmpty)

        val tomorrow = Upcoming(listOf(pay("Alquiler", today.plusDays(3))), emptyList())
        assertEquals(1, Alerts.plan(emptyList(), tomorrow, today.plusDays(2), first.keys.toSet()).payments.size)  // ahora es «mañana»
    }

    @Test fun `una tarjeta vencida avisa una sola vez`() {
        val late = Upcoming(listOf(pay("Tarjeta Visa", today.minusDays(2), overdue = true, card = true)), emptyList())
        val first = Alerts.plan(emptyList(), late, today, emptySet())
        assertTrue(first.payments.single().text.startsWith("Vencido · Tarjeta Visa"))
        assertTrue(Alerts.plan(emptyList(), late, today.plusDays(1), first.keys.toSet()).isEmpty)
    }
}
