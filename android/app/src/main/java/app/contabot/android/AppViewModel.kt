package app.contabot.android

import android.app.Application
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.lifecycle.AndroidViewModel
import androidx.lifecycle.viewModelScope
import app.contabot.android.data.Account
import app.contabot.android.data.Api
import app.contabot.android.data.AppUpdate
import app.contabot.android.data.Call
import app.contabot.android.lock.AppLock
import app.contabot.android.widget.SummaryWidget
import app.contabot.android.widget.WidgetSnapshot
import app.contabot.android.data.OfflineRules
import app.contabot.android.data.OfflineTx
import app.contabot.android.data.Budgets
import app.contabot.android.data.Category
import app.contabot.android.data.ChatModels
import app.contabot.android.data.ChatProposal
import app.contabot.android.data.TxType
import app.contabot.android.data.ChatTurn
import app.contabot.android.data.Fmt
import app.contabot.android.data.Scope
import app.contabot.android.data.Stats
import app.contabot.android.data.Summary
import app.contabot.android.data.TokenInfo
import app.contabot.android.data.Upcoming
import app.contabot.android.data.Tx
import app.contabot.android.data.TxDraft
import kotlinx.coroutines.Dispatchers
import kotlinx.coroutines.launch
import kotlinx.coroutines.withContext

/** Estado de una carga: los datos que ya hay se conservan mientras se refresca (nada parpadea en blanco). */
data class Res<T>(val data: T? = null, val loading: Boolean = false, val error: String? = null, val denied: Boolean = false)

/**
 * Estado de la app nativa. Todo cuelga de la API v1 con el token de este dispositivo; los permisos del token deciden
 * qué se ofrece (sin «Editar» si no puede editar, etc.).
 */
class AppViewModel(app: Application) : AndroidViewModel(app) {
    private companion object { const val PAGE = 40 }

    val store = SecureStore(app)

    /** Destino pedido desde una notificación; la pantalla principal lo consume y lo deja en null. */
    var pendingRoute by mutableStateOf<Route?>(null); private set
    fun openRoute(route: Route) { pendingRoute = route; if (route is Route.Transaction) refresh(force = true) }
    fun routeHandled() { pendingRoute = null }

    var connected by mutableStateOf(store.isConnected); private set
    var token by mutableStateOf<TokenInfo?>(null); private set
    /** El servidor dijo 401: el token ya no vale y hay que vincular otra vez. */
    var tokenInvalid by mutableStateOf(false); private set
    var offline by mutableStateOf(false); private set

    /** Aviso de versión nueva (solo informativo); null mientras no se sepa. Un fallo aquí no molesta a nadie. */
    var update by mutableStateOf<AppUpdate?>(null); private set
    var accounts by mutableStateOf(Res<List<Account>>()); private set
    var categories by mutableStateOf(Res<List<Category>>()); private set
    var summary by mutableStateOf(Res<Summary>()); private set
    var transactions by mutableStateOf(Res<List<Tx>>()); private set
    var budgets by mutableStateOf(Res<Budgets>()); private set
    var upcoming by mutableStateOf(Res<Upcoming>()); private set
    var stats by mutableStateOf(Res<Stats>()); private set
    var accountTx by mutableStateOf(Res<List<Tx>>()); private set

    /** Moneda elegida para Resumen y Estadísticas (null = la que decide el servidor). */
    var currency by mutableStateOf<String?>(null); private set
    var statsMonths by mutableStateOf(6); private set

    var themeMode by mutableStateOf(store.themeMode); private set
    var message by mutableStateOf<String?>(null)

    // Conexión
    var connecting by mutableStateOf(false); private set
    var connectError by mutableStateOf<String?>(null); private set

    private var lastRefresh = 0L

    private fun api(): Api? = store.server?.let { s -> store.token?.let { Api(s, it) } }

    fun can(scope: String) = token?.can(scope) ?: false

    // -- carga -------------------------------------------------------------------------------------------------------

