package app.contabot.android.ui.screens

import app.contabot.android.i18n.Tr
import android.content.ComponentName
import android.content.Context
import android.content.Intent
import android.net.Uri
import android.provider.Settings
import androidx.activity.compose.rememberLauncherForActivityResult
import androidx.activity.result.contract.ActivityResultContracts
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.FlowRow
import androidx.compose.foundation.layout.ExperimentalLayoutApi
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.heightIn
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.rememberScrollState
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.foundation.verticalScroll
import androidx.compose.runtime.Composable
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.unit.dp
import androidx.compose.ui.unit.sp
import androidx.lifecycle.compose.LifecycleResumeEffect
import app.contabot.android.AppViewModel
import app.contabot.android.AlertsWorker
import app.contabot.android.LiveService
import app.contabot.android.PaymentListenerService
import app.contabot.android.PaymentQueue
import app.contabot.android.PaymentState
import app.contabot.android.Pairing
import app.contabot.android.QueuedPayment
import app.contabot.android.SecureStore
import app.contabot.android.SyncWorker
import app.contabot.android.data.Scope
import app.contabot.android.ui.*
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.withContext

fun listenerEnabled(context: Context): Boolean {
    val enabled = Settings.Secure.getString(context.contentResolver, "enabled_notification_listeners") ?: return false
    val me = ComponentName(context, PaymentListenerService::class.java).flattenToString()
    return enabled.split(':').any { it == me }
}

private val nativeScopes = listOf(
    Scope.AccountsRead, Scope.CategoriesRead, Scope.TransactionsRead, Scope.StatsRead, Scope.SummaryRead,
    Scope.TransactionsWrite, Scope.TransactionsUpdate, Scope.TransactionsDelete, Scope.AiChat,
)

private fun scopeLabel(s: String) = when (s) {
    Scope.AccountsRead -> "Cuentas"; Scope.CategoriesRead -> "Categorías"; Scope.TransactionsRead -> "Leer movimientos"
    Scope.StatsRead -> "Estadísticas"; Scope.SummaryRead -> "Resumen"; Scope.TransactionsWrite -> "Crear movimientos"
    Scope.TransactionsUpdate -> "Editar movimientos"; Scope.TransactionsDelete -> "Eliminar movimientos"; "accounts:write" -> "Gestionar cuentas"
    Scope.AiChat -> "Preguntar a la IA"
    Scope.CategoriesWrite -> "Gestionar categorías"
    else -> s
}

