package app.contabot.android.ui.screens

import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.PaddingValues
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.lazy.LazyColumn
import androidx.compose.foundation.lazy.items
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.unit.dp
import app.contabot.android.AppViewModel
import app.contabot.android.data.Category
import app.contabot.android.ui.*

/** Colores que ofrece la web al crear una categoría: así se ven igual en los dos sitios. */
internal val categoryPalette = listOf("#43A047", "#00ACC1", "#1E88E5", "#5E35B1", "#D81B60", "#E53935", "#FB8C00", "#FDD835", "#6D4C41", "#757575")

/** `#RRGGBB` → color; si falta o no es válido, [fallback]. */
internal fun categoryColor(hex: String?, fallback: Color): Color =
    runCatching { Color(android.graphics.Color.parseColor(hex ?: return fallback)) }.getOrDefault(fallback)

/** Las categorías de gasto. Quien tenga el permiso `categories:write` puede crear, editar y eliminar. */
@Composable
fun CategoriesScreen(vm: AppViewModel, onBack: () -> Unit) {
    val c = CTheme.c
    val items = vm.categories.data.orEmpty()
    var editing by remember { mutableStateOf<Category?>(null) }
    var creating by remember { mutableStateOf(false) }
    val canManage = vm.canManageCategories

    Column(Modifier.fillMaxSize()) {
        TopBar("Categorías", onBack = onBack) {
            if (canManage) TextAction("Nueva", { creating = true }, Modifier.padding(end = 12.dp))
        }
        when {
            vm.categories.loading && items.isEmpty() -> Box(Modifier.padding(horizontal = 20.dp)) { Skeleton() }
            items.isEmpty() -> Empty("Sin categorías", "Todavía no hay ninguna.", Modifier.padding(horizontal = 20.dp), action = if (canManage) "Crear la primera" else null, onAction = { creating = true })
            else -> LazyColumn(contentPadding = PaddingValues(start = 20.dp, end = 20.dp, bottom = 32.dp), verticalArrangement = Arrangement.spacedBy(8.dp)) {
                items(items, key = { it.id }) { cat ->
                    Card(onClick = if (canManage) ({ editing = cat }) else null) {
                        Row(verticalAlignment = Alignment.CenterVertically, horizontalArrangement = Arrangement.spacedBy(12.dp)) {
                            Dot(categoryColor(cat.color, c.t3), 12.dp)
                            T(cat.name, Type.bodyStrong, modifier = Modifier.weight(1f), maxLines = 1)
                            if (canManage) Ico("chevron", c.t3, 18.dp)
                        }
                    }
                }
            }
        }
    }

    if (creating) CategorySheet(vm, null, onDone = { creating = false }) { creating = false }
    editing?.let { cat -> CategorySheet(vm, cat, onDone = { editing = null }) { editing = null } }
}

/** Nombre y color; con [editing] también permite eliminar. [onDone] recibe la categoría guardada (nulo si se eliminó o falló). */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun CategorySheet(vm: AppViewModel, editing: Category?, onDone: (Category?) -> Unit, onDismiss: () -> Unit) {
    val c = CTheme.c
    var name by remember { mutableStateOf(editing?.name ?: "") }
    var color by remember { mutableStateOf(editing?.color ?: categoryPalette.first()) }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    var confirmDelete by remember { mutableStateOf(false) }

    Sheet(onDismiss) {
        Column(
            Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).navigationBarsPadding().padding(horizontal = 20.dp).padding(bottom = 20.dp),
            verticalArrangement = Arrangement.spacedBy(16.dp),
        ) {
            T(if (editing == null) "Nueva categoría" else "Editar categoría", Type.title)
            Field("Nombre", name, { name = it }, placeholder = "Mascotas, Regalos, Viajes…")
            Column(verticalArrangement = Arrangement.spacedBy(8.dp)) {
                Lbl("Color")
                FlowRow(horizontalArrangement = Arrangement.spacedBy(12.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
                    categoryPalette.forEach { hex ->
                        val picked = hex.equals(color, ignoreCase = true)
                        Box(
                            Modifier.size(36.dp).clip(CircleShape).background(categoryColor(hex, c.t3))
                                .then(if (picked) Modifier.border(3.dp, c.t1, CircleShape) else Modifier)
                                .pressable({ color = hex }),
                        )
                    }
                }
            }
            error?.let { Notice(it) }
            PrimaryButton("Guardar", busy = busy, enabled = name.isNotBlank(), onClick = {
                busy = true; error = null
                vm.saveCategory(editing?.id, name, color) { saved ->
                    busy = false
                    if (saved != null) onDone(saved) else error = vm.message ?: "No se pudo guardar."
                }
            })
            if (editing != null) GhostButton("Eliminar categoría", { confirmDelete = true }, danger = true)
        }
    }

    if (confirmDelete && editing != null) ConfirmDialog(
        "Eliminar categoría",
        "Sus movimientos se quedarán sin categoría y se borrarán su presupuesto y sus reglas. No se puede deshacer.",
        "Eliminar",
        {
            confirmDelete = false; busy = true
            vm.deleteCategory(editing.id) { ok -> busy = false; if (ok) onDone(null) else error = vm.message }
        },
    ) { confirmDelete = false }
}
