package app.contabot.android

import android.content.Context
import app.contabot.android.data.OfflineRules
import androidx.work.BackoffPolicy
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.Worker
import androidx.work.WorkerParameters
import java.util.concurrent.TimeUnit

/**
 * Envía a Contabot los pagos pendientes y reintenta con espera creciente si no hay conexión.
 * Sin restricción de red a propósito: Android solo da por «conectada» una red con internet validado, y un servidor
 * casero se alcanza a menudo por una VPN, Tailscale o una Wi-Fi sin salida a internet.
 */
class SyncWorker(context: Context, params: WorkerParameters) : Worker(context, params) {

    override fun doWork(): Result {
        val store = SecureStore(applicationContext)
        val server = store.server
        val token = store.token
        if (server == null || token == null) return Result.success()

        val queue = PaymentQueue.get(applicationContext)
        val api = ContabotApi(server, token)
        var retry = false

        for (payment in queue.pending()) {
            when (val result = api.ingest(payment)) {
                is IngestResult.Done -> {
                    queue.update(payment.id) { it.copy(state = PaymentState.SENT, message = null) }
                    // Solo la primera vez: un reintento (replayed) ya avisó.
                    if (!result.replayed) result.transactionId?.let { Notices.paymentRecorded(applicationContext, payment, it) }
                }
                is IngestResult.Rejected -> queue.update(payment.id) {
                    it.copy(state = PaymentState.REVIEW, duplicate = result.code == "duplicate", message = result.message.ifBlank { "El servidor lo rechazó." })
                }
                is IngestResult.Unauthorized -> {
                    // Con un token inválido no tiene sentido seguir probando: se deja pendiente y se avisa en la pantalla.
                    queue.update(payment.id) { it.copy(message = result.message) }
                    return Result.failure()
                }
                is IngestResult.Retry -> { queue.update(payment.id) { it.copy(message = result.message) }; retry = true }
            }
        }
        // Movimientos creados a mano sin conexión: se envían con su propia clave de idempotencia.
        val offline = OfflineTxQueue.get(applicationContext)
        val tx = app.contabot.android.data.Api(server, token)
        for (item in offline.pending()) {
            when (val outcome = OfflineRules.outcome(tx.save(item.draft, item.id))) {
                is OfflineRules.Outcome.Sent -> offline.remove(item.id)
                is OfflineRules.Outcome.Rejected -> offline.update(item.id) { it.copy(rejected = true, message = outcome.message) }
                is OfflineRules.Outcome.Retry -> { offline.update(item.id) { it.copy(message = outcome.message) }; retry = true }
                is OfflineRules.Outcome.Stop -> { offline.update(item.id) { it.copy(message = outcome.message) }; return Result.failure() }
            }
        }
        return if (retry) Result.retry() else Result.success()
    }

    companion object {
        /**
         * Intenta enviar ya. REPLACE (no APPEND): si había un reintento esperando su turno de espera creciente, este
         * lo sustituye y se prueba ahora (por una notificación nueva, al abrir la app o al volver la red). Enviar dos
         * veces el mismo pago es inocuo: la clave de idempotencia hace que el servidor lo cuente una sola vez.
         */
        fun enqueue(context: Context) {
            val request = OneTimeWorkRequestBuilder<SyncWorker>()
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork("contabot-sync", ExistingWorkPolicy.REPLACE, request)
        }

        /** Red de seguridad: cada 15 minutos (el mínimo de Android) revisa si quedó algo pendiente, aunque la espera creciente sea larga. */
        fun schedulePeriodic(context: Context) {
            val request = PeriodicWorkRequestBuilder<SyncWorker>(15, TimeUnit.MINUTES).build()
            WorkManager.getInstance(context).enqueueUniquePeriodicWork("contabot-sync-periodic", ExistingPeriodicWorkPolicy.KEEP, request)
        }
    }
}
