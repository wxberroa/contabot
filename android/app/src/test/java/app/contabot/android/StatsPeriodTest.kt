package app.contabot.android

import app.contabot.android.data.Fmt
import app.contabot.android.data.StatsPeriod
import org.junit.Assert.assertEquals
import org.junit.Test
import java.time.LocalDate

class StatsPeriodTest {
    @Test fun `cada periodo pide a la API lo que pide la web`() {
        assertEquals("months=6", StatsPeriod.Months(6).query())
        assertEquals("days=15", StatsPeriod.Days(15).query())
        assertEquals("days=26&monthToDate=true", StatsPeriod.ThisMonth.query(LocalDate.of(2026, 12, 26)))
    }

    @Test fun `en el eje diario salen todos los dias con 7, cada dos con 15 y cada cinco con 30, y siempre el ultimo`() {
        fun labels(n: Int) = (0 until n).map { Fmt.dayLabel(LocalDate.of(2026, 12, 1).plusDays(it.toLong()), it, n) }
        assertEquals((1..7).map { it.toString() }, labels(7))
        assertEquals(listOf("1", "", "3", "", "5", "", "7", "", "9", "", "11", "", "13", "", "15"), labels(15))
        val thirty = labels(30)
        assertEquals("1", thirty.first())
        assertEquals("6", thirty[5])
        assertEquals("", thirty[6])
        assertEquals("30", thirty.last())
    }
}
