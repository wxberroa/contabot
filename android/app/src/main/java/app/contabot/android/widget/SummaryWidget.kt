package app.contabot.android.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.widget.RemoteViews
import androidx.work.ExistingPeriodicWorkPolicy
import androidx.work.ExistingWorkPolicy
import androidx.work.OneTimeWorkRequestBuilder
import androidx.work.PeriodicWorkRequestBuilder
import androidx.work.WorkManager
import androidx.work.Worker
import androidx.work.WorkerParameters
import app.contabot.android.MainActivity
import app.contabot.android.Notices
import app.contabot.android.R
import app.contabot.android.SecureStore
import app.contabot.android.data.Api
import app.contabot.android.data.Call
import app.contabot.android.i18n.Tr
import app.contabot.android.widget.WeekFlow
import java.text.DateFormat
import java.time.LocalDate
import java.util.Date
import java.util.concurrent.TimeUnit

/** Widget de pantalla de inicio: patrimonio y gasto del mes, con un botón para registrar un movimiento. */
class SummaryWidget : AppWidgetProvider() {

    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        ids.forEach { manager.updateAppWidget(it, render(context)) }
    }

    override fun onEnabled(context: Context) = schedule(context)

    override fun onDisabled(context: Context) = cancelIfUnused(context)

    companion object {
        private const val WORK = "contabot-widget"

        /** Cada 30 minutos (Android no permite menos de 15); además se refresca cada vez que la app carga el resumen. */
        fun schedule(context: Context) {
            val request = PeriodicWorkRequestBuilder<WidgetWorker>(30, TimeUnit.MINUTES).build()
            WorkManager.getInstance(context).enqueueUniquePeriodicWork(WORK, ExistingPeriodicWorkPolicy.KEEP, request)
        }

        /** Pide los datos ahora mismo (por ejemplo, al poner un widget nuevo). */
        fun refreshNow(context: Context) {
            WorkManager.getInstance(context).enqueueUniqueWork("$WORK-now", ExistingWorkPolicy.REPLACE, OneTimeWorkRequestBuilder<WidgetWorker>().build())
        }

        /** El trabajo periódico lo comparten los dos widgets: solo se cancela cuando no queda ninguno puesto. */
        fun cancelIfUnused(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val left = listOf(SummaryWidget::class.java, WeekChartWidget::class.java)
                .sumOf { manager.getAppWidgetIds(ComponentName(context, it)).size }
            if (left == 0) WorkManager.getInstance(context).cancelUniqueWork(WORK)
        }

        /** Redibuja todos los widgets puestos con lo último guardado. */
        fun refresh(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, SummaryWidget::class.java))
            if (ids.isNotEmpty()) ids.forEach { manager.updateAppWidget(it, render(context)) }
            WeekChartWidget.refresh(context)
        }

        fun render(context: Context): RemoteViews {
            val store = SecureStore(context)
            val snapshot = WidgetSnapshot.decode(store.widgetSnapshot)
            val content = WidgetContent.of(snapshot, store.hideBalances)
            val views = RemoteViews(context.packageName, R.layout.widget_summary)

            views.setTextViewText(R.id.widget_title, Tr.t("Patrimonio"))
            views.setTextViewText(R.id.widget_net, if (store.isConnected) content.netWorth else Tr.t("Vincula la app"))
            views.setTextViewText(R.id.widget_spent, if (store.isConnected && !content.empty) Tr.f("Gastado este mes: {0}", content.spent) else "")
            views.setTextViewText(R.id.widget_updated, snapshot?.let { DateFormat.getTimeInstance(DateFormat.SHORT).format(Date(it.updatedAt)) } ?: "")
            views.setTextViewText(R.id.widget_add, "＋")

            views.setOnClickPendingIntent(R.id.widget_root, open(context, null, 0))
            views.setOnClickPendingIntent(R.id.widget_add, open(context, "new", 1))
            return views
        }

        private fun open(context: Context, route: String?, code: Int): PendingIntent {
            val intent = Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP)
            route?.let { intent.putExtra(Notices.EXTRA_ROUTE, it) }
            return PendingIntent.getActivity(context, code, intent, PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE)
        }
    }
}

/** Pide al servidor el resumen y los últimos 7 días, los guarda y redibuja los widgets. Sin red conserva lo último que se supo. */
class WidgetWorker(context: Context, params: WorkerParameters) : Worker(context, params) {
    override fun doWork(): Result {
        val store = SecureStore(applicationContext)
        val server = store.server ?: return Result.success()
        val token = store.token ?: return Result.success()
        val api = Api(server, token)
        val now = System.currentTimeMillis()

        val summary = when (val r = api.summary()) {
            is Call.Ok -> r.value.also { store.widgetSnapshot = WidgetSnapshot.of(it, now).encode() }
            is Call.Failed -> return if (r.offline) Result.retry() else Result.success()
            else -> return Result.success()
        }

        // La gráfica usa la moneda del resumen. Si el token no lee movimientos, se queda con lo último que había.
        val today = LocalDate.now()
        when (val r = api.transactions(from = today.minusDays(WeekFlow.DAYS - 1L), to = today, take = 500)) {
            is Call.Ok -> store.weekSnapshot = WeekFlow.of(r.value, today, summary.currency, now).encode()
            is Call.Failed -> if (r.offline) return Result.retry()
            else -> Unit
        }
        SummaryWidget.refresh(applicationContext)
        return Result.success()
    }
}