/** Ajustes propios de la app: servidor y permisos del token, apariencia y lectura de pagos del móvil. */
@OptIn(ExperimentalLayoutApi::class)
@Composable
fun SettingsScreen(vm: AppViewModel, payments: List<QueuedPayment>, onCategories: () -> Unit, onBack: () -> Unit) {
    val c = CTheme.c
    val context = LocalContext.current
    val store = vm.store
    var listening by remember { mutableStateOf(listenerEnabled(context)) }
    LifecycleResumeEffect(Unit) { listening = listenerEnabled(context); onPauseOrDispose { } }

    var watched by remember { mutableStateOf(store.watchedPackages) }
    var defaultName by remember { mutableStateOf(store.defaultAccountName) }
    var pickApps by remember { mutableStateOf(false) }
    var pickAccount by remember { mutableStateOf(false) }
    var confirmDisconnect by remember { mutableStateOf(false) }
    var alerts by remember { mutableStateOf(store.alertsEnabled && AlertsWorker.canNotify(context)) }
    val askNotifications = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        alerts = granted; store.alertsEnabled = granted; AlertsWorker.sync(context, granted)
        if (!granted) vm.message = "Sin el permiso de notificaciones de Android no se pueden mostrar los avisos."
    }
    var live by remember { mutableStateOf(store.liveEnabled && AlertsWorker.canNotify(context)) }
    val askLive = rememberLauncherForActivityResult(ActivityResultContracts.RequestPermission()) { granted ->
        live = granted; store.liveEnabled = granted; LiveService.sync(context, granted)
        if (!granted) vm.message = "Sin el permiso de notificaciones de Android no se pueden mostrar los avisos."
    }
    var payNotice by remember { mutableStateOf(store.paymentNotices) }
    val queue = PaymentQueue.get(context)
    val server = store.server ?: ""

    Column(Modifier.fillMaxSize().verticalScroll(rememberScrollState()).navigationBarsPadding().padding(bottom = 32.dp)) {
        TopBar("Ajustes", onBack = onBack)
        Column(Modifier.padding(horizontal = 20.dp), verticalArrangement = Arrangement.spacedBy(20.dp)) {

            Section("Servidor") {
                Card { Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) { Lbl("Conectado a"); Money(Pairing.displayName(server), Type.bodyStrong, modifier = Modifier.padding(top = 2.dp)) }
                        Pill(if (vm.tokenInvalid) "Token no válido" else if (vm.offline) "Sin conexión" else "Conectado", if (vm.tokenInvalid) Tone.Warn else if (vm.offline) Tone.Neutral else Tone.Ok)
                    }
                    vm.token?.let { t ->
                        Hairline()
                        Lbl("Token de este dispositivo")
                        T(t.name, Type.body, c.t2)
                        FlowRow(horizontalArrangement = Arrangement.spacedBy(6.dp), verticalArrangement = Arrangement.spacedBy(6.dp)) {
                            t.scopes.sorted().forEach { Pill(scopeLabel(it), Tone.Neutral) }
                        }
                        val missing = nativeScopes.filter { !t.can(it) }
                        if (missing.isNotEmpty()) Notice(
                            Tr.f("Este token no tiene: {0}. Esas partes de la app no funcionarán. ", missing.joinToString(", ") { Tr.t(scopeLabel(it)).lowercase() }) +
                                Tr.t("Genera un código nuevo en Mi perfil → App móvil y vincula otra vez."), Tone.Neutral,
                        )
                    }
                    if (Pairing.isInsecure(server)) Notice("Esta dirección usa http (sin cifrar). Úsala solo en tu red de casa; fuera, publica Contabot con HTTPS.", Tone.Warn)
                } }
            }

            Section("Categorías") {
                Card(onClick = onCategories) { Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        T("Tus categorías", Type.bodyStrong)
                        T(if (vm.canManageCategories) "Crea, edita o elimina las categorías de gasto." else "Consúltalas aquí. Para crearlas o editarlas, vincula la app otra vez con el permiso «Gestionar categorías».", Type.meta, c.t3, modifier = Modifier.padding(top = 2.dp))
                    }
                    Ico("chevron", c.t3, 18.dp)
                } }
            }

            Section("Apariencia") {
                Segmented(listOf("system" to "Sistema", "dark" to "Oscuro", "light" to "Claro"), vm.themeMode, { vm.setTheme(it) })
            }

            Section("Pagos del móvil") {
                Card { Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    Row(verticalAlignment = Alignment.CenterVertically) {
                        Column(Modifier.weight(1f)) {
                            T(if (listening) "Leyendo notificaciones de pago" else "Falta el acceso a notificaciones", Type.bodyStrong)
                            T("Contabot registra solo los pagos de las apps que elijas; el resto se ignora sin leerse.", Type.meta, c.t3)
                        }
                        Pill(if (listening) "Activo" else "Inactivo", if (listening) Tone.Ok else Tone.Warn)
                    }
                    if (!listening) {
                        Notice("Si instalaste la app desde un archivo APK, Android puede bloquear el permiso: abre Ajustes → Apps → Contabot → ⋮ → «Permitir ajustes restringidos» y vuelve aquí.", Tone.Neutral)
                        PrimaryButton("Conceder acceso", { context.startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) })
                    }
                } }
                Card(onClick = { pickApps = true }) { Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) { Lbl("Qué se lee"); T(if (watched.isEmpty()) "Ninguna app" else watched.joinToString(", ") { appLabel(context, it) }, Type.bodyStrong, modifier = Modifier.padding(top = 2.dp)) }
                    Ico("chevron", c.t3, 18.dp)
                } }
                Card(onClick = { pickAccount = true }) { Row(verticalAlignment = Alignment.CenterVertically) {
                    Column(Modifier.weight(1f)) {
                        Lbl("Cuenta predeterminada"); T(defaultName ?: "Sin elegir", Type.bodyStrong, modifier = Modifier.padding(top = 2.dp))
                        T("Se usa cuando el aviso no indica la tarjeta. Si la indica (••4321), Contabot la busca por sus últimos 4 dígitos.", Type.meta, c.t3, modifier = Modifier.padding(top = 2.dp))
                    }
                    Ico("chevron", c.t3, 18.dp)
                } }
            }

            Section("Privacidad") {
                var pinDialog by remember { mutableStateOf<String?>(null) }
                Card { Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    T("Ocultar saldos", Type.bodyStrong)
                    T("Muestra «••••» en lugar de los importes, para abrir la app en público.", Type.meta, c.t3)
                    Segmented(listOf(false to "Visibles", true to "Ocultos"), vm.hideBalances, { vm.enableHideBalances(it) })
                } }
                Card { Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    T("Bloqueo con PIN", Type.bodyStrong)
                    T("Pide un PIN al abrir la app y al volver tras unos segundos fuera. Además, la pantalla no sale en las apps recientes ni se puede capturar.", Type.meta, c.t3)
                    if (!vm.pinEnabled) GhostButton("Crear PIN", { pinDialog = "create" })
                    else {
                        val activity = context as? androidx.fragment.app.FragmentActivity
                        if (activity != null && app.contabot.android.lock.Biometrics.available(activity))
                            Segmented(listOf(false to "Solo PIN", true to "PIN o huella/cara"), vm.biometric, { vm.enableBiometric(it) })
                        GhostButton("Quitar PIN", { pinDialog = "remove" })
                    }
                } }
                pinDialog?.let { mode -> PinDialog(vm, mode == "create") { pinDialog = null } }
            }

            Section("Avisos") {
                Card { Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    T("Presupuestos y pagos", Type.bodyStrong)
                    T("Una notificación cuando un presupuesto llega al 80 % o al 100 %, y antes de que venza un pago recurrente o la fecha límite de una tarjeta. De 8:00 a 21:00, una sola vez cada aviso.", Type.meta, c.t3)
                    Segmented(listOf(false to "Desactivados", true to "Activados"), alerts, { want ->
                        if (!want) { alerts = false; store.alertsEnabled = false; AlertsWorker.sync(context, false) }
                        else if (AlertsWorker.canNotify(context)) { alerts = true; store.alertsEnabled = true; AlertsWorker.sync(context, true) }
                        else askNotifications.launch(android.Manifest.permission.POST_NOTIFICATIONS)
                    })
                    if (!vm.can(Scope.SummaryRead)) Notice("Este token no puede leer el resumen, así que no habrá avisos. Vincula la app otra vez con ese permiso.", Tone.Neutral)
                } }
            }

            Section("Tiempo real") {
                Card { Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    T("Avisos de tu servidor al instante", Type.bodyStrong)
                    T("Mantiene una conexión con tu servidor (sin Google) para recibir sus avisos de pagos y presupuestos en el momento. Android muestra un aviso fijo y discreto mientras esté activa. En el servidor, crea un canal «App Android» en Notificaciones. Si usas esto, apaga «Presupuestos y pagos» de arriba para no verlos dos veces.", Type.meta, c.t3)
                    Segmented(listOf(false to "Desactivados", true to "Activados"), live, { want ->
                        if (!want) { live = false; store.liveEnabled = false; LiveService.sync(context, false) }
                        else if (AlertsWorker.canNotify(context)) { live = true; store.liveEnabled = true; store.liveLastId = 0L; LiveService.sync(context, true) }
                        else askLive.launch(android.Manifest.permission.POST_NOTIFICATIONS)
                    })
                    if (live) T(when (LiveService.status) {
                        LiveService.Status.Connected -> "Conectado a tu servidor."
                        LiveService.Status.Connecting -> "Conectando…"
                        LiveService.Status.Waiting -> "Sin conexión; reintentando."
                        LiveService.Status.Off -> "Iniciando…"
                    }, Type.meta, c.t3)
                } }
                Card { Column(verticalArrangement = Arrangement.spacedBy(10.dp)) {
                    T("Pago registrado", Type.bodyStrong)
                    T("Cuando un pago leído de Wallet queda en Contabot, una notificación con un atajo para ponerle categoría.", Type.meta, c.t3)
                    Segmented(listOf(false to "No avisar", true to "Avisar"), payNotice, { want -> payNotice = want; store.paymentNotices = want })
                } }
            }

            Section("Pagos detectados") {
                if (payments.isEmpty()) Card { T("Aún no se ha detectado ningún pago. Cuando pagues con el móvil aparecerá aquí.", Type.body, c.t3) }
                else {
                    payments.take(20).forEach { PaymentCard(it, context, queue, store, vm) }
                    if (queue.pending().isNotEmpty()) GhostButton("Enviar pendientes ahora", { SyncWorker.enqueue(context) })
                }
            }

            Section("Cuenta") {
                val installed = remember { runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull() }
                vm.update?.newerThan(installed)?.let { latest ->
                    Card {
                        T(Tr.f("Hay una versión nueva de la app: {0}", latest), Type.body, c.t1)
                        T(Tr.f("Tienes la {0}. Descárgala e instálala sobre esta: conserva tus datos.", installed ?: "?"), Type.meta, c.t3)
                        val link = vm.update?.apkUrl ?: vm.update?.releaseUrl
                        if (link != null) GhostButton("Descargar", { runCatching { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(link))) } })
                    }
                }
                GhostButton("Abrir Contabot en el navegador", { runCatching { context.startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(server))) } })
                GhostButton("Cambiar de servidor", { confirmDisconnect = true }, danger = true)
                val version = remember { runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull() ?: "" }
                T(Tr.f("Contabot Android {0} · Código abierto", version), Type.meta, c.t3, Modifier.fillMaxWidth(), align = androidx.compose.ui.text.style.TextAlign.Center)
            }
        }
    }

    if (pickApps) AppPicker(context, watched, { watched = it; store.watchedPackages = it; pickApps = false }) { pickApps = false }
    if (pickAccount) {
        val own = vm.ownAccounts
        ChoiceSheet("Cuenta predeterminada", own.map { it.id to "${it.name} (${it.currency})" }, store.defaultAccountId, { id ->
            own.firstOrNull { it.id == id }?.let { store.setDefaultAccount(it.id, it.name); defaultName = it.name }
            pickAccount = false
        }) { pickAccount = false }
    }
    if (confirmDisconnect) {
        val pending = queue.pending().size
        ConfirmDialog(
            "Cambiar de servidor",
            Tr.t("Se olvidará el token de este servidor.") + (if (pending > 0) Tr.f(" Los {0} pagos pendientes de enviar se descartarán.", pending) else "") +
                Tr.t("\n\nPara dejar de usar este dispositivo del todo, revoca también su token en Contabot (Mi perfil → Tokens de API)."),
            "Desconectar", { confirmDisconnect = false; vm.disconnect() },
        ) { confirmDisconnect = false }
    }
}

