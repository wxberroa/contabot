package app.contabot.android.ui.screens

import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import app.contabot.android.AppViewModel
import app.contabot.android.data.Fmt
import app.contabot.android.data.Stats
import app.contabot.android.ui.*

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun StatsScreen(vm: AppViewModel) {
    LaunchedEffect(Unit) { if (vm.stats.data == null && !vm.stats.denied) vm.loadStats() }
    val r = vm.stats
    PullToRefreshBox(isRefreshing = r.loading, onRefresh = { vm.loadStats() }, modifier = Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 112.dp)) {
            TopBar("Estadísticas")
            Row(Modifier.horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp).padding(bottom = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp), verticalAlignment = Alignment.CenterVertically) {
                listOf(3, 6, 12).forEach { m -> Chip("$m meses", vm.statsMonths == m, { vm.loadStats(m) }) }
                val cur = r.data?.currencies.orEmpty()
                if (cur.size > 1) { Lbl("Ver en", modifier = Modifier.padding(start = 8.dp)); cur.forEach { code -> Chip(code, code == r.data?.currency, { vm.selectCurrency(code) }) } }
            }
            when {
                r.denied -> Empty("Sin permiso para las estadísticas", "Vincula la app otra vez y marca «Leer estadísticas».", Modifier.padding(horizontal = 20.dp))
                r.data == null && r.loading -> Box(Modifier.padding(horizontal = 20.dp)) { Skeleton() }
                r.data == null -> Empty("No se pudieron cargar", r.error ?: "Tira hacia abajo para reintentar.", action = "Reintentar", onAction = { vm.loadStats() })
                !r.data.hasData -> Empty("Aún no hay datos", "Cuando registres movimientos verás aquí tus tendencias.")
                else -> StatsBody(r.data)
            }
        }
    }
}

@Composable
private fun StatsBody(s: Stats) {
    val c = CTheme.c
    Column(Modifier.padding(horizontal = 20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        if (s.provisional) Notice("Solo hay el mes en curso: las medias son de este mes y pueden cambiar.", Tone.Neutral)

        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Metric("Ingreso medio", Fmt.money(s.avgIncome, s.currency), Modifier.weight(1f), sub = s.incomeChange?.let { Fmt.percent(it * 100) + " vs. antes" })
            Metric("Gasto medio", Fmt.money(s.avgExpenses, s.currency), Modifier.weight(1f), sub = s.expensesChange?.let { Fmt.percent(it * 100) + " vs. antes" })
        }
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Metric("Tasa de ahorro", s.savingsRate?.let { "%.0f %%".format(java.util.Locale.forLanguageTag("es-ES"), it * 100) } ?: "—", Modifier.weight(1f),
                positive = (s.savingsRate ?: 0.0) >= 0, negative = (s.savingsRate ?: 0.0) < 0)
            Metric("Patrimonio", Fmt.money(s.netWorth, s.currency), Modifier.weight(1f), sub = (if (s.netWorthChange.signum() >= 0) "+" else "") + Fmt.money(s.netWorthChange, s.currency))
        }

        Card { Column(verticalArrangement = Arrangement.spacedBy(12.dp)) { Lbl("Ingresos y gastos por mes"); ColumnChart(s.series) } }
        if (s.series.size > 1) Card { Column(verticalArrangement = Arrangement.spacedBy(8.dp)) { Lbl("Patrimonio"); NetWorthLine(s.series) } }

        if (s.categories.isNotEmpty()) Card {
            Column {
                Lbl("Dónde se va el dinero", modifier = Modifier.padding(bottom = 4.dp))
                val max = s.categories.maxOf { it.averagePerMonth }
                s.categories.take(8).forEach { cat ->
                    BarRow(cat.name, cat.averagePerMonth, max, Fmt.money(cat.averagePerMonth, s.currency) + "/mes",
                        sub = "%.0f %% del gasto".format(java.util.Locale.forLanguageTag("es-ES"), cat.share * 100) + (cat.changePercent?.let { " · " + Fmt.percent(it * 100) } ?: ""))
                }
            }
        }

        if (s.microCount > 0) Card {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Lbl("Gastos hormiga")
                Money(Fmt.money(s.microTotal, s.currency), Type.value)
                T("${s.microCount} compras pequeñas. A este ritmo, ${Fmt.money(s.microAnnual, s.currency)} al año.", Type.body, c.t2)
                s.microPayees.take(4).forEach { p -> BarRow(p.name, p.total, s.microPayees.first().total, Fmt.money(p.total, s.currency), sub = "${p.count} veces") }
            }
        }
    }
}
