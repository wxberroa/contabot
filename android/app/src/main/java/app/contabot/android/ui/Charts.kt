package app.contabot.android.ui

import androidx.compose.foundation.Canvas
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.wrapContentWidth
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.background
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.geometry.CornerRadius
import androidx.compose.ui.geometry.Offset
import androidx.compose.ui.geometry.Size
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.graphics.Path
import androidx.compose.ui.graphics.StrokeCap
import androidx.compose.ui.graphics.StrokeJoin
import androidx.compose.ui.graphics.drawscope.Stroke
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import app.contabot.android.data.Fmt
import app.contabot.android.data.MonthPoint
import java.math.BigDecimal

/** Ingresos (acento) frente a gastos (rojo) por mes, en barras agrupadas y con el mes debajo (`ColumnChart`). */
@Composable
fun ColumnChart(points: List<MonthPoint>, modifier: Modifier = Modifier, daily: Boolean = false) {
    val c = CTheme.c
    val max = points.maxOfOrNull { maxOf(it.income, it.expenses) }?.toFloat()?.coerceAtLeast(1f) ?: 1f
    Column(modifier.fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(8.dp)) {
        Canvas(Modifier.fillMaxWidth().height(128.dp)) {
            if (points.isEmpty()) return@Canvas
            val slot = size.width / points.size
            val bar = (slot * 0.28f).coerceAtMost(18.dp.toPx())
            val gap = 3.dp.toPx()
            drawLine(c.line2, Offset(0f, size.height), Offset(size.width, size.height), 1.dp.toPx())
            points.forEachIndexed { i, p ->
                val cx = slot * i + slot / 2
                val a = (p.income.toFloat() / max) * (size.height - 6.dp.toPx())
                val b = (p.expenses.toFloat() / max) * (size.height - 6.dp.toPx())
                val alpha = if (p.inProgress) 0.55f else 1f
                drawRoundRect(c.acc.copy(alpha = alpha), Offset(cx - bar - gap / 2, size.height - a), Size(bar, a.coerceAtLeast(1f)), CornerRadius(4.dp.toPx()))
                drawRoundRect(c.neg.copy(alpha = alpha), Offset(cx + gap / 2, size.height - b), Size(bar, b.coerceAtLeast(1f)), CornerRadius(4.dp.toPx()))
            }
        }
        Row(Modifier.fillMaxWidth()) {
            points.forEachIndexed { i, p ->
                Box(Modifier.weight(1f), contentAlignment = Alignment.Center) {
                    val label = if (daily) Fmt.dayLabel(p.month, i, points.size) else Fmt.monthShort(p.month)
                    T(label, Type.meta, if (p.inProgress) c.t2 else c.t3, Modifier.wrapContentWidth(unbounded = true), align = TextAlign.Center, maxLines = 1)
                }
            }
        }
        Row(horizontalArrangement = Arrangement.spacedBy(16.dp), verticalAlignment = Alignment.CenterVertically) {
            Legend("Ingresos", c.acc); Legend("Gastos", c.neg)
        }
    }
}

@Composable
private fun Legend(text: String, color: Color) {
    Row(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalAlignment = Alignment.CenterVertically) {
        Dot(color); T(text, Type.meta, CTheme.c.t2)
    }
}

/** Línea del patrimonio mes a mes, con el último punto marcado. */
@Composable
fun NetWorthLine(points: List<MonthPoint>, modifier: Modifier = Modifier) {
    val c = CTheme.c
    Canvas(modifier.fillMaxWidth().height(72.dp)) {
        if (points.size < 2) return@Canvas
        val values = points.map { it.netWorth.toFloat() }
        val lo = values.min(); val hi = values.max()
        val range = (hi - lo).takeIf { it > 0f } ?: 1f
        val pad = 8.dp.toPx()
        fun x(i: Int) = pad + (size.width - 2 * pad) * i / (points.size - 1)
        fun y(v: Float) = pad + (size.height - 2 * pad) * (1f - (v - lo) / range)
        val path = Path().apply {
            values.forEachIndexed { i, v -> if (i == 0) moveTo(x(i), y(v)) else lineTo(x(i), y(v)) }
        }
        drawPath(path, c.acc, style = Stroke(2.dp.toPx(), cap = StrokeCap.Round, join = StrokeJoin.Round))
        drawCircle(c.acc, 4.dp.toPx(), Offset(x(values.lastIndex), y(values.last())))
        drawCircle(c.bg1, 1.8.dp.toPx(), Offset(x(values.lastIndex), y(values.last())))
    }
}

/** Fila de categoría: nombre, barra proporcional al mayor y el importe (`.cb`). */
@Composable
fun BarRow(label: String, amount: BigDecimal, max: BigDecimal, text: String, modifier: Modifier = Modifier, sub: String? = null) {
    val c = CTheme.c
    val fraction = if (max.signum() <= 0) 0f else (amount.toFloat() / max.toFloat()).coerceIn(0f, 1f)
    Column(modifier.fillMaxWidth().padding(vertical = 6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                T(label, Type.body, c.t1, maxLines = 1)
                if (sub != null) T(sub, Type.meta, c.t3, maxLines = 1)
            }
            Money(text, Type.bodyStrong, c.t1)
        }
        Box(Modifier.fillMaxWidth().height(4.dp).clip(RoundedCornerShape(2.dp)).background(c.bg2)) {
            Box(Modifier.fillMaxWidth(fraction).height(4.dp).clip(RoundedCornerShape(2.dp)).background(c.acc.copy(alpha = 0.85f)))
        }
    }
}
