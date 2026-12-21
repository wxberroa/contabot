package app.contabot.android.ui.screens

import app.contabot.android.i18n.Tr
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.horizontalScroll
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.imePadding
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.text.BasicTextField
import androidx.compose.foundation.text.KeyboardOptions
import androidx.compose.foundation.verticalScroll
import androidx.compose.material3.DatePicker
import androidx.compose.material3.DatePickerDialog
import androidx.compose.material3.ExperimentalMaterial3Api
import androidx.compose.material3.rememberDatePickerState
import androidx.compose.runtime.Composable
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.graphics.SolidColor
import androidx.compose.ui.text.input.KeyboardType
import androidx.compose.ui.text.style.TextAlign
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import app.contabot.android.AppViewModel
import app.contabot.android.data.Fmt
import app.contabot.android.data.Scope
import app.contabot.android.data.Tx
import app.contabot.android.data.TxDraft
import app.contabot.android.data.TxType
import app.contabot.android.ui.*
import java.time.Instant
import java.time.LocalDate
import java.time.ZoneOffset

/**
 * Nuevo movimiento o corrección ([editing] != null). Importe grande y centrado, control segmentado de tipo y filas
 * etiqueta+control: el mismo diálogo que la web, como hoja inferior.
 */
@Composable
fun TxSheet(vm: AppViewModel, editing: Tx?, onDismiss: () -> Unit) {
    val c = CTheme.c
    val own = vm.ownAccounts
    val categories = vm.categories.data.orEmpty()

    var type by remember { mutableStateOf(editing?.type ?: TxType.Expense) }
    var amountText by remember { mutableStateOf(editing?.amount?.stripTrailingZeros()?.toPlainString()?.replace('.', ',') ?: "") }
    var accountId by remember {
        mutableStateOf(
            when {
                editing == null -> vm.store.defaultAccountId?.takeIf { id -> own.any { it.id == id } } ?: own.firstOrNull { !it.isLiability }?.id ?: own.firstOrNull()?.id
                editing.type == TxType.Income -> editing.destinationId
                else -> editing.sourceId
            },
        )
    }
    var targetId by remember { mutableStateOf(editing?.takeIf { it.type == TxType.Transfer }?.destinationId) }
    var destText by remember { mutableStateOf(editing?.destinationAmount?.stripTrailingZeros()?.toPlainString()?.replace('.', ',') ?: "") }
    var payee by remember { mutableStateOf(editing?.let { if (it.type == TxType.Expense) it.destinationName else if (it.type == TxType.Income) it.sourceName else "" } ?: "") }
    var description by remember { mutableStateOf(editing?.description?.takeIf { it != payee } ?: "") }
    var categoryId by remember { mutableStateOf(editing?.categoryId) }
    var date by remember { mutableStateOf(editing?.date ?: LocalDate.now()) }
    var busy by remember { mutableStateOf(false) }
    var error by remember { mutableStateOf<String?>(null) }
    var picking by remember { mutableStateOf<String?>(null) }
    var showDate by remember { mutableStateOf(false) }
    var confirmDelete by remember { mutableStateOf(false) }

    val account = own.firstOrNull { it.id == accountId }
    val currency = editing?.currency ?: account?.currency ?: ""
    val targetAccount = own.firstOrNull { it.id == targetId }
    // Transferencia entre monedas distintas: hay que decir cuánto recibe el destino (en su moneda).
    val crossCurrency = type == TxType.Transfer && targetAccount != null && targetAccount.currency != currency
    // Al corregir, la moneda no cambia: solo se ofrecen cuentas de esa moneda.
    val choices = own.filter { editing == null || it.currency == editing.currency }
    val recentPayees = remember(vm.transactions.data, type) {
        vm.transactions.data.orEmpty().filter { it.type == type }.map { it.counterparty }.filter { it.isNotBlank() }.groupingBy { it }.eachCount()
            .entries.sortedByDescending { it.value }.take(6).map { it.key }
    }

    Sheet(onDismiss) {
        Column(Modifier.fillMaxWidth().verticalScroll(rememberScrollState()).imePadding().navigationBarsPadding().padding(horizontal = 20.dp).padding(bottom = 20.dp), verticalArrangement = Arrangement.spacedBy(16.dp)) {
            T(if (editing == null) "Nuevo movimiento" else "Editar movimiento", Type.title)

            if (editing == null) Segmented(TxType.entries.map { it to Fmt.type(it) }, type, { type = it; targetId = null; destText = "" })

            // Importe: la cifra manda (44/600), centrada, con el color del tipo.
            Row(Modifier.fillMaxWidth(), verticalAlignment = Alignment.Bottom, horizontalArrangement = Arrangement.Center) {
                BasicTextField(
                    amountText, { amountText = it.filter { ch -> ch.isDigit() || ch == ',' || ch == '.' } },
                    Modifier.weight(1f, fill = false).heightIn(min = 56.dp),
                    singleLine = true,
                    textStyle = Type.mono(Type.amount).copy(color = when (type) { TxType.Expense -> c.neg; TxType.Income -> c.acc; TxType.Transfer -> c.t1 }, textAlign = TextAlign.Center),
                    cursorBrush = SolidColor(c.acc), keyboardOptions = KeyboardOptions(keyboardType = KeyboardType.Decimal),
                    decorationBox = { inner -> Box(contentAlignment = Alignment.Center) { if (amountText.isEmpty()) Money("0,00", Type.amount, c.t3, reveal = true); inner() } },
                )
                if (currency.isNotEmpty()) Money(" " + Fmt.symbol(currency), Type.title, c.t3, Modifier.padding(bottom = 10.dp), reveal = true)
            }

            PickerRow(if (type == TxType.Income) "Ingresa en" else "Desde", account?.let { "${it.name} · ${it.currency}" } ?: "Elige una cuenta") { picking = "account" }

            if (type == TxType.Transfer) {
                PickerRow("Hacia", targetAccount?.let { "${it.name} · ${it.currency}" } ?: "Elige la cuenta de destino") { picking = "target" }
                if (crossCurrency) {
                    Field(Tr.f("Importe que recibe ({0})", targetAccount!!.currency), destText, { destText = it.filter { ch -> ch.isDigit() || ch == ',' || ch == '.' } },
                        placeholder = "0,00", keyboard = KeyboardOptions(keyboardType = KeyboardType.Decimal))
                    val out = Fmt.parseAmount(amountText); val inn = Fmt.parseAmount(destText)
                    if (out != null && inn != null && out.signum() > 0 && inn.signum() > 0)
                        T(Tr.f("Tasa: 1 {0} = {1} {2}", currency, inn.divide(out, 4, java.math.RoundingMode.HALF_UP).stripTrailingZeros().toPlainString(), targetAccount!!.currency), Type.meta, c.t3)
                }
            } else {
                Field(if (type == TxType.Income) "Fuente" else "Comercio", payee, { payee = it }, placeholder = if (type == TxType.Income) "Nómina, Cashback…" else "Supermercado, Colmado…")
                if (recentPayees.isNotEmpty()) Row(Modifier.horizontalScroll(rememberScrollState()), horizontalArrangement = Arrangement.spacedBy(8.dp)) {
                    recentPayees.forEach { Chip(it, payee == it, { payee = it }) }
                }
            }

            if (type != TxType.Transfer) PickerRow("Categoría", categories.firstOrNull { it.id == categoryId }?.name ?: "Sin categoría") { picking = "category" }
            PickerRow("Fecha", Fmt.day(date)) { showDate = true }
            Field("Nota (opcional)", description, { description = it }, placeholder = "Detalle del movimiento")

            error?.let { Notice(it) }

            PrimaryButton(if (editing == null) "Guardar" else "Guardar cambios", busy = busy, onClick = {
                val amount = Fmt.parseAmount(amountText)
                error = when {
                    amount == null || amount.signum() <= 0 -> "Escribe un importe mayor que cero."
                    accountId == null -> "Elige la cuenta."
                    type == TxType.Transfer && targetId == null -> "Elige la cuenta de destino."
                    type == TxType.Transfer && targetId == accountId -> "El origen y el destino deben ser distintos."
                    crossCurrency && (Fmt.parseAmount(destText)?.signum() ?: 0) <= 0 -> "Indica cuánto recibe la cuenta de destino."
                    type != TxType.Transfer && payee.isBlank() -> if (type == TxType.Income) "Indica de dónde viene." else "Indica dónde fue el gasto."
                    else -> null
                }
                if (error == null) {
                    busy = true
                    vm.save(TxDraft(editing?.id, type, date, amount!!.setScale(2, java.math.RoundingMode.HALF_UP), accountId!!, targetId, payee, description, categoryId, if (crossCurrency) Fmt.parseAmount(destText)?.setScale(2, java.math.RoundingMode.HALF_UP) else null)) { ok ->
                        busy = false
                        if (ok) onDismiss() else error = vm.message ?: "No se pudo guardar."
                    }
                }
            })

            if (editing != null && vm.can(Scope.TransactionsDelete)) {
                GhostButton("Eliminar movimiento", { confirmDelete = true }, danger = true)
            }
        }
    }

    when (picking) {
        "account" -> ChoiceSheet("Cuenta", choices.map { it.id to "${it.name} · ${Fmt.money(it.balance, it.currency)}" }, accountId, { accountId = it; picking = null }) { picking = null }
        "target" -> ChoiceSheet("Cuenta de destino", own.filter { it.id != accountId && (editing == null || it.currency == targetAccount?.currency) }.map { it.id to "${it.name} · ${it.currency}" }, targetId, { targetId = it; picking = null }) { picking = null }
        "category" -> ChoiceSheet<String?>(
            "Categoría",
            listOf<Pair<String?, String>>(null to "Sin categoría") + categories.map { it.id to it.name } +
                (if (vm.canManageCategories) listOf<Pair<String?, String>>(NEW_CATEGORY to "＋ Nueva categoría") else emptyList()),
            categoryId, { if (it == NEW_CATEGORY) picking = "newCategory" else { categoryId = it; picking = null } },
        ) { picking = null }
        "newCategory" -> CategorySheet(vm, null, onDone = { created -> created?.let { categoryId = it.id }; picking = null }) { picking = null }
    }
    if (showDate) DateDialog(date, { date = it; showDate = false }) { showDate = false }
    if (confirmDelete) ConfirmDialog("Eliminar movimiento", "Se borrará del historial y los saldos se recalculan. No se puede deshacer.", "Eliminar", {
        confirmDelete = false
        busy = true
        vm.delete(editing!!.id) { ok -> busy = false; if (ok) onDismiss() else error = vm.message }
    }) { confirmDelete = false }
}