    /** Refresca lo principal. [force] = el usuario tiró para recargar. */
    fun refresh(force: Boolean = true) {
        val api = api() ?: return
        // Al volver a la app no se recarga si acaba de hacerse (el servidor limita las peticiones por token).
        val now = System.currentTimeMillis()
        if (!force && now - lastRefresh < 20_000) return
        lastRefresh = now
        viewModelScope.launch {
            val info = io { api.tokenInfo() }
            if (!handle(info)) return@launch
            token = (info as? Call.Ok)?.value
            (info as? Call.Ok)?.value?.let { store.profileLanguage = it.language }
            (io { api.currencies() } as? Call.Ok)?.let { Fmt.load(it.value) }
            (io { api.updates() } as? Call.Ok)?.let { update = it.value }
            loadAccounts(api); loadCategories(api); loadSummary(api); loadTransactions(api)
            loadPlanning(api)
        }
    }

    fun refreshAccountsOnly() { api()?.let { a -> viewModelScope.launch { loadAccounts(a) } } }

    private suspend fun loadAccounts(api: Api) { accounts = accounts.copy(loading = true); accounts = result(accounts, io { api.accounts() }) }
    private suspend fun loadCategories(api: Api) { categories = categories.copy(loading = true); categories = result(categories, io { api.categories() }) }
    private suspend fun loadSummary(api: Api) {
        summary = summary.copy(loading = true); summary = result(summary, io { api.summary(currency = currency) })
        // El widget enseña lo último que vio la app, sin esperar a su propio turno.
        summary.data?.let { s -> store.widgetSnapshot = WidgetSnapshot.of(s, System.currentTimeMillis()).encode(); SummaryWidget.refresh(getApplication()) }
    }
    /** Presupuestos y próximos pagos: viven del permiso «Leer el resumen», igual que el resumen. */
    private suspend fun loadPlanning(api: Api) {
        budgets = budgets.copy(loading = true); upcoming = upcoming.copy(loading = true)
        budgets = result(budgets, io { api.budgets(currency = currency ?: summary.data?.currency) })
        upcoming = result(upcoming, io { api.upcoming(days = 14) })
    }

    private suspend fun loadTransactions(api: Api) {
        transactions = transactions.copy(loading = true)
        transactions = result(transactions, io { api.transactions(search = txSearch, take = PAGE) })
        txMore = transactions.data?.size == PAGE
    }

    /** Hay más movimientos que pedir (la última página vino llena). Scroll infinito: se pide la siguiente al llegar al final. */
    var txMore by mutableStateOf(false); private set
    private var txSearch = ""
    private var txLoadingMore = false

    fun loadMoreTransactions() {
        val api = api() ?: return
        val current = transactions.data ?: return
        if (!txMore || txLoadingMore) return
        txLoadingMore = true
        viewModelScope.launch {
            val call = io { api.transactions(search = txSearch, take = PAGE, skip = current.size) }
            handle(call)
            if (call is Call.Ok) {
                val known = current.mapTo(HashSet()) { it.id }
                transactions = Res(data = current + call.value.filter { it.id !in known })
                txMore = call.value.size == PAGE
            }
            txLoadingMore = false
        }
    }

    var accountMore by mutableStateOf(false); private set
    private var accountTxId: String? = null
    private var accountLoadingMore = false

    fun loadMoreAccountTransactions() {
        val api = api() ?: return
        val id = accountTxId ?: return
        val current = accountTx.data ?: return
        if (!accountMore || accountLoadingMore) return
        accountLoadingMore = true
        viewModelScope.launch {
            val call = io { api.transactions(accountId = id, take = PAGE, skip = current.size) }
            handle(call)
            if (call is Call.Ok && accountTxId == id) {
                val known = current.mapTo(HashSet()) { it.id }
                accountTx = Res(data = current + call.value.filter { it.id !in known })
                accountMore = call.value.size == PAGE
            }
            accountLoadingMore = false
        }
    }

    fun selectCurrency(code: String) {
        currency = code
        val api = api() ?: return
        viewModelScope.launch { loadSummary(api); loadStats(api); loadPlanning(api) }
    }

    fun loadStats(months: Int = statsMonths) {
        statsMonths = months
        val api = api() ?: return
        viewModelScope.launch { loadStats(api) }
    }

    private suspend fun loadStats(api: Api) { stats = stats.copy(loading = true); stats = result(stats, io { api.stats(statsMonths, currency) }) }

    fun loadAccountTransactions(accountId: String) {
        val api = api() ?: return
        accountTx = Res(loading = true); accountTxId = accountId; accountMore = false
        viewModelScope.launch {
            val res = result(Res(), io { api.transactions(accountId = accountId, take = PAGE) })
            if (accountTxId == accountId) { accountTx = res; accountMore = res.data?.size == PAGE }
        }
    }

