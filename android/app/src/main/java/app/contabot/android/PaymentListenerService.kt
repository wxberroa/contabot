package app.contabot.android

import android.app.Notification
import android.net.ConnectivityManager
import android.net.Network
import android.service.notification.NotificationListenerService
import android.service.notification.StatusBarNotification
import java.security.MessageDigest
import java.time.Instant
import java.time.OffsetDateTime
import java.time.ZoneId
import java.time.format.DateTimeFormatter

/**
 * Lee las notificaciones de las aplicaciones que elijas (por defecto, solo Google Wallet) y las convierte en pagos.
 * Todo lo demás se ignora sin leerse. Nada sale del teléfono salvo el pago ya interpretado, hacia TU servidor.
 */
class PaymentListenerService : NotificationListenerService() {

    private var networkCallback: ConnectivityManager.NetworkCallback? = null

    /** El servicio vive mientras Android lo mantenga enlazado: aprovecha para reintentar al volver la red. */
    override fun onListenerConnected() {
        val store = SecureStore(this)
        if (store.isConnected) SyncWorker.schedulePeriodic(applicationContext)
        val cm = getSystemService(ConnectivityManager::class.java) ?: return
        val callback = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) {
                if (PaymentQueue.get(applicationContext).pending().isNotEmpty()) SyncWorker.enqueue(applicationContext)
            }
        }
        runCatching { cm.registerDefaultNetworkCallback(callback); networkCallback = callback }
    }

    override fun onListenerDisconnected() {
        networkCallback?.let { cb -> runCatching { getSystemService(ConnectivityManager::class.java)?.unregisterNetworkCallback(cb) } }
        networkCallback = null
    }

    override fun onNotificationPosted(sbn: StatusBarNotification) {
        val store = SecureStore(this)
        if (!store.isConnected || sbn.packageName !in store.watchedPackages) return
        if (sbn.notification.flags and Notification.FLAG_GROUP_SUMMARY != 0) return

        val extras = sbn.notification.extras
        val title = extras.getCharSequence(Notification.EXTRA_TITLE)?.toString()
        val text = (extras.getCharSequence(Notification.EXTRA_BIG_TEXT) ?: extras.getCharSequence(Notification.EXTRA_TEXT))?.toString()
        if (title.isNullOrBlank() && text.isNullOrBlank()) return

        val queue = PaymentQueue.get(this)
        val id = stableId(sbn.packageName, sbn.postTime, title, text)
        val occurredAt = OffsetDateTime.ofInstant(Instant.ofEpochMilli(sbn.postTime), ZoneId.systemDefault())
            .format(DateTimeFormatter.ISO_OFFSET_DATE_TIME)

        val parsed = PaymentParser.parse(title, text)
        if (parsed == null) {
            // Solo se guarda un fragmento, para que el usuario vea qué llegó y por qué no se interpretó.
            queue.add(unparsed(id, sbn, occurredAt, listOfNotNull(title, text).joinToString(" · ").take(160)))
            return
        }

        val merchant = parsed.merchant ?: "Pago con tarjeta"
        if (queue.hasRecentDuplicate(sbn.packageName, parsed.amount, merchant, parsed.cardLast4, System.currentTimeMillis())) return

        val accountId = if (parsed.cardLast4 == null) store.defaultAccountId else null
        val missing = parsed.cardLast4 == null && accountId == null
        val added = queue.add(
            QueuedPayment(
                id = id, createdAt = System.currentTimeMillis(), source = sbn.packageName,
                amount = parsed.amount, merchant = merchant,
                cardLast4 = parsed.cardLast4, accountId = accountId, currency = parsed.currency,
                occurredAt = occurredAt, isIncome = parsed.isIncome,
                state = if (missing) PaymentState.REVIEW else PaymentState.PENDING,
                message = if (missing) "No indica la tarjeta y no hay cuenta predeterminada. Elige una en Ajustes y reintenta." else null,
            ),
        )
        if (added && !missing) SyncWorker.enqueue(applicationContext)
    }

    private fun unparsed(id: String, sbn: StatusBarNotification, occurredAt: String, raw: String) = QueuedPayment(
        id = id, createdAt = System.currentTimeMillis(), source = sbn.packageName, amount = java.math.BigDecimal.ZERO,
        merchant = "", cardLast4 = null, accountId = null, currency = null, occurredAt = occurredAt, isIncome = false,
        state = PaymentState.UNPARSED, message = "No se reconoció un pago en este aviso.", raw = raw,
    )

    /** Mismo aviso → mismo id, aunque Android lo republique. Sirve de clave de idempotencia (hex, 32 caracteres). */
    private fun stableId(pkg: String, postTime: Long, title: String?, text: String?): String {
        val digest = MessageDigest.getInstance("SHA-256").digest("$pkg|$postTime|$title|$text".toByteArray())
        return "an-" + digest.joinToString("") { "%02x".format(it) }.take(32)
    }
}
