package app.contabot.android

import android.content.Context
import androidx.work.BackoffPolicy
import androidx.work.ExistingWorkPolicy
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
                is IngestResult.Done -> queue.update(payment.id) { it.copy(state = PaymentState.SENT, message = null) }
                is IngestResult.Rejected -> queue.update(payment.id) {
                    it.copy(state = PaymentState.REVIEW, message = result.message.ifBlank { "El servidor lo rechazó." })
                }
                is IngestResult.Unauthorized -> {
                    // Con un token inválido no tiene sentido seguir probando: se deja pendiente y se avisa en la pantalla.
                    queue.update(payment.id) { it.copy(message = result.message) }
                    return Result.failure()
                }
                is IngestResult.Retry -> { queue.update(payment.id) { it.copy(message = result.message) }; retry = true }
            }
        }
        return if (retry) Result.retry() else Result.success()
    }

    companion object {
        fun enqueue(context: Context) {
            val request = OneTimeWorkRequestBuilder<SyncWorker>()
                .setBackoffCriteria(BackoffPolicy.EXPONENTIAL, 30, TimeUnit.SECONDS)
                .build()
            WorkManager.getInstance(context).enqueueUniqueWork("contabot-sync", ExistingWorkPolicy.APPEND_OR_REPLACE, request)
        }
    }
}
