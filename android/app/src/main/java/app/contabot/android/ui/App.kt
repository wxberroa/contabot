package app.contabot.android.ui

import androidx.activity.compose.BackHandler
import androidx.compose.animation.AnimatedVisibility
import androidx.compose.animation.fadeIn
import androidx.compose.animation.fadeOut
import androidx.compose.animation.slideInVertically
import androidx.compose.animation.slideOutVertically
import androidx.compose.foundation.background
import androidx.compose.foundation.border
import androidx.compose.foundation.layout.Arrangement
import androidx.compose.foundation.layout.Box
import androidx.compose.foundation.layout.Column
import androidx.compose.foundation.layout.Row
import androidx.compose.foundation.layout.fillMaxSize
import androidx.compose.foundation.layout.fillMaxWidth
import androidx.compose.foundation.layout.height
import androidx.compose.foundation.layout.navigationBarsPadding
import androidx.compose.foundation.layout.offset
import androidx.compose.foundation.layout.padding
import androidx.compose.foundation.layout.size
import androidx.compose.foundation.layout.statusBarsPadding
import androidx.compose.foundation.shape.CircleShape
import androidx.compose.foundation.shape.RoundedCornerShape
import androidx.compose.runtime.Composable
import androidx.compose.runtime.DisposableEffect
import androidx.compose.runtime.LaunchedEffect
import androidx.compose.runtime.SideEffect
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateListOf
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.remember
import androidx.compose.runtime.setValue
import androidx.compose.ui.Alignment
import androidx.compose.ui.Modifier
import androidx.compose.ui.draw.clip
import androidx.compose.ui.draw.shadow
import androidx.compose.ui.graphics.Color
import androidx.compose.ui.platform.LocalContext
import androidx.compose.ui.platform.LocalView
import androidx.compose.ui.semantics.Role
import androidx.compose.ui.unit.dp
import androidx.core.view.WindowCompat
import app.contabot.android.AppViewModel
import app.contabot.android.PaymentQueue
import app.contabot.android.PaymentState
import app.contabot.android.QueuedPayment
import app.contabot.android.Route
import app.contabot.android.data.Tx
import app.contabot.android.ui.screens.AccountDetailScreen
import app.contabot.android.ui.screens.AccountsScreen
import app.contabot.android.ui.screens.CategorizeScreen
import app.contabot.android.ui.screens.ChatScreen
import app.contabot.android.ui.screens.ConnectScreen
import app.contabot.android.ui.screens.HomeScreen
import app.contabot.android.ui.screens.CategoriesScreen
import app.contabot.android.ui.screens.SettingsScreen
import app.contabot.android.ui.screens.StatsScreen
import app.contabot.android.ui.screens.TransactionsScreen
import app.contabot.android.ui.screens.TxSheet
import app.contabot.android.ui.screens.listenerEnabled
import kotlinx.coroutines.delay

private enum class Tab(val label: String, val icon: String) {
    Home("Resumen", "dash"), Accounts("Cuentas", "card"), Transactions("Movimientos", "swap"), Stats("Estadísticas", "chart")
}

private sealed interface Overlay {
    data object Settings : Overlay
    data object Chat : Overlay
    data object Categorize : Overlay
    data object Categories : Overlay
    data class Account(val id: String) : Overlay
}

private sealed interface Editor {
    data object New : Editor
    data class Edit(val tx: Tx) : Editor
}

@Composable
fun ContabotApp(vm: AppViewModel, linkServer: String = "", linkToken: String = "") {
    val dark = when (vm.themeMode) { "dark" -> true; "light" -> false; else -> null }
    ContabotTheme(dark) {
        val c = CTheme.c
        // Iconos de las barras del sistema legibles sobre el lienzo.
        val view = LocalView.current
        SideEffect {
            val window = (view.context as android.app.Activity).window
            WindowCompat.getInsetsController(window, view).apply { isAppearanceLightStatusBars = !c.dark; isAppearanceLightNavigationBars = !c.dark }
        }
        // Con PIN, la pantalla no se ve en «recientes» ni se puede capturar.
        SideEffect {
            val window = (view.context as android.app.Activity).window
            if (vm.pinEnabled) window.addFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE) else window.clearFlags(android.view.WindowManager.LayoutParams.FLAG_SECURE)
        }
        androidx.compose.runtime.CompositionLocalProvider(LocalHideBalances provides vm.hideBalances) {
            Box(Modifier.fillMaxSize().background(c.bg)) {
                if (!vm.connected) ConnectScreen(vm, linkServer, linkToken) else Shell(vm)
                if (vm.connected && vm.locked) LockScreen(vm)
            }
        }
    }
}

