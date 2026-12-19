package app.contabot.android

import app.contabot.android.i18n.Tr
import android.Manifest
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.content.Context
import android.content.Intent
import android.content.pm.PackageManager
import android.os.Build
import androidx.core.app.NotificationCompat
import androidx.core.content.ContextCompat
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.Worker
import androidx.work.WorkerParameters
import app.contabot.android.data.Api
import app.contabot.android.data.Budgets
import app.contabot.android.data.Call
import app.contabot.android.data.Fmt
import java.time.LocalDate
import java.time.LocalTime
import java.util.concurrent.TimeUnit

/**
 * Avisos propios del móvil (presupuestos y pagos próximos), cada hora, mientras el ajuste esté activado.
 * Es aparte de los avisos que el servidor envía por Telegram, ntfy…: este los saca como notificación de Android.
 * Solo de 8:00 a 21:00 y sin repetir (ver [AlertLog]).
 */
class AlertsWorker(context: Context, params: WorkerParameters) : Worker(context, params) {

    override fun doWork(): Result {
        val ctx = applicationContext
        val store = SecureStore(ctx)
        val server = store.server
        val token = store.token
        if (!store.alertsEnabled || server == null || token == null || !canNotify(ctx)) return Result.success()
        if (LocalTime.now().hour !in FROM_HOUR until TO_HOUR) return Result.success()

        val api = Api(server, token)
        (api.currencies() as? Call.Ok)?.let { Fmt.load(it.value) }

        // Un presupuesto es de una moneda: se piden los de cada moneda con cuentas.
        val currencies = (api.summary() as? Call.Ok)?.value?.currencies?.takeIf { it.isNotEmpty() } ?: listOf("")
        val budgets = currencies.mapNotNull { code -> (api.budgets(currency = code.ifEmpty { null }) as? Call.Ok<*>)?.value as? Budgets }
        val upcoming = (api.upcoming(days = 4) as? Call.Ok)?.value
        if (budgets.isEmpty() && upcoming == null) return Result.success() // sin conexión: la próxima hora se vuelve a intentar

        val log = AlertLog(ctx)
        val plan = Alerts.plan(budgets, upcoming, LocalDate.now(), log.seen())
        if (plan.isEmpty) return Result.success()

        channel(ctx)
        if (plan.budgets.isNotEmpty()) post(ctx, ID_BUDGETS, if (plan.budgets.any { it.key.endsWith(":100") }) Tr.t("Presupuesto alcanzado") else Tr.t("Presupuesto casi agotado"), plan.budgets.map { it.text })
        if (plan.payments.isNotEmpty()) post(ctx, ID_PAYMENTS, if (plan.payments.any { it.urgent }) Tr.t("Tienes pagos que atender") else Tr.t("Próximos pagos"), plan.payments.map { it.text })
        log.mark(plan.keys)
        return Result.success()
    }

    companion object {
        private const val CHANNEL = "avisos"
        private const val ID_BUDGETS = 4101
        private const val ID_PAYMENTS = 4102
        private const val FROM_HOUR = 8
        private const val TO_HOUR = 21

        fun canNotify(context: Context) =
            Build.VERSION.SDK_INT < 33 || ContextCompat.checkSelfPermission(context, Manifest.permission.POST_NOTIFICATIONS) == PackageManager.PERMISSION_GRANTED

        /** Activa o desactiva la revisión periódica según el ajuste. */
        fun sync(context: Context, enabled: Boolean) {
            val wm = WorkManager.getInstance(context)
            if (!enabled) { wm.cancelUniqueWork("contabot-alerts"); return }
            val request = PeriodicWorkRequestBuilder<AlertsWorker>(1, TimeUnit.HOURS).build()
            wm.enqueueUniquePeriodicWork("contabot-alerts", ExistingPeriodicWorkPolicy.KEEP, request)
        }

        private fun channel(context: Context) {
            if (Build.VERSION.SDK_INT < 26) return
            val manager = context.getSystemService(NotificationManager::class.java)
            if (manager.getNotificationChannel(CHANNEL) != null) return
            manager.createNotificationChannel(NotificationChannel(CHANNEL, Tr.t("Presupuestos y pagos"), NotificationManager.IMPORTANCE_DEFAULT).apply {
                description = Tr.t("Avisa cuando un presupuesto llega al 80 % o al 100 % y antes de que venza un pago.")
            })
        }

        private fun post(context: Context, id: Int, title: String, lines: List<String>) {
            val open = PendingIntent.getActivity(context, id, Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP),
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
            val style = NotificationCompat.InboxStyle().also { s -> lines.forEach(s::addLine); s.setBigContentTitle(title) }
            val notification = NotificationCompat.Builder(context, CHANNEL)
                .setSmallIcon(R.drawable.ic_stat_contabot)
                .setContentTitle(title).setContentText(lines.first()).setStyle(style)
                .setContentIntent(open).setAutoCancel(true).setOnlyAlertOnce(true)
                .build()
            context.getSystemService(NotificationManager::class.java).notify(id, notification)
        }
    }
}

/** Avisos ya mostrados, para no repetirlos. Se olvidan a los 45 días (ya no pueden volver a ocurrir: la clave lleva el mes o la fecha). */
class AlertLog(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("contabot_alerts", Context.MODE_PRIVATE)

    fun seen(): Set<String> {
        val limit = LocalDate.now().toEpochDay() - KEEP_DAYS
        val old = prefs.all.filter { (it.value as? Long ?: 0L) < limit }.keys
        if (old.isNotEmpty()) prefs.edit().apply { old.forEach(::remove) }.apply()
        return prefs.all.keys
    }

    fun mark(keys: List<String>) {
        val today = LocalDate.now().toEpochDay()
        prefs.edit().apply { keys.forEach { putLong(it, today) } }.apply()
    }

    fun clear() = prefs.edit().clear().apply()

    private companion object { const val KEEP_DAYS = 45 }
}