    /** Hay una búsqueda aplicada: al vaciarla hay que recargar la lista completa. */
    var searching = false; private set

    fun searchTransactions(text: String) {
        val api = api() ?: return
        searching = text.isNotBlank()
        txSearch = text.trim()
        viewModelScope.launch { loadTransactions(api) }
    }

    // -- escritura ---------------------------------------------------------------------------------------------------

    private val offlineQueue = OfflineTxQueue.get(app)

    /** Movimientos creados sin conexión que aún no llegaron a Contabot. */
    var offlineTxs by mutableStateOf(offlineQueue.all()); private set

    init { offlineQueue.onChange = { offlineTxs = offlineQueue.all() } }

    /** Reintenta ya el envío de lo guardado sin conexión (y rehabilita lo rechazado para que se vuelva a probar). */
    fun retryOffline() { offlineQueue.retryRejected(); SyncWorker.enqueue(getApplication()) }

    fun discardOffline(id: String) = offlineQueue.remove(id)

    fun save(draft: TxDraft, onDone: (Boolean) -> Unit) {
        val api = api() ?: return onDone(false)
        viewModelScope.launch {
            // La clave se fija antes de enviar: si luego hay que guardar sin conexión, es la misma y el servidor no duplica.
            val key = java.util.UUID.randomUUID().toString()
            val r = io { api.save(draft, key) }
            if (OfflineRules.shouldQueue(draft, r)) {
                offlineQueue.add(OfflineTx(key, System.currentTimeMillis(), draft, (r as Call.Failed).message))
                SyncWorker.enqueue(getApplication())
                offline = true
                message = "Sin conexión: el movimiento queda en el teléfono y se enviará solo"
                return@launch onDone(true)
            }
            val ok = handle(r)
            if (ok && r is Call.Ok) { message = if (draft.id == null) "Movimiento guardado" else "Movimiento actualizado"; reloadAfterChange(api) }
            else if (r is Call.Failed) message = r.message
            onDone(ok && r is Call.Ok)
        }
    }

    fun delete(id: String, onDone: (Boolean) -> Unit) {
        val api = api() ?: return onDone(false)
        viewModelScope.launch {
            val r = io { api.delete(id) }
            val ok = handle(r) && r is Call.Ok
            if (ok) { message = "Movimiento eliminado"; reloadAfterChange(api) } else if (r is Call.Failed) message = r.message
            onDone(ok)
        }
    }

    /** Crea ([id] nulo) o edita una categoría y recarga la lista. [onDone] recibe la categoría guardada, o nulo si falló. */
    fun saveCategory(id: String?, name: String, color: String?, onDone: (Category?) -> Unit) {
        val api = api() ?: return onDone(null)
        viewModelScope.launch {
            val r = io { if (id == null) api.createCategory(name, color) else api.updateCategory(id, name, color) }
            val ok = handle(r) && r is Call.Ok
            if (ok) { message = if (id == null) "Categoría creada" else "Categoría actualizada"; loadCategories(api); if (id != null) loadTransactions(api) }
            else if (r is Call.Failed) message = r.message else if (r is Call.Denied) message = r.message
            onDone((r as? Call.Ok)?.value)
        }
    }

    fun deleteCategory(id: String, onDone: (Boolean) -> Unit) {
        val api = api() ?: return onDone(false)
        viewModelScope.launch {
            val r = io { api.deleteCategory(id) }
            val ok = handle(r) && r is Call.Ok
            if (ok) { message = "Categoría eliminada"; loadCategories(api); reloadAfterChange(api) }
            else if (r is Call.Failed) message = r.message else if (r is Call.Denied) message = r.message
            onDone(ok)
        }
    }

    val canManageCategories get() = can(Scope.CategoriesWrite)

    private suspend fun reloadAfterChange(api: Api) { loadAccounts(api); loadSummary(api); loadTransactions(api); loadPlanning(api) }

    // -- conexión ----------------------------------------------------------------------------------------------------