private const val NEW_CATEGORY = "__new"

/** Fila «etiqueta + valor + flecha» que abre una lista de opciones. */
@Composable
private fun PickerRow(label: String, value: String, onClick: () -> Unit) {
    val c = CTheme.c
    val shape = RoundedCornerShape(10.dp)
    Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Lbl(label)
        Row(Modifier.fillMaxWidth().heightIn(min = 48.dp).clip(shape).background(c.bg1).border(1.dp, c.line2, shape).pressable(onClick).padding(horizontal = 14.dp), verticalAlignment = Alignment.CenterVertically) {
            T(value, Type.body.copy(fontSize = 16.sp), c.t1, Modifier.weight(1f), 1)
            Ico("chevron", c.t3, 18.dp)
        }
    }
}

@Composable
fun <K> ChoiceSheet(title: String, options: List<Pair<K, String>>, selected: K, onPick: (K) -> Unit, onDismiss: () -> Unit) {
    val c = CTheme.c
    Sheet(onDismiss) {
        Column(Modifier.fillMaxWidth().navigationBarsPadding().padding(bottom = 16.dp)) {
            T(title, Type.title, modifier = Modifier.padding(horizontal = 20.dp, vertical = 8.dp))
            Column(Modifier.verticalScroll(rememberScrollState())) {
                options.forEach { (key, label) ->
                    Row(Modifier.fillMaxWidth().heightIn(min = 52.dp).pressable({ onPick(key) }).padding(horizontal = 20.dp), verticalAlignment = Alignment.CenterVertically) {
                        T(label, Type.body.copy(fontSize = 16.sp), if (key == selected) c.acc else c.t1, Modifier.weight(1f), 1)
                        if (key == selected) Ico("check", c.acc, 20.dp)
                    }
                }
                if (options.isEmpty()) Empty("Sin opciones", "No hay cuentas disponibles para esta elección.")
            }
        }
    }
}

