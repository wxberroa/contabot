package app.contabot.android.ui.screens

import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardActions
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.pulltorefresh.PullToRefreshBox
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.input.ImeAction
import androidx.compose.ui.unit.dp
import app.contabot.android.AppViewModel
import app.contabot.android.i18n.Tr
import app.contabot.android.data.Scope
import app.contabot.android.data.Tx
import app.contabot.android.data.TxType
import app.contabot.android.data.Fmt
import app.contabot.android.ui.*
import kotlinx.coroutines.delay
import java.time.LocalDate

/** Movimientos: búsqueda, filtro por tipo y lista agrupada por día. Tocar uno lo abre para corregirlo (si el token puede). */
@OptIn(ExperimentalMaterial3Api::class)
@Composable
fun TransactionsScreen(vm: AppViewModel, onCategorize: () -> Unit, onEdit: (Tx) -> Unit) {
    val c = CTheme.c
    var query by remember { mutableStateOf("") }
    var type by remember { mutableStateOf<TxType?>(null) }

    // La búsqueda va al servidor (como la de la web), con una pausa para no lanzar una petición por tecla.
    LaunchedEffect(query) {
        // Sin texto no se vuelve a pedir: la lista general ya está cargada.
        if (query.isNotBlank()) { delay(400); vm.searchTransactions(query) } else if (vm.searching) vm.searchTransactions("")
    }

    val r = vm.transactions
    val items = r.data.orEmpty().let { list -> type?.let { t -> list.filter { it.type == t } } ?: list }
    val today = LocalDate.now()

    Column(Modifier.fillMaxSize()) {
        TopBar("Movimientos")
        SearchBox(query, { query = it }, Modifier.padding(horizontal = 20.dp))
        OfflineBanner(vm)
        Row(Modifier.horizontalScroll(rememberScrollState()).padding(horizontal = 20.dp, vertical = 12.dp), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Chip("Todos", type == null, { type = null })
            TxType.entries.forEach { t -> Chip(Fmt.type(t), type == t, { type = if (type == t) null else t }) }
            if (vm.canCategorize) Chip("Categorizar con IA", false, onCategorize)
        }
        PullToRefreshBox(isRefreshing = r.loading, onRefresh = { vm.refresh() }, modifier = Modifier.fillMaxSize()) {
            when {
                r.denied -> Empty("Sin permiso para los movimientos", "Vincula la app otra vez y marca «Leer movimientos».", Modifier.padding(horizontal = 20.dp))
                r.data == null && r.loading -> Box(Modifier.padding(horizontal = 20.dp)) { Skeleton() }
                r.data == null -> Empty("No se pudieron cargar", r.error ?: "Tira hacia abajo para reintentar.", action = "Reintentar", onAction = { vm.refresh() })
                items.isEmpty() -> Empty(if (query.isNotBlank()) "Sin resultados" else "Aún no hay movimientos", if (query.isNotBlank()) "Prueba con otra palabra." else "Registra el primero con el botón +.")
                else -> {
                    val canEdit = vm.can(Scope.TransactionsUpdate)
                    val grouped = items.groupBy { it.date }
                    LazyColumn(contentPadding = PaddingValues(bottom = 112.dp)) {
                        grouped.forEach { (date, list) ->
                            item(key = "h-$date") { DayHeader(Fmt.dayHeader(date, today)) }
                            items(list, key = { it.id }) { t -> TxRow(t, onClick = if (canEdit) ({ onEdit(t) }) else null) }
                        }
                        // Scroll infinito: al aparecer el final de la lista se pide la página siguiente.
                        if (vm.txMore) item(key = "more") {
                            LaunchedEffect(items.size) { vm.loadMoreTransactions() }
                            Box(Modifier.fillMaxWidth().padding(24.dp), contentAlignment = Alignment.Center) { T("Cargando…", Type.meta, c.t3) }
                        }
                    }
                }
            }
        }
    }
}

@Composable
private fun SearchBox(value: String, onChange: (String) -> Unit, modifier: Modifier = Modifier) {
    val c = CTheme.c
    val shape = RoundedCornerShape(10.dp)
    Row(modifier.fillMaxWidth().heightIn(min = 44.dp).clip(shape).background(c.bg1).border(1.dp, c.line2, shape).padding(horizontal = 12.dp), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
        Ico("search", c.t3, 18.dp)
        Box(Modifier.weight(1f)) {
            if (value.isEmpty()) T("Buscar movimientos", Type.body, c.t3)
            BasicTextField(value, onChange, Modifier.fillMaxWidth(), singleLine = true, textStyle = Type.body.copy(color = c.t1), cursorBrush = SolidColor(c.acc),
                keyboardOptions = KeyboardOptions(imeAction = ImeAction.Search), keyboardActions = KeyboardActions(onSearch = {}))
        }
        if (value.isNotEmpty()) Box(Modifier.pressable({ onChange("") })) { Ico("close", c.t3, 18.dp) }
    }
}


/** Movimientos creados sin conexión: se ven aquí hasta que llegan a Contabot, y se pueden reintentar o descartar. */
@Composable
private fun OfflineBanner(vm: AppViewModel) {
    val c = CTheme.c
    val items = vm.offlineTxs
    if (items.isEmpty()) return
    Column(Modifier.padding(horizontal = 20.dp, vertical = 12.dp).fillMaxWidth().clip(RoundedCornerShape(12.dp)).background(c.bg1).border(1.dp, c.line2, RoundedCornerShape(12.dp)).padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        T(if (items.size == 1) "1 movimiento sin enviar" else Tr.f("{0} movimientos sin enviar", items.size), Type.label)
        items.forEach { t ->
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                Column(Modifier.weight(1f)) {
                    T(t.draft.payee.ifBlank { t.draft.description }.ifBlank { Fmt.type(t.draft.type) }, Type.body)
                    T(if (t.rejected) (t.message ?: "El servidor lo rechazó.") else "Esperando conexión", Type.meta, if (t.rejected) c.neg else c.t3)
                }
                Money(t.draft.amount.toPlainString(), Type.body, c.t1)
                Box(Modifier.pressable({ vm.discardOffline(t.id) })) { Ico("close", c.t3, 18.dp) }
            }
        }
        Chip("Reintentar ahora", false, { vm.retryOffline() })
    }
}
