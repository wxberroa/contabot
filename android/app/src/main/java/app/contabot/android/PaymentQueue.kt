package app.contabot.android

import android.content.Context
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.math.BigDecimal

enum class PaymentState {
    /** Esperando a enviarse (sin red, o a la espera de la cola). */
    PENDING,
    /** Contabot lo tiene. */
    SENT,
    /** Falta algo o el servidor lo rechazó: requiere que lo mires. */
    REVIEW,
    /** No se pudo interpretar: se muestra para que sepas qué llegó, no se envía. */
    UNPARSED,
}

data class QueuedPayment(
    /** También es la clave de idempotencia: el mismo aviso reenviado no se cuenta dos veces. */
    val id: String,
    val createdAt: Long,
    val source: String,
    val amount: BigDecimal,
    val merchant: String,
    val cardLast4: String?,
    val accountId: String?,
    val currency: String?,
    val occurredAt: String,
    val isIncome: Boolean,
    val state: PaymentState,
    val message: String? = null,
    /** Solo para UNPARSED: el texto recibido, truncado, para entender por qué no se interpretó. */
    val raw: String? = null,
    /** El servidor dijo que se parece a un movimiento que ya existe (queda en «Revisar» hasta que decidas). */
    val duplicate: Boolean = false,
    /** Tras «Registrar igualmente»: el servidor no debe volver a rechazarlo por parecido. */
    val allowDuplicate: Boolean = false,
) {
    fun toJson() = JSONObject().apply {
        put("id", id); put("createdAt", createdAt); put("source", source); put("amount", amount.toPlainString())
        put("merchant", merchant); put("cardLast4", cardLast4); put("accountId", accountId); put("currency", currency)
        put("occurredAt", occurredAt); put("isIncome", isIncome); put("state", state.name); put("message", message); put("raw", raw)
        put("duplicate", duplicate); put("allowDuplicate", allowDuplicate)
    }

    companion object {
        fun fromJson(o: JSONObject) = QueuedPayment(
            id = o.getString("id"), createdAt = o.getLong("createdAt"), source = o.optString("source"),
            amount = BigDecimal(o.optString("amount", "0")), merchant = o.optString("merchant"),
            cardLast4 = o.optString("cardLast4").takeIf { it.isNotEmpty() && it != "null" },
            accountId = o.optString("accountId").takeIf { it.isNotEmpty() && it != "null" },
            currency = o.optString("currency").takeIf { it.isNotEmpty() && it != "null" },
            occurredAt = o.optString("occurredAt"), isIncome = o.optBoolean("isIncome"),
            state = PaymentState.valueOf(o.getString("state")),
            message = o.optString("message").takeIf { it.isNotEmpty() && it != "null" },
            raw = o.optString("raw").takeIf { it.isNotEmpty() && it != "null" },
            duplicate = o.optBoolean("duplicate"), allowDuplicate = o.optBoolean("allowDuplicate"),
        )
    }
}

/**
 * Cola persistente en un archivo privado de la app. Sobrevive a reinicios y a falta de red; la envía [SyncWorker].
 * Se limita el historial para no crecer sin fin (los pendientes nunca se descartan).
 */
class PaymentQueue private constructor(private val file: File) {

    /** La pantalla se suscribe para refrescarse sola cuando llega o cambia un pago (desde el servicio o el worker). */
    @Volatile var onChange: (() -> Unit)? = null

    @Synchronized fun all(): List<QueuedPayment> = read().sortedByDescending { it.createdAt }

    @Synchronized fun pending(): List<QueuedPayment> = read().filter { it.state == PaymentState.PENDING }.sortedBy { it.createdAt }

    /**
     * Android republica una notificación actualizada con otra hora y el mismo texto: si ya hay un pago igual
     * (mismo origen, importe, comercio y tarjeta) de hace menos de [windowMs], es el mismo aviso y no un pago nuevo.
     */
    @Synchronized fun hasRecentDuplicate(source: String, amount: BigDecimal, merchant: String, cardLast4: String?, now: Long, windowMs: Long = 120_000): Boolean =
        read().any {
            it.state != PaymentState.UNPARSED && it.source == source && it.amount.compareTo(amount) == 0 &&
                it.merchant == merchant && it.cardLast4 == cardLast4 && now - it.createdAt in 0..windowMs
        }

    /** false si ese aviso ya estaba (una notificación actualizada se publica varias veces con el mismo texto). */
    @Synchronized fun add(payment: QueuedPayment): Boolean {
        val items = read()
        if (items.any { it.id == payment.id }) return false
        write(trim(items + payment))
        return true
    }

    @Synchronized fun update(id: String, change: (QueuedPayment) -> QueuedPayment) {
        write(read().map { if (it.id == id) change(it) else it })
    }

    @Synchronized fun remove(id: String) = write(read().filterNot { it.id == id })

    @Synchronized fun clear() = write(emptyList())

    @Synchronized fun clearPendingAndReview() = write(read().filter { it.state == PaymentState.SENT })

    private fun trim(items: List<QueuedPayment>): List<QueuedPayment> {
        val keep = items.sortedByDescending { it.createdAt }
        val active = keep.filter { it.state == PaymentState.PENDING || it.state == PaymentState.REVIEW }
        val rest = keep.filterNot { it.state == PaymentState.PENDING || it.state == PaymentState.REVIEW }.take(MAX_HISTORY)
        return (active + rest).sortedBy { it.createdAt }
    }

    private fun read(): List<QueuedPayment> = runCatching {
        if (!file.exists()) return emptyList()
        val arr = JSONArray(file.readText())
        (0 until arr.length()).map { QueuedPayment.fromJson(arr.getJSONObject(it)) }
    }.getOrDefault(emptyList())

    private fun write(items: List<QueuedPayment>) {
        val tmp = File(file.parentFile, file.name + ".tmp")
        tmp.writeText(JSONArray(items.map { it.toJson() }).toString())
        if (!tmp.renameTo(file)) {
            file.writeText(tmp.readText())
            tmp.delete()
        }
        onChange?.invoke()
    }

    companion object {
        private const val MAX_HISTORY = 60
        @Volatile private var instance: PaymentQueue? = null

        fun get(context: Context): PaymentQueue = instance ?: synchronized(this) {
            instance ?: PaymentQueue(File(context.applicationContext.filesDir, "payments.json")).also { instance = it }
        }
    }
}