    fun connect(serverInput: String, tokenInput: String) {
        val server = Pairing.normalizeServer(serverInput)
        val tokenText = tokenInput.trim()
        connectError = when {
            server.isEmpty() -> "Escribe la dirección de tu servidor."
            !Pairing.looksLikeToken(tokenText) -> "El token debe empezar por ctb_. Cópialo de Mi perfil → App móvil."
            else -> null
        }
        if (connectError != null) return
        connecting = true
        viewModelScope.launch {
            val (check, accountsCall) = withContext(Dispatchers.IO) {
                val c = ContabotApi(server).checkServer()
                c to if (c is ServerCheck.Ok) ContabotApi(server, tokenText).accounts() else null
            }
            connecting = false
            when {
                check is ServerCheck.Failed -> connectError = check.message
                accountsCall!!.isFailure -> connectError = accountsCall.exceptionOrNull()?.message ?: "No se pudo validar el token."
                else -> {
                    if (store.server != null && store.server != server) { PaymentQueue.get(getApplication()).clear(); offlineQueue.clear() }
                    store.connect(server, tokenText)
                    // Si solo hay una cuenta tuya, se propone como predeterminada para los pagos del móvil.
                    accountsCall.getOrNull()?.singleOrNull { it.kind != "Expense" && it.kind != "Revenue" }
                        ?.let { store.setDefaultAccount(it.id, it.name) }
                    tokenInvalid = false; connected = true; resetData(); refresh()
                }
            }
        }
    }

    fun clearConnectError() { connectError = null }
    fun failConnect(text: String) { connectError = text }

    fun disconnect() {
        PaymentQueue.get(getApplication()).clearPendingAndReview()
        offlineQueue.clear()
        AlertLog(getApplication()).clear()
        AlertsWorker.sync(getApplication(), false)
        store.disconnect()
        connected = false; token = null; tokenInvalid = false; resetData()
    }

    private fun resetData() {
        chatTurns.clear(); attachment = null; attachError = null; reconUnchecked.clear(); proposalStatus.clear(); proposalError.clear(); chatBusy = false; chatModels = null; chatModel = null; update = null; accounts = Res(); categories = Res(); summary = Res(); budgets = Res(); upcoming = Res(); transactions = Res(); txMore = false; txSearch = ""; stats = Res(); accountTx = Res(); accountMore = false; currency = null; offline = false
    }

    // -- bloqueo con PIN y saldos ocultos -----------------------------------------------------------------------------

    var pinEnabled by mutableStateOf(store.pinEnabled); private set
    /** La app arranca bloqueada si hay PIN; se vuelve a bloquear al volver tras [AppLock.GRACE_MS] fuera. */
    var locked by mutableStateOf(store.pinEnabled); private set
    var biometric by mutableStateOf(store.biometricEnabled); private set
    var hideBalances by mutableStateOf(store.hideBalances); private set
    private var leftAt: Long? = null

    fun appLeft(now: Long) { leftAt = now }

    fun appReturned(now: Long) {
        val left = leftAt ?: return
        leftAt = null
        if (AppLock.shouldLock(pinEnabled, left, now)) locked = true
    }

    /** Segundos que faltan para poder volver a probar el PIN (0 = ya se puede). */
    fun pinWaitSeconds(now: Long): Int = ((store.pinLockedUntil - now + 999) / 1000).toInt().coerceAtLeast(0)

    /** true si el PIN es correcto y abre; falso suma un fallo (y desde el quinto impone una espera). */
    fun unlockWithPin(pin: String, now: Long): Boolean {
        if (pinWaitSeconds(now) > 0) return false
        if (AppLock.verify(pin, store.pinData)) { store.pinFailures = 0; store.pinLockedUntil = 0; locked = false; return true }
        store.pinFailures += 1
        store.pinLockedUntil = now + AppLock.lockoutMs(store.pinFailures)
        return false
    }

    fun unlockWithBiometric() { store.pinFailures = 0; store.pinLockedUntil = 0; locked = false }

    fun setPin(pin: String): Boolean {
        if (!AppLock.isValidPin(pin)) return false
        store.pinData = AppLock.create(pin); store.pinFailures = 0; store.pinLockedUntil = 0
        pinEnabled = true
        SummaryWidget.refresh(getApplication())
        return true
    }

    /** Quitar el PIN exige conocerlo: quien tenga el teléfono desbloqueado no puede desactivarlo sin él. */
    fun removePin(pin: String): Boolean {
        if (!AppLock.verify(pin, store.pinData)) return false
        store.pinData = null; store.biometricEnabled = false
        pinEnabled = false; biometric = false; locked = false
        SummaryWidget.refresh(getApplication())
        return true
    }

