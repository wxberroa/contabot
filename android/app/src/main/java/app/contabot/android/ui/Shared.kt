package app.contabot.android.ui

import app.contabot.android.i18n.Tr
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.Spacer
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Brush
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.text.font.FontWeight
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.contabot.android.data.Account
import app.contabot.android.data.Fmt
import app.contabot.android.data.Tx
import app.contabot.android.data.TxType
import java.math.BigDecimal

/** Cabecera de pantalla: marca o atrás, título de página (22/600) y acciones a la derecha. */
@Composable
fun TopBar(title: String, modifier: Modifier = Modifier, sub: String? = null, onBack: (() -> Unit)? = null, actions: @Composable () -> Unit = {}) {
    Row(modifier.fillMaxWidth().heightIn(min = 56.dp).padding(start = if (onBack != null) 8.dp else 20.dp, end = 8.dp), verticalAlignment = Alignment.CenterVertically) {
        if (onBack != null) IconAction("back", "Atrás", onBack, tint = CTheme.c.t1)
        Column(Modifier.weight(1f)) {
            T(title, Type.page, maxLines = 1)
            if (sub != null) T(sub, Type.meta, CTheme.c.t3, maxLines = 1)
        }
        actions()
    }
}

private val cardBrushes = listOf(
    listOf(Color(0xFF0E5B52), Color(0xFF0C4350), Color(0xFF14305A)),
    listOf(Color(0xFF3E2C86), Color(0xFF231E5C), Color(0xFF15133A)),
    listOf(Color(0xFF34404F), Color(0xFF1D2530), Color(0xFF11161D)),
    listOf(Color(0xFF7B2F4B), Color(0xFF471A38), Color(0xFF270E22)),
    listOf(Color(0xFF8C5A14), Color(0xFF53350E), Color(0xFF2E1D08)),
)

/** Una de cinco gamas, estable por tarjeta (misma regla que la web: último byte del id módulo 5). */
private fun variant(id: String) = (id.takeLast(2).toIntOrNull(16) ?: 0) % 5

/** Tarjeta de crédito: entidad, deuda, nombre, últimos dígitos y uso del límite (`CardVisual.razor`). */
@Composable
fun CardVisual(account: Account, modifier: Modifier = Modifier, onClick: (() -> Unit)? = null) {
    val debt = account.balance.negate().max(BigDecimal.ZERO)
    val shape = RoundedCornerShape(16.dp)
    val base = modifier.clip(shape).background(Brush.linearGradient(cardBrushes[variant(account.id)]))
        .border(1.dp, Color.White.copy(alpha = 0.14f), shape)
    Box(if (onClick != null) base.pressable(onClick) else base) {
        // Brillo suave arriba a la derecha.
        Box(Modifier.matchParentSize().background(Brush.radialGradient(listOf(Color.White.copy(alpha = 0.2f), Color.Transparent), center = androidx.compose.ui.geometry.Offset(1200f, 0f), radius = 620f)))
        Column(Modifier.padding(16.dp).fillMaxWidth(), verticalArrangement = Arrangement.spacedBy(14.dp)) {
            Row(verticalAlignment = Alignment.CenterVertically) {
                T(account.institution ?: Tr.t("Tarjeta de crédito"), Type.bodyStrong.copy(fontWeight = FontWeight(600)), Color.White, Modifier.weight(1f), 1)
                Ico("card", Color.White, 22.dp)
            }
            Column(verticalArrangement = Arrangement.spacedBy(2.dp)) {
                T("DEUDA", Type.label.copy(fontSize = 10.5.sp), Color.White.copy(alpha = 0.7f))
                Money(Fmt.money(debt, account.currency), Type.hero.copy(fontSize = 26.sp), Color.White)
            }
            Row(verticalAlignment = Alignment.Bottom) {
                T(account.name, Type.body.copy(fontSize = 13.sp), Color.White.copy(alpha = 0.92f), Modifier.weight(1f), 1)
                account.last4?.let { Money("•••• $it", Type.body.copy(fontSize = 13.sp), Color.White.copy(alpha = 0.8f)) }
            }
            account.usedPercent?.let { pct ->
                Box(Modifier.fillMaxWidth().height(4.dp).background(Color.White.copy(alpha = 0.16f))) {
                    Box(Modifier.fillMaxWidth(pct.coerceIn(0, 100) / 100f).height(4.dp).background(Color.White.copy(alpha = 0.85f)))
                }
            }
        }
    }
}

