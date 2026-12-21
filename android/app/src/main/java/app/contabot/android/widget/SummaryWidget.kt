package app.contabot.android.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.widget.RemoteViews
import androidx.work.ExistingPeriodicWorkPolicy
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
import java.text.DateFormat
import java.util.Date
import java.util.concurrent.TimeUnit

/** Widget de pantalla de inicio: patrimonio y gasto del mes, con un botón para registrar un movimiento. */
class SummaryWidget : AppWidgetProvider() {

    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        ids.forEach { manager.updateAppWidget(it, render(context)) }
    }

    override fun onEnabled(context: Context) = schedule(context)

    override fun onDisabled(context: Context) {
        WorkManager.getInstance(context).cancelUniqueWork(WORK)
    }

    companion object {
        private const val WORK = "contabot-widget"

        /** Cada 30 minutos (Android no permite menos de 15); además se refresca cada vez que la app carga el resumen. */
        fun schedule(context: Context) {
            val request = PeriodicWorkRequestBuilder<WidgetWorker>(30, TimeUnit.MINUTES).build()
            WorkManager.getInstance(context).enqueueUniquePeriodicWork(WORK, ExistingPeriodicWorkPolicy.KEEP, request)
        }

        /** Redibuja todos los widgets puestos con lo último guardado. */
        fun refresh(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, SummaryWidget::class.java))
            if (ids.isNotEmpty()) ids.forEach { manager.updateAppWidget(it, render(context)) }
        }

        fun render(context: Context): RemoteViews {
            val store = SecureStore(context)
            val snapshot = WidgetSnapshot.decode(store.widgetSnapshot)
            val content = WidgetContent.of(snapshot, store.hideBalances, store.pinEnabled)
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

/** Pide el resumen al servidor, lo guarda y redibuja el widget. Sin red conserva lo último que se supo. */
class WidgetWorker(context: Context, params: WorkerParameters) : Worker(context, params) {
    override fun doWork(): Result {
        val store = SecureStore(applicationContext)
        val server = store.server ?: return Result.success()
        val token = store.token ?: return Result.success()
        return when (val r = Api(server, token).summary()) {
            is Call.Ok -> { store.widgetSnapshot = WidgetSnapshot.of(r.value, System.currentTimeMillis()).encode(); SummaryWidget.refresh(applicationContext); Result.success() }
            is Call.Failed -> if (r.offline) Result.retry() else Result.success()
            else -> Result.success()
        }
    }
}