@OptIn(ExperimentalMaterial3Api::class)
@Composable
private fun DateDialog(initial: LocalDate, onPick: (LocalDate) -> Unit, onDismiss: () -> Unit) {
    val state = rememberDatePickerState(initialSelectedDateMillis = initial.atStartOfDay().toInstant(ZoneOffset.UTC).toEpochMilli())
    DatePickerDialog(
        onDismissRequest = onDismiss,
        confirmButton = { TextAction("Aceptar", { state.selectedDateMillis?.let { onPick(Instant.ofEpochMilli(it).atZone(ZoneOffset.UTC).toLocalDate()) } ?: onDismiss() }) },
        dismissButton = { TextAction("Cancelar", onDismiss, color = CTheme.c.t2) },
    ) { DatePicker(state) }
}

/** Confirmación de una acción que destruye (como `ShowMessageBoxAsync` en la web). */
@Composable
fun ConfirmDialog(title: String, text: String, confirm: String, onConfirm: () -> Unit, onDismiss: () -> Unit) {
    val c = CTheme.c
    androidx.compose.ui.window.Dialog(onDismiss) {
        Column(Modifier.clip(RoundedCornerShape(20.dp)).background(c.bg1).border(1.dp, c.line, RoundedCornerShape(20.dp)).padding(20.dp), verticalArrangement = Arrangement.spacedBy(10.dp)) {
            T(title, Type.title)
            T(text, Type.body, c.t2)
            Row(Modifier.fillMaxWidth().padding(top = 8.dp), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextAction("Cancelar", onDismiss, color = c.t2)
                TextAction(confirm, onConfirm, color = c.neg)
            }
        }
    }
}
