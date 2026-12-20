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
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.unit.dp
import app.contabot.android.AppViewModel
import app.contabot.android.data.CategorySuggestion
import app.contabot.android.data.Fmt
import app.contabot.android.i18n.Tr
import app.contabot.android.ui.*

/**
 * Categorías que propone la IA para los movimientos sin categoría. Cada propuesta se acepta o se descarta a mano: hasta
 * entonces no se guarda nada. Al modelo solo le llegan los textos de los movimientos y los nombres de las categorías.
 */
@Composable
fun CategorizeScreen(vm: AppViewModel, onBack: () -> Unit) {
    val c = CTheme.c
    // La primera vez que se abre pide las sugerencias; al volver a abrirla se conservan las que quedaban.
    LaunchedEffect(Unit) { if (vm.canCategorize && !vm.suggestLoaded && !vm.suggestBusy) vm.suggestCategories() }
    val items = vm.categorySuggestions

    Column(Modifier.fillMaxSize()) {
        TopBar("Categorizar", sub = "Con ayuda de la IA", onBack = onBack) {
            if (vm.suggestLoaded && !vm.suggestBusy) TextAction("Volver a buscar", { vm.suggestCategories() }, Modifier.padding(end = 12.dp))
        }
        when {
            !vm.canCategorize -> Empty("Sin permiso", "Vincula la app otra vez con «Preguntar a la IA» y «Editar movimientos».", Modifier.padding(horizontal = 20.dp))
            vm.suggestBusy -> Box(Modifier.padding(horizontal = 20.dp)) { Column(verticalArrangement = Arrangement.spacedBy(12.dp)) { T("Pensando…", Type.body, c.t3); Skeleton() } }
            vm.suggestError != null -> Empty("No se pudo sugerir", vm.suggestError ?: "", Modifier.padding(horizontal = 20.dp), action = "Reintentar", onAction = { vm.suggestCategories() })
            items.isEmpty() -> Empty("Nada que sugerir", "No quedan movimientos sin categoría que la IA reconozca.", Modifier.padding(horizontal = 20.dp))
            else -> LazyColumn(contentPadding = PaddingValues(start = 20.dp, end = 20.dp, bottom = 32.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                item(key = "intro") {
                    Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.CenterVertically) {
                        T("Revisa cada una: no se guarda nada hasta que aceptas.", Type.meta, c.t3, Modifier.weight(1f))
                        TextAction("Aceptar todas", { vm.acceptAllSuggestions() })
                    }
                }
                items(items, key = { it.key }) { SuggestionCard(it, vm) }
            }
        }
    }
}

@Composable
private fun SuggestionCard(s: CategorySuggestion, vm: AppViewModel) {
    val c = CTheme.c
    val shape = RoundedCornerShape(12.dp)
    val busy = vm.suggestApplying[s.key] == true
    val rule = vm.suggestNoRule[s.key] != true
    Column(Modifier.fillMaxWidth().clip(shape).background(c.bg1).border(1.dp, c.line, shape).padding(14.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Column(Modifier.weight(1f), verticalArrangement = Arrangement.spacedBy(2.dp)) {
                T(s.text, Type.bodyStrong, c.t1, maxLines = 2)
                T(listOf(if (s.count == 1) Tr.t("1 movimiento") else Tr.f("{0} movimientos", s.count), Fmt.money(s.total, s.currency)).joinToString(" · "), Type.meta, c.t3)
            }
            Pill(s.categoryName, Tone.Ok)
        }
        Row(Modifier.fillMaxWidth().pressable({ vm.toggleSuggestRule(s) }), verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            Ico(if (rule) "check" else "close", if (rule) c.acc else c.t3, 18.dp)
            T("Crear regla para los próximos", Type.body, c.t2)
        }
        Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            PrimaryButton("Aceptar", { vm.acceptSuggestion(s) }, Modifier.weight(1f), enabled = !busy, busy = busy)
            GhostButton("Descartar", { vm.dismissSuggestion(s) }, Modifier.weight(1f), enabled = !busy)
        }
    }
}