    fun enableBiometric(on: Boolean) { store.biometricEnabled = on; biometric = on }

    fun enableHideBalances(on: Boolean) { store.hideBalances = on; hideBalances = on; SummaryWidget.refresh(getApplication()) }

    fun setTheme(mode: String) { store.themeMode = mode; themeMode = mode }

    // -- utilidades ---------------------------------------------------------------------------------------------------

    private suspend fun <T> io(block: () -> Call<T>): Call<T> = withContext(Dispatchers.IO) { block() }

    /** Anota 401/sin conexión; devuelve false si no tiene sentido seguir con más llamadas. */
    private fun handle(call: Call<*>): Boolean {
        when (call) {
            is Call.Unauthorized -> { tokenInvalid = true; return false }
            is Call.Failed -> offline = call.offline
            is Call.Ok -> { offline = false; tokenInvalid = false }
            is Call.Denied -> Unit
        }
        return true
    }

    private fun <T> result(previous: Res<T>, call: Call<T>): Res<T> {
        handle(call)
        return when (call) {
            is Call.Ok -> Res(data = call.value)
            is Call.Denied -> Res(denied = true, error = call.message)
            is Call.Unauthorized -> previous.copy(loading = false, error = call.message)
            is Call.Failed -> previous.copy(loading = false, error = call.message)
        }
    }

    /** Cuentas propias activas, listas para elegir. */
    val ownAccounts: List<Account> get() = accounts.data.orEmpty().filter { it.isActive }

    val canWrite get() = can(Scope.TransactionsWrite)

    // -- chat con la IA -----------------------------------------------------------------------------------------------

    val chatTurns = androidx.compose.runtime.mutableStateListOf<ChatTurn>()
    var chatBusy by mutableStateOf(false); private set
    /** Modelos del proveedor (null = aún no cargados). Si [ChatModels.succeeded] es false, el chat no está disponible y trae el motivo. */
    var chatModels by mutableStateOf<ChatModels?>(null); private set
    /** Modelo elegido para esta conversación; null = el predeterminado del servidor. */
    var chatModel by mutableStateOf<String?>(null); private set

    val canChat get() = can(Scope.AiChat)

    var aiNoticeDismissed by mutableStateOf(store.aiNoticeDismissed); private set
    /** Una app vinculada antes de la IA no tiene el permiso y, sin este aviso, nunca sabría que existe: se explica una vez. */
    val showAiNotice get() = token != null && !canChat && can(Scope.TransactionsRead) && !aiNoticeDismissed
    fun dismissAiNotice() { store.aiNoticeDismissed = true; aiNoticeDismissed = true }

    fun selectChatModel(model: String) { chatModel = model.takeIf { it != chatModels?.default } }

    fun loadChatModels() {
        val api = api() ?: return
        viewModelScope.launch {
            when (val call = io { api.chatModels() }) {
                is Call.Ok -> chatModels = call.value
                is Call.Denied -> chatModels = ChatModels(false, emptyList(), null, call.message)
                is Call.Unauthorized -> tokenInvalid = true
                is Call.Failed -> chatModels = ChatModels(false, emptyList(), null, call.message)
            }
        }
    }

    /** Estado de cada propuesta (por su clave): "busy", "saved" o "dismissed". Vive aquí para que desplazar la lista no permita confirmar dos veces. */
    val proposalStatus = androidx.compose.runtime.mutableStateMapOf<String, String>()
    val proposalError = androidx.compose.runtime.mutableStateMapOf<String, String>()

    fun dismissProposal(p: ChatProposal) { if (proposalStatus[p.key] == null) proposalStatus[p.key] = "dismissed" }

    /** Solo aquí se crea el movimiento, y solo tras el toque en «Confirmar». La clave de idempotencia es la de la propuesta. */
    fun confirmProposal(p: ChatProposal) {
        val api = api() ?: return
        if (proposalStatus[p.key] != null) return
        proposalStatus[p.key] = "busy"
        proposalError.remove(p.key)
        viewModelScope.launch {
            val draft = app.contabot.android.data.TxDraft(null, p.type, p.date, p.amount, p.accountId, null, p.payee, p.description.orEmpty(), p.categoryId)
            val r = io { api.save(draft, p.key) }
            handle(r)
            if (r is Call.Ok) { proposalStatus[p.key] = "saved"; message = "Movimiento guardado"; reloadAfterChange(api) }
            else {
                proposalStatus.remove(p.key)
                proposalError[p.key] = when (r) { is Call.Denied -> r.message; is Call.Failed -> r.message; is Call.Unauthorized -> r.message; else -> "No se pudo guardar." }
            }
        }
    }