/** Fila de cuenta (`AccountList`): nombre + línea secundaria, importe a la derecha y barra de uso en tarjetas. */
@Composable
fun AccountRow(a: Account, modifier: Modifier = Modifier, onClick: () -> Unit) {
    val c = CTheme.c
    Column(modifier.fillMaxWidth().heightIn(min = 56.dp).pressable(onClick).padding(horizontal = 20.dp, vertical = 10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            Column(Modifier.weight(1f)) {
                T(a.name, Type.bodyStrong, if (a.isActive) c.t1 else c.t3, maxLines = 1)
                val sub = listOfNotNull(a.institution, Fmt.kind(a.kind), a.last4?.let { "•••• $it" }).joinToString(" · ")
                T(sub, Type.meta, c.t3, maxLines = 1)
            }
            Spacer(Modifier.width(12.dp))
            Column(horizontalAlignment = Alignment.End) {
                Money(Fmt.money(a.balance, a.currency), Type.bodyStrong, if (a.balance.signum() < 0) c.neg else c.t1)
                a.usedPercent?.let { Pill(Tr.f("{0}% usado", it), if (it > 80) Tone.Warn else Tone.Neutral) }
                if (a.kind in setOf("Loan", "Mortgage") && a.termMonths != null) Pill(Tr.f("{0} cuotas", a.termMonths))
            }
        }
        a.usedPercent?.let { Usage(it, Modifier.padding(top = 8.dp)) }
    }
}

/** Fila de movimiento de dos líneas (la lista móvil de la web): comercio y detalle a la izquierda, importe a la derecha. */
@Composable
fun TxRow(t: Tx, modifier: Modifier = Modifier, showDate: Boolean = false, onClick: (() -> Unit)? = null) {
    val c = CTheme.c
    val color = when (t.type) { TxType.Income -> c.acc; TxType.Expense -> c.t1; TxType.Transfer -> c.t2 }
    val text = when (t.type) {
        TxType.Income -> Fmt.signed(t.amount, t.currency, true)
        TxType.Expense -> Fmt.signed(t.amount, t.currency, false)
        TxType.Transfer -> Fmt.money(t.amount, t.currency)
    }
    val title = t.description.ifBlank { t.counterparty }
    val account = when (t.type) { TxType.Income -> t.destinationName; else -> t.sourceName }
    Row(
        modifier.fillMaxWidth().heightIn(min = 56.dp).let { if (onClick != null) it.pressable(onClick) else it }.padding(horizontal = 20.dp, vertical = 8.dp),
        verticalAlignment = Alignment.CenterVertically,
    ) {
        Column(Modifier.weight(1f)) {
            T(title, Type.bodyStrong, maxLines = 1)
            val sub = listOfNotNull(if (showDate) Fmt.dayShort(t.date) else null, account, t.categoryName).joinToString(" · ")
            T(sub, Type.meta, c.t3, maxLines = 1)
        }
        Spacer(Modifier.width(12.dp))
        Money(text, Type.bodyStrong, color, align = TextAlign.End)
    }
}

@Composable
fun DayHeader(text: String) {
    T(text.uppercase(), Type.label.copy(letterSpacing = 0.8.sp), CTheme.c.t3, Modifier.padding(start = 20.dp, end = 20.dp, top = 16.dp, bottom = 4.dp))
}

/** Grupo de cuentas con su subtotal (`.grp`). */
@Composable
fun GroupHeader(label: String, total: String, negative: Boolean) {
    Row(Modifier.fillMaxWidth().padding(horizontal = 20.dp).padding(top = 16.dp, bottom = 6.dp), horizontalArrangement = Arrangement.SpaceBetween) {
        Lbl(label, CTheme.c.t2)
        Money(total, Type.meta, if (negative) CTheme.c.neg else CTheme.c.t2)
    }
}
