package app.contabot.android

import app.contabot.android.i18n.Tr
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import androidx.core.app.NotificationCompat
import androidx.work.Data
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.Worker
import androidx.work.WorkerParameters
import java.util.concurrent.TimeUnit

/** Un aviso del servidor tal como llega por SignalR (los nombres son los del JSON; Gson los lee por reflexión). */
data class LiveNotice(val id: Long = 0, val title: String = "", val body: String = "", val route: String? = null)

/** A dónde lleva un aviso dentro de la app. Viene del servidor («budgets», «account/{id}») o de la propia app («tx/{id}»). */
sealed interface Route {
    data object Home : Route
    /** Abre el formulario de un movimiento nuevo (el botón «＋» del widget). */
    data object New : Route
    data class Account(val id: String) : Route
    data class Transaction(val id: String) : Route

    companion object {
        /** Rutas que no se conocen (un servidor más nuevo que la app) llevan al resumen: nunca fallan. */
        fun parse(raw: String?): Route {
            val parts = raw?.trim()?.split('/', limit = 2) ?: return Home
            val id = parts.getOrNull(1)?.takeIf { it.isNotBlank() }
            return when {
                parts[0] == "new" -> New
                parts[0] == "account" && id != null -> Account(id)
                parts[0] == "tx" && id != null -> Transaction(id)
                else -> Home
            }
        }
    }
}

/** Notificaciones de Android de la app: avisos del servidor y pagos registrados, con sus acciones. */
object Notices {
    const val EXTRA_ROUTE = "route"
    private const val CHANNEL = "avisos"
    private const val SNOOZE_HOURS = 1L

    fun channel(context: Context) {
        val manager = context.getSystemService(NotificationManager::class.java)
        if (manager.getNotificationChannel(CHANNEL) != null) return
        manager.createNotificationChannel(NotificationChannel(CHANNEL, Tr.t("Presupuestos y pagos"), NotificationManager.IMPORTANCE_DEFAULT).apply {
            description = Tr.t("Avisa cuando un presupuesto llega al 80 % o al 100 % y antes de que venza un pago.")
        })
    }

    /** Aviso que llega del servidor. Se puede posponer una hora; tocarlo abre la pantalla que indica su ruta. */
    fun show(context: Context, notice: LiveNotice) {
        if (!AlertsWorker.canNotify(context)) return
        channel(context)
        val id = (notice.id % Int.MAX_VALUE).toInt()
        val builder = base(context, id, notice.title.removePrefix("Contabot: ").replaceFirstChar(Char::uppercase), notice.body, notice.route)
        builder.addAction(0, Tr.t("Posponer 1 h"), snoozeIntent(context, id, notice))
        context.getSystemService(NotificationManager::class.java).notify(id, builder.build())
    }

    /** Un pago leído de una notificación ya está en Contabot: un toque para revisarlo o ponerle categoría. */
    fun paymentRecorded(context: Context, payment: QueuedPayment, transactionId: String) {
        if (!AlertsWorker.canNotify(context) || !SecureStore(context).paymentNotices) return
        channel(context)
        val id = 5000 + (transactionId.hashCode() and 0xFFFF)
        val sign = Tr.t(if (payment.isIncome) "Ingreso registrado" else "Pago registrado")
        val amount = "${payment.amount.stripTrailingZeros().toPlainString()} ${payment.currency ?: ""}".trim()
        val route = "tx/$transactionId"
        val builder = base(context, id, sign, "$amount · ${payment.merchant}".trim(' ', '·'), route)
        builder.addAction(0, Tr.t("Categorizar"), open(context, id + 1, route))
        context.getSystemService(NotificationManager::class.java).notify(id, builder.build())
    }

    private fun base(context: Context, id: Int, title: String, text: String, route: String?) =
        NotificationCompat.Builder(context, CHANNEL)
            .setSmallIcon(R.drawable.ic_stat_contabot)
            .setContentTitle(title).setContentText(text.lineSequence().firstOrNull().orEmpty())
            .setStyle(NotificationCompat.BigTextStyle().bigText(text))
            .setContentIntent(open(context, id, route)).setAutoCancel(true)

    private fun open(context: Context, requestCode: Int, route: String?): PendingIntent =
        PendingIntent.getActivity(
            context, requestCode,
            Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP).putExtra(EXTRA_ROUTE, route),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

    private fun snoozeIntent(context: Context, id: Int, notice: LiveNotice): PendingIntent =
        PendingIntent.getBroadcast(
            context, id,
            Intent(context, SnoozeReceiver::class.java)
                .putExtra("id", notice.id).putExtra("title", notice.title).putExtra("body", notice.body).putExtra("route", notice.route),
            PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
        )

    fun snooze(context: Context, notice: LiveNotice) {
        context.getSystemService(NotificationManager::class.java).cancel((notice.id % Int.MAX_VALUE).toInt())
        val data = Data.Builder().putLong("id", notice.id).putString("title", notice.title).putString("body", notice.body).putString("route", notice.route).build()
        WorkManager.getInstance(context).enqueue(OneTimeWorkRequestBuilder<SnoozedNoticeWorker>().setInitialDelay(SNOOZE_HOURS, TimeUnit.HOURS).setInputData(data).build())
    }
}

/** «Posponer»: quita el aviso y lo vuelve a mostrar dentro de una hora. */
class SnoozeReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        Notices.snooze(
            context,
            LiveNotice(intent.getLongExtra("id", 0), intent.getStringExtra("title").orEmpty(), intent.getStringExtra("body").orEmpty(), intent.getStringExtra("route")),
        )
    }
}

class SnoozedNoticeWorker(context: Context, params: WorkerParameters) : Worker(context, params) {
    override fun doWork(): Result {
        Notices.show(
            applicationContext,
            LiveNotice(inputData.getLong("id", 0), inputData.getString("title").orEmpty(), inputData.getString("body").orEmpty(), inputData.getString("route")),
        )
        return Result.success()
    }
}