@Composable
private fun Section(title: String, content: @Composable () -> Unit) {
    Column(verticalArrangement = Arrangement.spacedBy(10.dp)) { Lbl(title, CTheme.c.t2); content() }
}

private fun appLabel(context: Context, pkg: String): String = try {
    context.packageManager.getApplicationLabel(context.packageManager.getApplicationInfo(pkg, 0)).toString()
} catch (e: android.content.pm.PackageManager.NameNotFoundException) {
    if (pkg == SecureStore.GOOGLE_WALLET) "Google Wallet" else pkg
}

@Composable
private fun PaymentCard(p: QueuedPayment, context: Context, queue: PaymentQueue, store: SecureStore, vm: AppViewModel) {
    val c = CTheme.c
    val (label, tone) = when (p.state) {
        PaymentState.SENT -> "Enviado" to Tone.Ok
        PaymentState.PENDING -> "Pendiente" to Tone.Neutral
        PaymentState.REVIEW -> "Revisar" to Tone.Warn
        PaymentState.UNPARSED -> "Sin interpretar" to Tone.Neutral
    }
    Card { Column(verticalArrangement = Arrangement.spacedBy(6.dp)) {
        Row(verticalAlignment = Alignment.CenterVertically) {
            if (p.state == PaymentState.UNPARSED) T(appLabel(context, p.source), Type.meta, c.t3, Modifier.weight(1f))
            else Money((if (p.isIncome) "+" else "−") + p.amount.toPlainString() + (p.currency?.let { " $it" } ?: ""), Type.title, if (p.isIncome) c.acc else c.t1, Modifier.weight(1f))
            Pill(label, tone)
        }
        if (p.state == PaymentState.UNPARSED) T(p.raw ?: "", Type.body, c.t2, maxLines = 4)
        else T(p.merchant + (p.cardLast4?.let { " · ••$it" } ?: ""), Type.body, c.t1)
        p.message?.let { T(it, Type.meta, c.neg) }
        if (p.state == PaymentState.REVIEW) Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            if (p.duplicate) TextAction("Registrar igualmente", {
                queue.update(p.id) { it.copy(state = PaymentState.PENDING, message = null, duplicate = false, allowDuplicate = true) }
                SyncWorker.enqueue(context)
            }) else TextAction("Reintentar", {
                queue.update(p.id) { it.copy(state = PaymentState.PENDING, message = null, accountId = if (it.cardLast4 == null) store.defaultAccountId else null) }
                SyncWorker.enqueue(context)
            })
            TextAction(if (p.duplicate) "Es un duplicado: descartar" else "Descartar", { queue.remove(p.id) }, color = c.neg)
        }
        if (p.state == PaymentState.UNPARSED) Row(horizontalArrangement = Arrangement.spacedBy(8.dp)) {
            // Tras una versión que entiende más avisos, se puede volver a intentar con el texto guardado.
            TextAction("Volver a interpretar", {
                val fixed = PaymentListenerService.reparse(p, store)
                if (fixed == null) vm.message = "Sigue sin reconocerse como un pago."
                else { queue.update(p.id) { fixed }; if (fixed.state == PaymentState.PENDING) SyncWorker.enqueue(context) }
            })
            TextAction("Descartar", { queue.remove(p.id) }, color = c.neg)
        }
    } }
}

