package app.contabot.android.widget

import android.app.PendingIntent
import android.appwidget.AppWidgetManager
import android.appwidget.AppWidgetProvider
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.graphics.Bitmap
import android.graphics.Canvas
import android.graphics.Color
import android.graphics.Paint
import android.graphics.RectF
import android.widget.RemoteViews
import app.contabot.android.MainActivity
import app.contabot.android.R
import app.contabot.android.SecureStore
import app.contabot.android.data.Fmt
import app.contabot.android.i18n.Tr
import java.time.format.DateTimeFormatter

/** Widget de pantalla de inicio: gráfica de ingresos y gastos de los últimos 7 días. */
class WeekChartWidget : AppWidgetProvider() {

    override fun onUpdate(context: Context, manager: AppWidgetManager, ids: IntArray) {
        ids.forEach { manager.updateAppWidget(it, render(context)) }
        // Recién puesto y sin datos guardados: pide los datos ya, sin esperar al turno de 30 minutos.
        if (SecureStore(context).weekSnapshot == null) SummaryWidget.refreshNow(context)
    }

    override fun onEnabled(context: Context) = SummaryWidget.schedule(context)

    override fun onDisabled(context: Context) = SummaryWidget.cancelIfUnused(context)

    companion object {
        private const val INCOME = 0xFF5EEAD4.toInt()
        private const val EXPENSE = 0xFFF87171.toInt()
        private const val MUTED = 0xFFA0A8B1.toInt()

        fun refresh(context: Context) {
            val manager = AppWidgetManager.getInstance(context)
            val ids = manager.getAppWidgetIds(ComponentName(context, WeekChartWidget::class.java))
            ids.forEach { manager.updateAppWidget(it, render(context)) }
        }

        fun render(context: Context): RemoteViews {
            val store = SecureStore(context)
            val flow = WeekFlow.decode(store.weekSnapshot)
            val views = RemoteViews(context.packageName, R.layout.widget_week)

            views.setTextViewText(R.id.week_title, Tr.t("Ingresos y gastos · 7 días"))
            if (!store.isConnected || flow == null) {
                views.setTextViewText(R.id.week_income, if (store.isConnected) Tr.t("Sin datos todavía") else Tr.t("Vincula la app"))
                views.setTextViewText(R.id.week_expense, "")
                views.setImageViewBitmap(R.id.week_chart, Bitmap.createBitmap(1, 1, Bitmap.Config.ARGB_8888))
            } else {
                val hidden = store.hideBalances
                views.setTextViewText(R.id.week_income, Tr.f("Ingresos: {0}", if (hidden) WidgetContent.HIDDEN else Fmt.money(flow.income, flow.currency)))
                views.setTextViewText(R.id.week_expense, Tr.f("Gastos: {0}", if (hidden) WidgetContent.HIDDEN else Fmt.money(flow.expense, flow.currency)))
                views.setImageViewBitmap(R.id.week_chart, draw(flow, 720, 260))
            }
            views.setOnClickPendingIntent(R.id.week_root, PendingIntent.getActivity(
                context, 2,
                Intent(context, MainActivity::class.java).addFlags(Intent.FLAG_ACTIVITY_SINGLE_TOP or Intent.FLAG_ACTIVITY_CLEAR_TOP),
                PendingIntent.FLAG_UPDATE_CURRENT or PendingIntent.FLAG_IMMUTABLE,
            ))
            return views
        }

        /** Barras agrupadas por día: ingresos en turquesa y gastos en coral, con la inicial del día debajo. */
        internal fun draw(flow: WeekFlow, width: Int, height: Int): Bitmap {
            val bmp = Bitmap.createBitmap(width, height, Bitmap.Config.ARGB_8888)
            val canvas = Canvas(bmp)
            val label = Paint(Paint.ANTI_ALIAS_FLAG).apply { color = MUTED; textSize = height * 0.11f; textAlign = Paint.Align.CENTER }
            val axis = Paint().apply { color = Color.argb(48, 255, 255, 255); strokeWidth = 2f }
            val bar = Paint(Paint.ANTI_ALIAS_FLAG)

            val footer = height * 0.18f
            val base = height - footer
            val top = height * 0.04f
            val max = flow.days.maxOf { maxOf(it.income, it.expense) }.toFloat().takeIf { it > 0f } ?: 1f
            val slot = width / flow.days.size.toFloat()
            val barW = slot * 0.3f
            val fmt = DateTimeFormatter.ofPattern("EEEEE", Tr.locale)

            canvas.drawLine(0f, base, width.toFloat(), base, axis)
            flow.days.forEachIndexed { i, d ->
                val cx = slot * i + slot / 2
                listOf(d.income.toFloat() to INCOME to (cx - barW - 2f), d.expense.toFloat() to EXPENSE to (cx + 2f)).forEach { (pair, left) ->
                    val (value, color) = pair
                    if (value > 0f) {
                        bar.color = color
                        val h = maxOf((base - top) * value / max, 6f)
                        canvas.drawRoundRect(RectF(left, base - h, left + barW, base), 6f, 6f, bar)
                    }
                }
                canvas.drawText(d.date.format(fmt).uppercase(), cx, height - footer * 0.25f, label)
            }
            return bmp
        }
    }
}