@Composable
private fun Shell(vm: AppViewModel) {
    val c = CTheme.c
    val context = LocalContext.current
    var tab by remember { mutableStateOf(Tab.Home) }
    var overlay by remember { mutableStateOf<Overlay?>(null) }
    var editor by remember { mutableStateOf<Editor?>(null) }
    val payments = remember { mutableStateListOf<QueuedPayment>() }

    // Un aviso tocado lleva a su pantalla. Los movimientos se buscan entre los cargados (se recargan al llegar).
    val route = vm.pendingRoute
    val txs = vm.transactions.data
    LaunchedEffect(route, txs) {
        when (route) {
            null -> {}
            Route.Home -> { tab = Tab.Home; overlay = null; vm.routeHandled() }
            Route.New -> { if (vm.canWrite) editor = Editor.New; vm.routeHandled() }
            is Route.Account -> { overlay = Overlay.Account(route.id); vm.routeHandled() }
            is Route.Transaction -> txs?.firstOrNull { it.id == route.id }?.let { tab = Tab.Transactions; overlay = null; editor = Editor.Edit(it); vm.routeHandled() }
        }
    }

    // Datos al entrar y al volver a la app.
    androidx.lifecycle.compose.LifecycleResumeEffect(Unit) { vm.refresh(force = false); onPauseOrDispose { } }

    // Los pagos detectados cambian desde el servicio y el worker: la pantalla se entera sola.
    DisposableEffect(Unit) {
        val queue = PaymentQueue.get(context)
        fun load() { payments.clear(); payments.addAll(queue.all()) }
        load()
        queue.onChange = { android.os.Handler(android.os.Looper.getMainLooper()).post { load() } }
        onDispose { queue.onChange = null }
    }
    val installedVersion = remember { runCatching { context.packageManager.getPackageInfo(context.packageName, 0).versionName }.getOrNull() }
    val attention = !listenerEnabled(context) || payments.any { it.state == PaymentState.REVIEW } || vm.update?.newerThan(installedVersion) != null

    BackHandler(enabled = overlay != null || tab != Tab.Home) { if (overlay != null) overlay = null else tab = Tab.Home }

    Box(Modifier.fillMaxSize()) {
        Column(Modifier.fillMaxSize().statusBarsPadding()) {
            Banner(vm)
            Box(Modifier.weight(1f)) {
                when (val o = overlay) {
                    Overlay.Settings -> SettingsScreen(vm, payments, onCategories = { overlay = Overlay.Categories }, onBack = { overlay = null })
                    Overlay.Categories -> CategoriesScreen(vm, onBack = { overlay = Overlay.Settings })
                    Overlay.Chat -> ChatScreen(vm, onBack = { overlay = null })
                    Overlay.Categorize -> CategorizeScreen(vm, onBack = { overlay = null })
                    is Overlay.Account -> AccountDetailScreen(vm, o.id, onBack = { overlay = null }, onEdit = { editor = Editor.Edit(it) })
                    null -> when (tab) {
                        Tab.Home -> HomeScreen(vm, attention, { overlay = Overlay.Settings }, { overlay = Overlay.Chat }, { overlay = Overlay.Account(it) }, { tab = Tab.Transactions }, { tab = Tab.Stats }, { editor = Editor.Edit(it) })
                        Tab.Accounts -> AccountsScreen(vm) { overlay = Overlay.Account(it) }
                        Tab.Transactions -> TransactionsScreen(vm, onCategorize = { overlay = Overlay.Categorize }) { editor = Editor.Edit(it) }
                        Tab.Stats -> StatsScreen(vm)
                    }
                }
            }
        }

        if (overlay != Overlay.Settings && overlay != Overlay.Chat && overlay != Overlay.Categorize && overlay != Overlay.Categories) TabBar(tab, onTab = { tab = it; overlay = null }, onAdd = { if (vm.canWrite) editor = Editor.New else vm.message = "Este dispositivo no puede crear movimientos. Vincula la app otra vez con ese permiso." }, Modifier.align(Alignment.BottomCenter))

        // Aviso breve (Snackbar de la web): sube desde abajo y se va solo.
        val msg = vm.message
        LaunchedEffect(msg) { if (msg != null) { delay(2800); vm.message = null } }
        AnimatedVisibility(msg != null, Modifier.align(Alignment.BottomCenter).padding(bottom = 104.dp).navigationBarsPadding(), enter = fadeIn() + slideInVertically { it / 2 }, exit = fadeOut() + slideOutVertically { it / 2 }) {
            Box(Modifier.clip(RoundedCornerShape(12.dp)).background(c.t1).padding(horizontal = 16.dp, vertical = 12.dp)) { T(msg ?: "", Type.bodyStrong, c.bg, maxLines = 2) }
        }
    }

    editor?.let { e -> TxSheet(vm, (e as? Editor.Edit)?.tx) { editor = null } }
}