    // -- categorías sugeridas por la IA --------------------------------------------------------------------------------

    val categorySuggestions = androidx.compose.runtime.mutableStateListOf<app.contabot.android.data.CategorySuggestion>()
    /** null = aún no se ha pedido; después, la lista (puede estar vacía) o el motivo del fallo en [suggestError]. */
    var suggestLoaded by mutableStateOf(false); private set
    var suggestBusy by mutableStateOf(false); private set
    var suggestError by mutableStateOf<String?>(null); private set
    /** Qué grupos se están guardando (por clave), para que un doble toque no los envíe dos veces. */
    val suggestApplying = androidx.compose.runtime.mutableStateMapOf<String, Boolean>()
    /** Grupos para los que NO se quiere dejar regla (por defecto se deja). */
    val suggestNoRule = androidx.compose.runtime.mutableStateMapOf<String, Boolean>()

    val canCategorize get() = canChat && can(Scope.TransactionsUpdate)

    fun suggestCategories() {
        val api = api() ?: return
        if (suggestBusy) return
        suggestBusy = true; suggestError = null; suggestNoRule.clear()
        viewModelScope.launch {
            when (val call = io { api.suggestCategories() }) {
                is Call.Ok -> {
                    categorySuggestions.clear()
                    if (call.value.succeeded) { categorySuggestions.addAll(call.value.items); suggestLoaded = true }
                    else suggestError = call.value.error ?: "La IA no respondió."
                }
                is Call.Denied -> suggestError = call.message
                is Call.Unauthorized -> tokenInvalid = true
                is Call.Failed -> suggestError = call.message
            }
            suggestBusy = false
        }
    }

    fun toggleSuggestRule(s: app.contabot.android.data.CategorySuggestion) { suggestNoRule[s.key] = !(suggestNoRule[s.key] ?: false) }

    fun dismissSuggestion(s: app.contabot.android.data.CategorySuggestion) { categorySuggestions.remove(s) }

    /** Solo aquí se guarda algo, tras el toque en «Aceptar». */
    fun acceptSuggestion(s: app.contabot.android.data.CategorySuggestion) {
        val api = api() ?: return
        if (suggestApplying[s.key] == true) return
        suggestApplying[s.key] = true
        viewModelScope.launch { applySuggestion(api, s); loadTransactions(api) }
    }

    fun acceptAllSuggestions() {
        val api = api() ?: return
        viewModelScope.launch {
            for (s in categorySuggestions.toList()) { if (suggestApplying[s.key] == true) continue; suggestApplying[s.key] = true; if (!applySuggestion(api, s)) break }
            loadTransactions(api)
        }
    }

    private suspend fun applySuggestion(api: Api, s: app.contabot.android.data.CategorySuggestion): Boolean {
        val rule = if (suggestNoRule[s.key] == true) null else s.text
        val r = io { api.categorize(s.transactionIds, s.categoryId, rule) }
        handle(r)
        suggestApplying.remove(s.key)
        return when (r) {
            is Call.Ok -> { categorySuggestions.remove(s); message = "Categorizado"; true }
            is Call.Denied -> { message = r.message; false }
            is Call.Failed -> { message = r.message; false }
            is Call.Unauthorized -> { message = r.message; false }
        }
    }

    fun newChat() { if (!chatBusy) { chatTurns.clear(); dropAttachment() } }

    // -- estados de cuenta en PDF ------------------------------------------------------------------------------------

    /** El PDF adjunto a la próxima pregunta (vive en el servidor unos minutos), o null. */
    var attachment by mutableStateOf<app.contabot.android.data.StatementInfo?>(null); private set
    var attachBusy by mutableStateOf(false); private set
    var attachError by mutableStateOf<String?>(null); private set
    /** Líneas de una conciliación que la persona desmarcó (por clave de propuesta). */
    val reconUnchecked = androidx.compose.runtime.mutableStateMapOf<String, Boolean>()

