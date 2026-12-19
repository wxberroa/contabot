package app.contabot.android.ui.screens

import app.contabot.android.i18n.Tr
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.setValue
import androidx.compose.ui.Modifier
import androidx.compose.ui.unit.dp
import app.contabot.android.AppViewModel
import app.contabot.android.data.Account
import app.contabot.android.data.Fmt
import app.contabot.android.data.Scope
import app.contabot.android.data.Tx
import androidx.compose.ui.Alignment
import app.contabot.android.ui.*
import java.math.BigDecimal
import java.time.LocalDate

@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun AccountsScreen(vm: AppViewModel, onAccount: (String) -> Unit) {
    val r = vm.accounts
    PullToRefreshBox(isRefreshing = r.loading, onRefresh = { vm.refresh() }, modifier = Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 112.dp)) {
            TopBar("Cuentas")
            val all = r.data.orEmpty()
            when {
                r.denied -> Empty("Sin permiso para las cuentas", "Vincula la app otra vez y marca «Leer cuentas y saldos».", Modifier.padding(horizontal = 20.dp))
                r.data == null && r.loading -> Box(Modifier.padding(horizontal = 20.dp)) { Skeleton() }
                r.data == null -> Empty("No se pudieron cargar", r.error ?: "Tira hacia abajo para reintentar.", action = "Reintentar", onAction = { vm.refresh() })
                all.isEmpty() -> Empty("Aún no hay cuentas", "Crea tus cuentas en la web de Contabot y aparecerán aquí.")
                else -> {
                    val active = all.filter { it.isActive }
                    val closed = all.filter { !it.isActive }
                    Group("Activos", active.filter { !it.isLiability }, vm, onAccount)
                    Group("Deudas", active.filter { it.isLiability }, vm, onAccount)
                    if (closed.isNotEmpty()) Group("Cerradas", closed, vm, onAccount, subtotal = false)
                }
            }
        }
    }
}

@Composable
private fun Group(label: String, items: List<Account>, vm: AppViewModel, onAccount: (String) -> Unit, subtotal: Boolean = true) {
    if (items.isEmpty()) return
    // Nunca se suman monedas distintas: un subtotal por moneda.
    if (subtotal) {
        val totals = items.groupBy { it.currency }.map { (cur, list) -> Fmt.money(list.fold(BigDecimal.ZERO) { a, b -> a + b.balance }, cur) }
        GroupHeader(label, totals.joinToString("  ·  "), negative = items.first().isLiability)
    } else GroupHeader(label, "", false)
    items.forEachIndexed { i, a ->
        if (i > 0) Hairline(Modifier.padding(horizontal = 20.dp))
        AccountRow(a) { onAccount(a.id) }
    }
}

/** Detalle de una cuenta: tarjeta visual o métricas, y su historial con filtros Todo · Consumos · Pagos. */
@Composable
fun AccountDetailScreen(vm: AppViewModel, id: String, onBack: () -> Unit, onEdit: (Tx) -> Unit) {
    val c = CTheme.c
    val account = vm.accounts.data.orEmpty().firstOrNull { it.id == id }
    LaunchedEffect(id) { vm.loadAccountTransactions(id) }
    var filter by androidx.compose.runtime.remember { androidx.compose.runtime.mutableStateOf(0) }

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).padding(bottom = 112.dp)) {
        TopBar(account?.name ?: "Cuenta", sub = account?.let { Fmt.kind(it.kind) }, onBack = onBack)
        if (account == null) { Empty("La cuenta ya no está", "Vuelve a Cuentas y refresca."); return@Column }

        Column(Modifier.padding(horizontal = 20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            if (account.isCard) CardVisual(account)
            else HeroCard { Lbl("Saldo", HeroInk3); Money(Fmt.money(account.balance, account.currency), Type.hero, if (account.balance.signum() < 0) HeroNeg else HeroInk, Modifier.padding(top = 6.dp)) }

            if (account.isCard && account.creditLimit != null) {
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    Metric("Límite", Fmt.money(account.creditLimit, account.currency), Modifier.weight(1f))
                    Metric("Disponible", Fmt.money(account.availableCredit ?: BigDecimal.ZERO, account.currency), Modifier.weight(1f), positive = true)
                }
                account.usedPercent?.let { pct ->
                    Card { Column(verticalArrangement = Arrangement.spacedBy(8.dp)) { Row(Modifier.fillMaxWidth(), horizontalArrangement = Arrangement.SpaceBetween) { Lbl("% de uso"); Money("$pct%", Type.bodyStrong, if (pct > 80) c.neg else c.t1) }; Usage(pct) } }
                }
                CardDates(account)
            } else if (account.kind in setOf("Loan", "Mortgage") && account.monthlyPayment != null) {
                Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                    Metric("Cuota", Fmt.money(account.monthlyPayment, account.currency), Modifier.weight(1f))
                    Metric("Plazo", Tr.f("{0} meses", account.termMonths ?: "—"), Modifier.weight(1f))
                }
            }
        }

        Column(Modifier.padding(top = 24.dp)) {
            SectionHeader("Historial", Modifier.padding(horizontal = 20.dp))
            Row(Modifier.padding(horizontal = 20.dp).padding(bottom = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                listOf("Todo", if (account.isLiability) "Consumos" else "Salidas", if (account.isLiability) "Pagos" else "Entradas").forEachIndexed { i, label -> Chip(label, filter == i, { filter = i }) }
            }
            val r = vm.accountTx
            val all = r.data.orEmpty()
            // Para una deuda, un consumo la sube (sale de la tarjeta) y un pago la baja; en un activo, salida/entrada.
            val outgoing: (Tx) -> Boolean = { it.sourceId == id }
            val shown = when (filter) { 1 -> all.filter(outgoing); 2 -> all.filter { !outgoing(it) }; else -> all }
            when {
                r.loading && r.data == null -> Box(Modifier.padding(horizontal = 20.dp)) { Skeleton() }
                shown.isEmpty() -> Empty("Sin movimientos", "Aquí aparecerán los de esta cuenta.")
                else -> {
                    val canEdit = vm.can(Scope.TransactionsUpdate)
                    shown.forEachIndexed { i, t ->
                        if (i > 0) Hairline(Modifier.padding(horizontal = 20.dp))
                        AccountTxRow(t, id, onClick = if (canEdit) ({ onEdit(t) }) else null)
                    }
                    // Esta pantalla no es una lista perezosa: las páginas siguientes se piden con un botón.
                    if (vm.accountMore) Box(Modifier.fillMaxWidth().padding(vertical = 8.dp), contentAlignment = Alignment.Center) {
                        TextAction("Ver más movimientos", { vm.loadMoreAccountTransactions() })
                    }
                }
            }
        }
    }
}

