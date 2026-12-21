package app.contabot.android

import app.contabot.android.data.Call
import app.contabot.android.data.OfflineRules
import app.contabot.android.data.OfflineRules.Outcome
import app.contabot.android.data.TxDraft
import app.contabot.android.data.TxType
import org.junit.Assert.assertEquals
import org.junit.Assert.assertFalse
import org.junit.Assert.assertTrue
import org.junit.Test
import java.math.BigDecimal
import java.time.LocalDate

class OfflineTxTest {
    private fun draft(id: String? = null) = TxDraft(id, TxType.Expense, LocalDate.of(2026, 12, 1), BigDecimal("10.00"), "a1", null, "Colmado", "", null)

    @Test fun `solo los movimientos nuevos se guardan para despues`() {
        assertTrue(OfflineRules.canQueue(draft()))
        assertFalse(OfflineRules.canQueue(draft("t1")))
    }

    @Test fun `solo una falta de conexion se guarda para despues`() {
        assertTrue(OfflineRules.shouldQueue(draft(), Call.Failed("sin red", offline = true)))
        assertFalse(OfflineRules.shouldQueue(draft(), Call.Failed("importe no valido")))
        assertFalse(OfflineRules.shouldQueue(draft(), Call.Ok(Unit)))
        assertFalse(OfflineRules.shouldQueue(draft(), Call.Unauthorized("token")))
        assertFalse(OfflineRules.shouldQueue(draft("t1"), Call.Failed("sin red", offline = true)))
    }

    @Test fun `la respuesta al reenviar decide que hacer`() {
        assertEquals(Outcome.Sent, OfflineRules.outcome(Call.Ok(Unit)))
        assertEquals(Outcome.Retry("sin red"), OfflineRules.outcome(Call.Failed("sin red", offline = true)))
        assertEquals(Outcome.Rejected("mal"), OfflineRules.outcome(Call.Failed("mal")))
        assertEquals(Outcome.Rejected("sin permiso"), OfflineRules.outcome(Call.Denied("sin permiso")))
        assertEquals(Outcome.Stop("token"), OfflineRules.outcome(Call.Unauthorized("token")))
    }
}
