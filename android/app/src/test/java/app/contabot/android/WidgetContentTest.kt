package app.contabot.android

import app.contabot.android.widget.WidgetContent
import app.contabot.android.widget.WidgetSnapshot
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertNull
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal

class WidgetContentTest {
    private val snapshot = WidgetSnapshot("DOP", BigDecimal("125000.50"), BigDecimal("8400"), 1_700_000_000_000)

    @Test fun `el resumen guardado se lee igual que se escribio`() {
        assertEquals(snapshot, WidgetSnapshot.decode(snapshot.encode()))
    }

    @Test fun `un resumen guardado roto o ausente no rompe el widget`() {
        assertNull(WidgetSnapshot.decode(null))
        assertNull(WidgetSnapshot.decode(""))
        assertNull(WidgetSnapshot.decode("DOP|1|2"))
        assertNull(WidgetSnapshot.decode("DOP|abc|2|3"))
        assertNull(WidgetSnapshot.decode("DOP|1|2|tarde"))
    }

    @Test fun `sin datos aun el widget lo dice`() {
        val c = WidgetContent.of(null, hideBalances = false, pinEnabled = false)
        assertTrue(c.empty)
        assertEquals("—", c.netWorth)
    }

    @Test fun `con saldos ocultos o con PIN las cifras no salen en la pantalla de inicio`() {
        listOf(true to false, false to true, true to true).forEach { (hide, pin) ->
            val c = WidgetContent.of(snapshot, hide, pin)
            assertTrue(c.hidden)
            assertEquals(WidgetContent.HIDDEN, c.netWorth)
            assertEquals(WidgetContent.HIDDEN, c.spent)
        }
    }

    @Test fun `con todo visible salen el patrimonio y el gasto formateados`() {
        val c = WidgetContent.of(snapshot, hideBalances = false, pinEnabled = false)
        assertFalse(c.hidden)
        assertFalse(c.empty)
        assertTrue(c.netWorth.contains("125"))
        assertTrue(c.spent.contains("8"))
    }
}