/** Estado de la conexión: token revocado o sin red, con la salida a mano. */
@Composable
private fun Banner(vm: AppViewModel) {
    if (vm.tokenInvalid) Box(Modifier.padding(horizontal = 20.dp, vertical = 8.dp)) {
        Column(verticalArrangement = Arrangement.spacedBy(4.dp)) {
            Notice("El token de este dispositivo ya no es válido (se revocó o caducó). Vincula la app otra vez desde Mi perfil → App móvil.")
            TextAction("Vincular otra vez", { vm.disconnect() })
        }
    } else if (vm.offline) Box(Modifier.padding(horizontal = 20.dp, vertical = 8.dp)) { Notice("Sin conexión con el servidor. Se muestran los últimos datos.", Tone.Neutral) }
}

/** Barra de pestañas inferior con el botón + central elevado (el FAB móvil de la web). */
@Composable
private fun TabBar(selected: Tab, onTab: (Tab) -> Unit, onAdd: () -> Unit, modifier: Modifier = Modifier) {
    val c = CTheme.c
    Box(modifier.fillMaxWidth()) {
        Row(Modifier.fillMaxWidth().background(c.bg1).border(1.dp, c.line).navigationBarsPadding().height(64.dp), verticalAlignment = Alignment.CenterVertically) {
            TabItem(Tab.Home, selected, onTab, Modifier.weight(1f)); TabItem(Tab.Accounts, selected, onTab, Modifier.weight(1f))
            Box(Modifier.weight(1f))
            TabItem(Tab.Transactions, selected, onTab, Modifier.weight(1f)); TabItem(Tab.Stats, selected, onTab, Modifier.weight(1f))
        }
        Box(
            Modifier.align(Alignment.TopCenter).padding(top = 0.dp).size(56.dp).offset9(-16).shadow(12.dp, CircleShape, ambientColor = c.acc, spotColor = c.acc)
                .clip(CircleShape).background(c.acc).pressable(onAdd, role = Role.Button),
            contentAlignment = Alignment.Center,
        ) { Ico("plus", c.accInk, 26.dp) }
    }
}

private fun Modifier.offset9(y: Int) = this.then(Modifier.padding(top = 0.dp)).offset(y = y.dp)

@Composable
private fun TabItem(tab: Tab, selected: Tab, onTab: (Tab) -> Unit, modifier: Modifier) {
    val c = CTheme.c
    val on = tab == selected
    Column(modifier.height(64.dp).pressable({ onTab(tab) }, role = Role.Tab), horizontalAlignment = Alignment.CenterHorizontally, verticalArrangement = Arrangement.Center) {
        Ico(tab.icon, if (on) c.acc else c.t3, 22.dp)
        T(tab.label, Type.label.copy(fontSize = androidx.compose.ui.unit.TextUnit(11f, androidx.compose.ui.unit.TextUnitType.Sp), letterSpacing = androidx.compose.ui.unit.TextUnit(0f, androidx.compose.ui.unit.TextUnitType.Sp)), if (on) c.acc else c.t3, maxLines = 1, modifier = Modifier.padding(top = 3.dp))
    }
}
