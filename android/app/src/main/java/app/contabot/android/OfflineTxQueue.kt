package app.contabot.android

import android.content.Context
import app.contabot.android.data.OfflineTx
import app.contabot.android.data.TxDraft
import app.contabot.android.data.TxType
import org.json.JSONArray
import org.json.JSONObject
import java.io.File
import java.math.BigDecimal
import java.time.LocalDate

/**
 * Movimientos creados a mano sin conexión. Mismo molde que [PaymentQueue]: archivo privado, escritura atómica y envío
 * por [SyncWorker] con la clave de idempotencia de cada uno, así un reintento nunca duplica.
 */
class OfflineTxQueue private constructor(private val file: File) {

    @Volatile var onChange: (() -> Unit)? = null

    @Synchronized fun all(): List<OfflineTx> = read().sortedBy { it.createdAt }

    @Synchronized fun pending(): List<OfflineTx> = all().filterNot { it.rejected }

    @Synchronized fun add(item: OfflineTx) = write(read() + item)

    @Synchronized fun update(id: String, change: (OfflineTx) -> OfflineTx) = write(read().map { if (it.id == id) change(it) else it })

    @Synchronized fun remove(id: String) = write(read().filterNot { it.id == id })

    @Synchronized fun clear() = write(emptyList())

    /** Vuelve a poner en cola los rechazados (por ejemplo, tras corregir un permiso). */
    @Synchronized fun retryRejected() = write(read().map { if (it.rejected) it.copy(rejected = false, message = null) else it })

    private fun read(): List<OfflineTx> = runCatching {
        if (!file.exists()) return emptyList()
        val arr = JSONArray(file.readText())
        (0 until arr.length()).map { decode(arr.getJSONObject(it)) }
    }.getOrDefault(emptyList())

    private fun write(items: List<OfflineTx>) {
        val tmp = File(file.parentFile, file.name + ".tmp")
        tmp.writeText(JSONArray(items.map(::encode)).toString())
        if (!tmp.renameTo(file)) {
            file.writeText(tmp.readText())
            tmp.delete()
        }
        onChange?.invoke()
    }

    private fun encode(t: OfflineTx) = JSONObject().apply {
        put("id", t.id); put("createdAt", t.createdAt); put("message", t.message); put("rejected", t.rejected)
        val d = t.draft
        put("type", d.type.name); put("date", d.date.toString()); put("amount", d.amount.toPlainString()); put("accountId", d.accountId)
        put("targetAccountId", d.targetAccountId); put("payee", d.payee); put("description", d.description); put("categoryId", d.categoryId)
        put("destinationAmount", d.destinationAmount?.toPlainString())
    }

    private fun decode(o: JSONObject) = OfflineTx(
        id = o.getString("id"), createdAt = o.getLong("createdAt"),
        message = o.optString("message").takeIf { it.isNotEmpty() && it != "null" }, rejected = o.optBoolean("rejected"),
        draft = TxDraft(
            id = null, type = TxType.valueOf(o.getString("type")), date = LocalDate.parse(o.getString("date")),
            amount = BigDecimal(o.getString("amount")), accountId = o.getString("accountId"),
            targetAccountId = o.optString("targetAccountId").takeIf { it.isNotEmpty() && it != "null" },
            payee = o.optString("payee"), description = o.optString("description"),
            categoryId = o.optString("categoryId").takeIf { it.isNotEmpty() && it != "null" },
            destinationAmount = o.optString("destinationAmount").takeIf { it.isNotEmpty() && it != "null" }?.let(::BigDecimal),
        ),
    )

    companion object {
        @Volatile private var instance: OfflineTxQueue? = null

        fun get(context: Context): OfflineTxQueue = instance ?: synchronized(this) {
            instance ?: OfflineTxQueue(File(context.applicationContext.filesDir, "offline-tx.json")).also { instance = it }
        }
    }
}