@Composable
private fun AppPicker(context: Context, selected: Set<String>, onSave: (Set<String>) -> Unit, onDismiss: () -> Unit) {
    val c = CTheme.c
    var apps by remember { mutableStateOf<List<Pair<String, String>>?>(null) }
    var chosen by remember { mutableStateOf(selected) }
    LaunchedEffect(Unit) {
        apps = withContext(Dispatchers.IO) {
            val launcher = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
            context.packageManager.queryIntentActivities(launcher, 0)
                .map { it.activityInfo.packageName to it.loadLabel(context.packageManager).toString() }
                .distinctBy { it.first }.filter { it.first != context.packageName }.sortedBy { it.second.lowercase() }
        }
    }
    Sheet(onDismiss) {
        Column(Modifier.fillMaxWidth().navigationBarsPadding()) {
            T("Apps cuyas notificaciones se leen", Type.title, modifier = Modifier.padding(horizontal = 20.dp, vertical = 8.dp))
            Column(Modifier.weight(1f, fill = false).heightIn(max = 480.dp).verticalScroll(rememberScrollState())) {
                val list = apps
                if (list == null) Box(Modifier.padding(20.dp)) { Skeleton() }
                else list.forEach { (pkg, label) ->
                    val on = pkg in chosen
                    Row(Modifier.fillMaxWidth().heightIn(min = 52.dp).pressable({ chosen = if (on) chosen - pkg else chosen + pkg }).padding(horizontal = 20.dp), verticalAlignment = Alignment.CenterVertically) {
                        T(label, Type.body.copy(fontSize = 16.sp), if (on) c.acc else c.t1, Modifier.weight(1f), 1)
                        if (on) Ico("check", c.acc, 20.dp)
                    }
                }
            }
            Box(Modifier.padding(20.dp)) { PrimaryButton("Guardar", { onSave(chosen) }) }
        }
    }
}


