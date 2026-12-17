package app.contabot.android

import app.contabot.android.data.Currency
import app.contabot.android.data.Fmt
import java.math.BigDecimal
import org.junit.Assert.assertEquals
import org.junit.Before
import org.junit.Test

class FmtTest {
    @Before fun catalog() = Fmt.load(listOf(Currency("EUR", "Euro", "€", 2), Currency("USD", "Dólar", "US$", 2), Currency("DOP", "Peso dominicano", "RD$", 2)))

    @Test fun `el euro va a la española con el simbolo detras`() =
        assertEquals("1.234,56 €", Fmt.money(BigDecimal("1234.56"), "EUR"))

    @Test fun `el peso dominicano lleva el simbolo delante y punto decimal`() {
        assertEquals("RD$1,152.00", Fmt.money(BigDecimal("1152"), "DOP"))
        assertEquals("−RD$52,709.53", Fmt.money(BigDecimal("-52709.53"), "DOP"))
    }

    @Test fun `el dolar tambien`() = assertEquals("US$20.00", Fmt.money(BigDecimal("20"), "USD"))

    @Test fun `con signo explicito`() {
        assertEquals("+RD$18.50", Fmt.signed(BigDecimal("18.5"), "DOP", true))
        assertEquals("−12,00 €", Fmt.signed(BigDecimal("12"), "EUR", false))
    }
}
