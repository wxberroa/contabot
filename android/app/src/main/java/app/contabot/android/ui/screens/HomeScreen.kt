package app.contabot.android.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.width
import androidx.compose.foundation.lazy.LazyRow
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import app.contabot.android.AppViewModel
import app.contabot.android.data.Fmt
import app.contabot.android.data.Scope
import app.contabot.android.data.Summary
import app.contabot.android.ui.*
import java.math.BigDecimal
import java.time.LocalDate

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun HomeScreen(vm: AppViewModel, attention: Boolean, onSettings: () -> Unit, onAccount: (String) -> Unit, onTransactions: () -> Unit, onStats: () -> Unit, onEdit: (app.contabot.android.data.Tx) -> Unit) {
    val c = CTheme.c
    val s = vm.summary
    PullToRefreshBox(isRefreshing = s.loading || vm.accounts.loading, onRefresh = { vm.refresh() }, modifier = Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 112.dp)) {
            val month = s.data?.month?.let { runCatching { LocalDate.parse("$it-01") }.getOrNull() } ?: LocalDate.now()
            TopBar("Resumen", sub = Fmt.monthName(month)) {
                Box {
                    IconAction("user", "Ajustes", onSettings)
                    if (attention) Box(Modifier.align(Alignment.TopEnd).padding(top = 8.dp, end = 8.dp)) { Dot(c.neg, 9.dp) }
                }
            }
            when {
                s.denied -> Empty("Sin permiso para el resumen", "Vincula la app otra vez y marca «Leer el resumen» entre los permisos.", Modifier.padding(horizontal = 20.dp))
                s.data == null && s.loading -> Box(Modifier.padding(horizontal = 20.dp)) { Skeleton() }
                s.data == null -> Empty(if (vm.offline) "Sin conexión" else "No se pudo cargar", s.error ?: "Tira hacia abajo para reintentar.", action = "Reintentar", onAction = { vm.refresh() })
                else -> SummaryBody(vm, s.data, onAccount, onTransactions, onEdit)
            }
        }
    }
}

@Composable
private fun SummaryBody(vm: AppViewModel, s: Summary, onAccount: (String) -> Unit, onTransactions: () -> Unit, onEdit: (app.contabot.android.data.Tx) -> Unit) {
    val c = CTheme.c
    val total = s.assets + s.debts.abs()

    if (s.currencies.size > 1) {
        Row(Modifier.horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
            Lbl("Ver en")
            s.currencies.forEach { code -> Chip("${Fmt.symbol(code)} · $code", code == s.currency, { vm.selectCurrency(code) }) }
        }
    }

    // Patrimonio neto: la tarjeta héroe, con el medidor tienes/debes.
    HeroCard(Modifier.padding(horizontal = 20.dp)) {
        Lbl("Patrimonio neto", HeroInk3)
        Money(Fmt.money(s.netWorth, s.currency), Type.hero, if (s.netWorth.signum() < 0) HeroNeg else HeroInk, Modifier.padding(top = 6.dp))
        Meter(s.assets.toFloat(), s.debts.abs().toFloat(), Modifier.padding(top = 14.dp))
    }

    Row(Modifier.padding(horizontal = 20.dp).padding(top = 12.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        Metric("Tienes", Fmt.money(s.assets, s.currency), Modifier.weight(1f))
        Metric("Debes", Fmt.money(s.debts, s.currency), Modifier.weight(1f), negative = s.debts.signum() < 0)
    }
    Box(Modifier.padding(horizontal = 20.dp).padding(top = 12.dp)) {
        val net = s.net
        Metric(
            "Ahorro del mes", (if (net.signum() > 0) "+" else "") + Fmt.money(net, s.currency), Modifier.fillMaxWidth(),
            negative = net.signum() < 0, positive = net.signum() >= 0,
            sub = if (s.income.signum() > 0) "${net.multiply(BigDecimal(100)).divide(s.income, 0, java.math.RoundingMode.HALF_UP)}% de tus ingresos" else null,
        )
    }

    // Tarjetas de crédito: carrusel como cartera.
    val cards = vm.accounts.data.orEmpty().filter { it.isCard && it.isActive && it.currency == s.currency }
    if (cards.isNotEmpty()) {
        Column(Modifier.padding(top = 24.dp)) {
            SectionHeader("Tarjetas", Modifier.padding(horizontal = 20.dp))
            LazyRow(contentPadding = PaddingValues(horizontal = 20.dp), horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                items(cards, key = { it.id }) { CardVisual(it, Modifier.width(300.dp)) { onAccount(it.id) } }
            }
        }
    }

    if (s.byCategory.isNotEmpty()) {
        Column(Modifier.padding(horizontal = 20.dp).padding(top = 24.dp)) {
            SectionHeader("Gasto del mes por categoría")
            val max = s.byCategory.maxOf { it.amount }
            s.byCategory.take(6).forEach { BarRow(it.category, it.amount, max, Fmt.money(it.amount, s.currency)) }
        }
    }

    val recent = vm.transactions.data.orEmpty().filter { it.currency == s.currency }.take(6)
    Column(Modifier.padding(top = 20.dp)) {
        SectionHeader("Últimos movimientos", Modifier.padding(horizontal = 20.dp), "Ver todos", onTransactions)
        if (recent.isEmpty()) Empty("Aún no hay movimientos", "Registra el primero con el botón +.")
        else {
            val canEdit = vm.can(Scope.TransactionsUpdate)
            recent.forEachIndexed { i, t ->
                if (i > 0) Hairline(Modifier.padding(horizontal = 20.dp))
                TxRow(t, showDate = true, onClick = if (canEdit) ({ onEdit(t) }) else null)
            }
        }
    }
}

@Composable
fun HeroCard(modifier: Modifier = Modifier, content: @Composable () -> Unit) {
    val shape = RoundedCornerShape(16.dp)
    Box(modifier.fillMaxWidth().clip(shape).background(CTheme.c.hero).border(1.dp, Color.White.copy(alpha = 0.14f), shape)) {
        Box(Modifier.matchParentSize().background(androidx.compose.ui.graphics.Brush.radialGradient(listOf(Color.White.copy(alpha = 0.16f), Color.Transparent), center = androidx.compose.ui.geometry.Offset(900f, 0f), radius = 520f)))
        Column(Modifier.padding(start = 18.dp, end = 18.dp, top = 16.dp, bottom = 16.dp)) { content() }
    }
}

/** Tarjeta de métrica: etiqueta atenuada arriba, cifra en cifras tabulares, y un apunte opcional. */
@Composable
fun Metric(label: String, value: String, modifier: Modifier = Modifier, negative: Boolean = false, positive: Boolean = false, sub: String? = null) {
    val c = CTheme.c
    Card(modifier, padding = 16.dp) {
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Lbl(label)
            Money(value, Type.value, if (negative) c.neg else if (positive) c.acc else c.t1)
            if (sub != null) T(sub, Type.meta, c.t3)
        }
    }
}