/** Crear un PIN (dos veces) o quitarlo (escribiendo el actual). */
@Composable
private fun PinDialog(vm: AppViewModel, creating: Boolean, onDismiss: () -> Unit) {
    val c = CTheme.c
    var first by remember { mutableStateOf("") }
    var second by remember { mutableStateOf("") }
    var error by remember { mutableStateOf<String?>(null) }
    val digits = androidx.compose.foundation.text.KeyboardOptions(keyboardType = androidx.compose.ui.text.input.KeyboardType.NumberPassword)
    val hidden = androidx.compose.ui.text.input.PasswordVisualTransformation()

    androidx.compose.ui.window.Dialog(onDismiss) {
        Column(Modifier.clip(RoundedCornerShape(20.dp)).background(c.bg1).border(1.dp, c.line, RoundedCornerShape(20.dp)).padding(20.dp), verticalArrangement = Arrangement.spacedBy(12.dp)) {
            T(if (creating) "Crear PIN" else "Quitar PIN", Type.title)
            T(if (creating) Tr.f("De {0} a {1} dígitos. Si lo olvidas, tendrás que desvincular y volver a vincular la app.", app.contabot.android.lock.AppLock.MIN_PIN, app.contabot.android.lock.AppLock.MAX_PIN) else "Escribe tu PIN actual para quitarlo.", Type.body, c.t2)
            Field(if (creating) "PIN" else "PIN actual", first, { first = it.filter(Char::isDigit).take(app.contabot.android.lock.AppLock.MAX_PIN) }, keyboard = digits, visual = hidden)
            if (creating) Field("Repite el PIN", second, { second = it.filter(Char::isDigit).take(app.contabot.android.lock.AppLock.MAX_PIN) }, keyboard = digits, visual = hidden)
            error?.let { T(it, Type.meta, c.neg) }
            Row(Modifier.fillMaxWidth().padding(top = 4.dp), horizontalArrangement = Arrangement.spacedBy(8.dp, Alignment.End)) {
                TextAction("Cancelar", onDismiss, color = c.t2)
                TextAction(if (creating) "Guardar" else "Quitar", {
                    when {
                        creating && !app.contabot.android.lock.AppLock.isValidPin(first) -> error = Tr.f("El PIN debe tener de {0} a {1} dígitos.", app.contabot.android.lock.AppLock.MIN_PIN, app.contabot.android.lock.AppLock.MAX_PIN)
                        creating && first != second -> error = "Los dos PIN no coinciden."
                        creating -> { vm.setPin(first); onDismiss() }
                        vm.removePin(first) -> onDismiss()
                        else -> error = "PIN incorrecto"
                    }
                }, color = c.acc)
            }
        }
    }
}
