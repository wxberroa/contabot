package app.contabot.android.ui.screens

import app.contabot.android.i18n.Tr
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
import app.contabot.android.data.StatsPeriod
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
                val periods = listOf(StatsPeriod.ThisMonth) + listOf(7, 15, 30).map { StatsPeriod.Days(it) } + listOf(3, 6, 12).map { StatsPeriod.Months(it) }
                periods.forEach { p ->
                    val label = when (p) { StatsPeriod.ThisMonth -> Tr.t("Este mes"); is StatsPeriod.Days -> Tr.f("{0} días", p.n); is StatsPeriod.Months -> Tr.f("{0} meses", p.n) }
                    Chip(label, vm.statsPeriod == p, { vm.loadStats(p) })
                }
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
    val daily = s.days != null
    val span = if (daily) Tr.f("en {0} días", s.days) else null
    Column(Modifier.padding(horizontal = 20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
        if (s.provisional && !daily) Notice("Solo hay el mes en curso: las medias son de este mes y pueden cambiar.", Tone.Neutral)

        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Metric(if (daily) "Ingresos" else "Ingreso medio", Fmt.money(s.avgIncome, s.currency), Modifier.weight(1f), sub = listOfNotNull(span, s.incomeChange?.let { Fmt.percent(it * 100) + Tr.t(" vs. antes") }).joinToString(" · ").ifEmpty { null })
            Metric(if (daily) "Gastos" else "Gasto medio", Fmt.money(s.avgExpenses, s.currency), Modifier.weight(1f), sub = listOfNotNull(span, s.expensesChange?.let { Fmt.percent(it * 100) + Tr.t(" vs. antes") }).joinToString(" · ").ifEmpty { null })
        }
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Metric("Tasa de ahorro", s.savingsRate?.let { "%.0f %%".format(Tr.locale, it * 100) } ?: "—", Modifier.weight(1f),
                positive = (s.savingsRate ?: 0.0) >= 0, negative = (s.savingsRate ?: 0.0) < 0)
            Metric("Patrimonio", Fmt.money(s.netWorth, s.currency), Modifier.weight(1f), sub = (if (s.netWorthChange.signum() >= 0) "+" else "") + Fmt.money(s.netWorthChange, s.currency))
        }

        Card { Column(verticalArrangement = Arrangement.spacedBy(12.dp)) { Lbl(if (daily) "Ingresos y gastos por día" else "Ingresos y gastos por mes"); ColumnChart(s.series, daily = daily) } }
        if (s.series.size > 1) Card { Column(verticalArrangement = Arrangement.spacedBy(8.dp)) { Lbl("Patrimonio"); NetWorthLine(s.series) } }

        if (s.categories.isNotEmpty()) Card {
            Column {
                Lbl("Dónde se va el dinero", modifier = Modifier.padding(bottom = 4.dp))
                val max = s.categories.maxOf { it.averagePerMonth }
                s.categories.take(8).forEach { cat ->
                    BarRow(cat.name, cat.averagePerMonth, max, Fmt.money(cat.averagePerMonth, s.currency) + if (daily) "" else Tr.t("/mes"),
                        sub = Tr.t("%.0f %% del gasto").format(Tr.locale, cat.share * 100) + (cat.changePercent?.let { " · " + Fmt.percent(it * 100) } ?: ""))
                }
            }
        }

        if (s.microCount > 0) Card {
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Lbl("Gastos hormiga")
                Money(Fmt.money(s.microTotal, s.currency), Type.value)
                T(Tr.f("{0} compras pequeñas. A este ritmo, {1} al año.", s.microCount, Fmt.money(s.microAnnual, s.currency)), Type.body, c.t2)
                s.microPayees.take(4).forEach { p -> BarRow(p.name, p.total, s.microPayees.first().total, Fmt.money(p.total, s.currency), sub = Tr.f("{0} veces", p.count)) }
            }
        }
    }
}
