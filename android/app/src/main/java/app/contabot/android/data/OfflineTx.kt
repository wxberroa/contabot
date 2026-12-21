package app.contabot.android.data

/** Un movimiento creado a mano sin conexión, a la espera de enviarse. [id] es también su clave de idempotencia. */
data class OfflineTx(
    val id: String,
    val createdAt: Long,
    val draft: TxDraft,
    /** Por qué no se pudo enviar todavía (sin red) o por qué el servidor lo rechazó. */
    val message: String? = null,
    /** El servidor lo rechazó (datos no válidos): no se reintenta solo, la persona decide. */
    val rejected: Boolean = false,
)

/** Decisiones de la captura sin conexión, sin tocar Android para poder probarlas. */
object OfflineRules {
    /** Solo los movimientos nuevos se guardan para después: corregir o borrar exige ver el estado real del servidor. */
    fun canQueue(draft: TxDraft): Boolean = draft.id == null

    /** Solo una falta de conexión justifica guardar para luego; un rechazo del servidor se le muestra a la persona. */
    fun shouldQueue(draft: TxDraft, result: Call<Unit>): Boolean = canQueue(draft) && result is Call.Failed && result.offline

    sealed interface Outcome {
        data object Sent : Outcome
        data class Retry(val message: String) : Outcome
        data class Rejected(val message: String) : Outcome
        data class Stop(val message: String) : Outcome
    }

    /** Qué hacer con un movimiento guardado según la respuesta al reenviarlo. */
    fun outcome(result: Call<Unit>): Outcome = when (result) {
        is Call.Ok -> Outcome.Sent
        is Call.Failed -> if (result.offline) Outcome.Retry(result.message) else Outcome.Rejected(result.message)
        is Call.Denied -> Outcome.Rejected(result.message)
        is Call.Unauthorized -> Outcome.Stop(result.message)
    }
}