    /** [read] devuelve el contenido del PDF (o null si no se pudo leer); corre fuera del hilo principal. */
    fun attachStatement(name: String, read: () -> ByteArray?) {
        val api = api() ?: return
        if (attachBusy || chatBusy) return
        attachBusy = true; attachError = null
        viewModelScope.launch {
            val bytes = kotlinx.coroutines.withContext(kotlinx.coroutines.Dispatchers.IO) { read() }
            if (bytes == null) { attachError = "No se pudo leer el archivo."; attachBusy = false; return@launch }
            if (bytes.size > 8_000_000) { attachError = "El archivo pesa más de 8 MB."; attachBusy = false; return@launch }
            attachment?.let { old -> io { api.dropStatement(old.id) } }
            val r = io { api.uploadStatement(name, bytes) }
            handle(r)
            when (r) {
                is Call.Ok -> if (r.value.state == "failed") { attachError = r.value.error ?: "No se pudo leer el PDF."; attachment = null } else attachment = r.value
                is Call.Denied -> attachError = r.message
                is Call.Failed -> attachError = r.message
                is Call.Unauthorized -> attachError = r.message
            }
            attachBusy = false
        }
    }

    /** La contraseña viaja solo al servidor, para abrir el PDF; nunca a la IA ni al historial. */
    fun unlockAttachment(password: String) {
        val api = api() ?: return
        val doc = attachment ?: return
        if (attachBusy || password.isEmpty()) return
        attachBusy = true; attachError = null
        viewModelScope.launch {
            val r = io { api.unlockStatement(doc.id, password) }
            handle(r)
            when (r) {
                is Call.Ok -> attachment = if (r.value.state == "failed") { attachError = r.value.error; null } else r.value
                is Call.Denied -> attachError = r.message
                is Call.Failed -> attachError = r.message
                is Call.Unauthorized -> attachError = r.message
            }
            attachBusy = false
        }
    }

    fun dropAttachment() {
        val doc = attachment ?: run { attachError = null; return }
        attachment = null; attachError = null
        api()?.let { api -> viewModelScope.launch { io { api.dropStatement(doc.id) } } }
    }

    /** Registra, una a una, las líneas marcadas de una conciliación. Solo se llama tras tocar «Registrar». */
    fun registerReconciliation(items: List<ChatProposal>) {
        items.filter { reconUnchecked[it.key] != true && proposalStatus[it.key] == null }.forEach { confirmProposal(it) }
    }

    fun dismissReconciliation(items: List<ChatProposal>) = items.forEach { dismissProposal(it) }

    fun ask(question: String) {
        val q = question.trim()
        val api = api()
        if (q.isEmpty() || chatBusy || api == null) return
        // El historial son las respuestas buenas anteriores; un aviso de error no es parte de la conversación.
        val history = chatTurns.filter { !it.failed }.takeLast(6)
        val model = chatModel
        // Con un PDF listo, la pregunta lleva una nota con su id para que el agente lo lea; la persona solo ve su pregunta.
        val doc = attachment?.takeIf { it.ready }
        val sent = if (doc == null) q else "$q\n[Documento adjunto: id=${doc.id}, archivo=\"${doc.fileName.replace('"', '\'')}\", ${doc.chunks} fragmentos]"
        chatTurns.add(ChatTurn(true, q, transcript = sent.takeIf { doc != null }))
        if (doc != null) attachment = null
        chatBusy = true
        viewModelScope.launch {
            val turn = when (val call = io { api.chat(sent, history, model) }) {
                is Call.Ok ->
                    if (call.value.succeeded && !call.value.text.isNullOrBlank()) ChatTurn(false, call.value.text!!, model ?: chatModels?.default, charts = call.value.charts, transcript = call.value.transcript, proposals = call.value.proposals, reconciliation = call.value.reconciliation)
                    else ChatTurn(false, call.value.error ?: "La IA no respondió.", failed = true)
                is Call.Denied -> ChatTurn(false, call.message, failed = true)
                is Call.Unauthorized -> { tokenInvalid = true; ChatTurn(false, call.message, failed = true) }
                is Call.Failed -> ChatTurn(false, call.message, failed = true)
            }
            chatTurns.add(turn)
            chatBusy = false
        }
    }
}
