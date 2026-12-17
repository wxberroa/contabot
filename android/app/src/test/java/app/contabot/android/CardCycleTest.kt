package app.contabot.android

import app.contabot.android.data.CardCycle
import org.junit.Assert.assertEquals
import org.junit.Test
import java.time.LocalDate

class CardCycleTest {
    private fun d(y: Int, m: Int, day: Int) = LocalDate.of(y, m, day)

    @Test fun lastStatementThisMonthOrPrevious() {
        assertEquals(d(2026, 12, 5), CardCycle.lastStatement(5, d(2026, 12, 14)))
        assertEquals(d(2026, 11, 20), CardCycle.lastStatement(20, d(2026, 12, 14)))
        assertEquals(d(2026, 12, 5), CardCycle.lastStatement(5, d(2026, 12, 5))) // el propio día cuenta
    }

    @Test fun statementDayAfterEndOfMonthIsClamped() {
        assertEquals(d(2026, 2, 28), CardCycle.lastStatement(31, d(2026, 3, 10)))
    }

    /** El caso de la captura de la web: corte el 5, fecha límite 26 dic (21 días), «faltan 12 días» el 14 dic. */
    @Test fun dueDateMatchesTheWeb() {
        assertEquals(d(2026, 12, 26), CardCycle.nextDueDate(5, 21, d(2026, 12, 14)))
    }

    @Test fun dueDatePassedMovesToNextCycle() {
        assertEquals(d(2027, 1, 26), CardCycle.nextDueDate(5, 21, d(2026, 12, 28)))
        assertEquals(d(2026, 12, 26), CardCycle.nextDueDate(5, 21, d(2026, 12, 26))) // vence hoy: aún cuenta
    }
}