/** En el detalle de una cuenta el signo es respecto a ELLA: sale (−) o entra (+). */
@Composable
private fun AccountTxRow(t: Tx, accountId: String, onClick: (() -> Unit)?) {
    val c = CTheme.c
    val out = t.sourceId == accountId
    val other = if (out) t.destinationName else t.sourceName
    Row(Modifier.fillMaxWidth().let { if (onClick != null) it.pressable(onClick) else it }.padding(horizontal = 20.dp, vertical = 10.dp), verticalAlignment = androidx.compose.ui.Alignment.CenterVertically) {
        Column(Modifier.weight(1f)) {
            T(t.description.ifBlank { other }, Type.bodyStrong, maxLines = 1)
            T(listOfNotNull(Fmt.dayShort(t.date), other.takeIf { t.description.isNotBlank() }, t.categoryName).joinToString(" · "), Type.meta, c.t3, maxLines = 1)
        }
        Money(Fmt.signed(t.amount, t.currency, !out), Type.bodyStrong, if (out) c.t1 else c.acc)
    }
}

@Composable
private fun CardDates(a: Account) {
    val day = a.statementDay ?: return
    val grace = a.graceDays ?: 20
    val today = LocalDate.now()
    val c = CTheme.c
    val st = a.statement
    if (st == null) {
        // Servidor sin estado del corte (versión anterior): solo las fechas.
        val cut = app.contabot.android.data.CardCycle.lastStatement(day, today)
        val due = app.contabot.android.data.CardCycle.nextDueDate(day, grace, today)
        val daysLeft = java.time.temporal.ChronoUnit.DAYS.between(today, due)
        Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
            Card(Modifier.weight(1f)) { Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { Lbl("Último corte"); Money(Fmt.day(cut), Type.title); T(Tr.f("Cada día {0}", day), Type.meta, c.t3) } }
            Card(Modifier.weight(1f)) { Column(verticalArrangement = Arrangement.spacedBy(4.dp)) { Lbl("Fecha límite de pago"); Money(Fmt.day(due), Type.title); T(if (daysLeft == 0L) "Vence hoy" else Tr.f("Faltan {0} días", daysLeft), Type.meta, if (daysLeft <= 5) c.neg else c.t3) } }
        }
        return
    }

    // Lo que cobra el banco en la fecha límite es el saldo del último corte, no toda la deuda: lo gastado después es del ciclo siguiente.
    val owing = st.toPay.signum() > 0
    val nextDue = if (owing) st.dueDate else app.contabot.android.data.CardCycle.nextDueDate(day, grace, today)
    val daysLeft = java.time.temporal.ChronoUnit.DAYS.between(today, st.dueDate)
    Row(horizontalArrangement = Arrangement.spacedBy(12.dp)) {
        Metric("Saldo del corte", Fmt.money(st.statementBalance, a.currency), Modifier.weight(1f), sub = Tr.f("Corte del {0}", Fmt.day(st.statementDate)))
        Metric("Por pagar", Fmt.money(st.toPay, a.currency), Modifier.weight(1f), negative = owing, positive = !owing,
            sub = if (owing) Tr.f("Abonado {0}", Fmt.money(st.paidSince, a.currency)) else "Corte pagado")
    }
    Card { Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
        Lbl("Fecha límite de pago")
        Money(Fmt.day(nextDue), Type.title)
        T(
            when {
                !owing -> "Sin saldo pendiente del último corte"
                st.overdue -> Tr.f(if (daysLeft == -1L) "Venció hace {0} día: págala cuanto antes" else "Venció hace {0} días: págala cuanto antes", -daysLeft)
                daysLeft == 0L -> "Vence hoy"
                else -> Tr.f("Faltan {0} días", daysLeft)
            },
            Type.meta, if (owing && (st.overdue || daysLeft <= 5)) c.neg else c.t3,
        )
    } }
}
