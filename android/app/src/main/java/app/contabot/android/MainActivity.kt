package app.contabot.android

import android.app.Activity
import android.app.AlertDialog
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Bundle
import android.provider.Settings
import android.view.View
import android.view.ViewGroup
import android.widget.LinearLayout
import android.widget.ScrollView
import android.widget.TextView
import android.widget.Toast
import androidx.core.view.ViewCompat
import androidx.core.view.WindowInsetsCompat
import androidx.core.view.WindowCompat
import com.google.zxing.integration.android.IntentIntegrator
import java.util.concurrent.Executors

class MainActivity : Activity() {
    private lateinit var store: SecureStore
    private lateinit var ui: Ui
    private lateinit var scroll: ScrollView
    private val io = Executors.newSingleThreadExecutor()

    // Estado de la pantalla «Conecta tu servidor».
    private var draftServer = ""
    private var draftToken = ""
    private var busy: String? = null
    private var error: String? = null

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        store = SecureStore(this)
        ui = Ui(this)
        // Fondo oscuro: iconos y hora claros en las barras del sistema.
        WindowCompat.getInsetsController(window, window.decorView).apply {
            isAppearanceLightStatusBars = false
            isAppearanceLightNavigationBars = false
        }

        scroll = ScrollView(this).apply { setBackgroundColor(Palette.bg); isFillViewport = true }
        setContentView(scroll)
        ViewCompat.setOnApplyWindowInsetsListener(scroll) { v, insets ->
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout())
            v.setPadding(bars.left, bars.top, bars.right, bars.bottom)
            insets
        }
        handleLink(intent)
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleLink(intent)
    }

    override fun onResume() {
        super.onResume()
        render()
        if (store.isConnected) SyncWorker.enqueue(this)
        // Un pago que llega o cambia de estado con la pantalla abierta se ve al momento.
        PaymentQueue.get(this).onChange = { runOnUiThread { if (!isFinishing && store.isConnected) render() } }
    }

    override fun onPause() {
        PaymentQueue.get(this).onChange = null
        super.onPause()
    }

    override fun onDestroy() {
        io.shutdown()
        super.onDestroy()
    }

    /** `contabot://connect?…` (desde el navegador o la cámara) rellena los datos y conecta. */
    private fun handleLink(intent: Intent?) {
        val link = intent?.data?.toString()?.let(Pairing::parseLink) ?: return
        draftServer = link.server
        draftToken = link.token
        intent.data = null
        connect()
    }

    // ---------------------------------------------------------------------------------------------
    // Conectar

    private fun render() {
        val y = scroll.scrollY
        if (store.isConnected) renderHome() else renderConnect()
        scroll.post { scroll.scrollTo(0, y) } // al refrescarse no salta al principio
    }

    private fun show(content: View) {
        scroll.removeAllViews()
        scroll.addView(content, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT)
    }

    private fun renderConnect() = with(ui) {
        val server = field("https://finanzas.mi-casa.com").apply { setText(draftServer) }
        val token = field("Token (ctb_…)", secret = true).apply { setText(draftToken) }
        val col = column(padding = 24, gap = 14)
        col.add(
            space(16),
            title("Conecta tu servidor", 28f),
            body("Contabot es tuyo: esta app no habla con ningún servidor hasta que le digas cuál. Escanea el QR de Mi perfil → App móvil o escribe los datos a mano."),
            primary("Escanear QR") { scan() },
            heading("O a mano"),
            server, token,
            body("El token se crea en Mi perfil → App móvil. Se guarda cifrado en este teléfono.", Palette.faint, 13.5f),
        )
        error?.let { col.add(note(it, Palette.negative)) }
        if (Pairing.isInsecure(Pairing.normalizeServer(server.text.toString())))
            col.add(note("Esta dirección usa http (sin cifrar). Úsala solo en tu red de casa; fuera, publica Contabot con HTTPS."))
        col.add(
            primary(busy ?: "Conectar") {
                draftServer = server.text.toString(); draftToken = token.text.toString(); connect()
            }.apply { isEnabled = busy == null; alpha = if (busy == null) 1f else .6f },
        )
        show(col)
    }

    private fun scan() {
        IntentIntegrator(this).setDesiredBarcodeFormats(IntentIntegrator.QR_CODE).setPrompt("Apunta al QR de Mi perfil → App móvil")
            .setBeepEnabled(false).setOrientationLocked(false).initiateScan()
    }

    @Deprecated("Resultado del escáner de ZXing")
    override fun onActivityResult(requestCode: Int, resultCode: Int, data: Intent?) {
        val result = IntentIntegrator.parseActivityResult(requestCode, resultCode, data)
        if (result?.contents == null) return super.onActivityResult(requestCode, resultCode, data)
        val link = Pairing.parseLink(result.contents)
        if (link == null) { error = "Ese QR no es de Contabot."; render(); return }
        draftServer = link.server; draftToken = link.token; connect()
    }

    private fun connect() {
        val serverUrl = Pairing.normalizeServer(draftServer)
        val token = draftToken.trim()
        error = null
        when {
            serverUrl.isEmpty() -> error = "Escribe la dirección de tu servidor."
            !Pairing.looksLikeToken(token) -> error = "El token debe empezar por ctb_. Cópialo de Mi perfil → App móvil."
        }
        if (error != null) return render()

        busy = "Comprobando…"; render()
        io.execute {
            // 1) ¿es un Contabot? (público, sin credenciales)  2) ¿el token funciona?
            val check = ContabotApi(serverUrl).checkServer()
            val accounts = if (check is ServerCheck.Ok) ContabotApi(serverUrl, token).accounts() else null
            runOnUiThread {
                busy = null
                when {
                    check is ServerCheck.Failed -> error = check.message
                    accounts!!.isFailure -> error = accounts.exceptionOrNull()?.message ?: "No se pudo validar el token."
                    else -> {
                        if (store.server != null && store.server != serverUrl) PaymentQueue.get(this).clear()
                        store.connect(serverUrl, token)
                        draftToken = ""
                        // Si solo hay una cuenta tuya, se propone como predeterminada.
                        accounts.getOrNull()?.singleOrNull { it.kind != "Expense" && it.kind != "Revenue" }
                            ?.let { store.setDefaultAccount(it.id, it.name) }
                    }
                }
                render()
            }
        }
    }

    // ---------------------------------------------------------------------------------------------
    // Inicio

    private fun listenerEnabled(): Boolean {
        val enabled = Settings.Secure.getString(contentResolver, "enabled_notification_listeners") ?: return false
        val me = ComponentName(this, PaymentListenerService::class.java).flattenToString()
        return enabled.split(':').any { it == me }
    }

    private fun renderHome() = with(ui) {
        val server = store.server!!
        val queue = PaymentQueue.get(this@MainActivity)
        val items = queue.all()
        val col = column(padding = 24, gap = 14)

        col.add(space(8), title("Contabot"), row(8).apply {
            add(body(Pairing.displayName(server), Palette.accent, 14f))
        })

        // Estado: lo imprescindible para que funcione.
        val listening = listenerEnabled()
        col.add(card().apply {
            add(heading("Estado"))
            add(strong(if (listening) "Leyendo notificaciones de pago" else "Falta el acceso a notificaciones"))
            if (!listening) {
                add(body("Android pide un permiso especial para que una app lea notificaciones. Se concede una vez."))
                add(note("Si la app se instaló desde un archivo APK, Android puede bloquear el permiso: abre Ajustes → Apps → Contabot → ⋮ → «Permitir ajustes restringidos» y vuelve aquí."))
                add(primary("Conceder acceso") { startActivity(Intent(Settings.ACTION_NOTIFICATION_LISTENER_SETTINGS)) })
            }
        })

        col.add(card().apply {
            add(heading("Qué se lee"))
            val names = store.watchedPackages.map { appLabel(it) }
            add(strong(if (names.isEmpty()) "Ninguna app" else names.joinToString(", ")))
            add(body("Solo se leen las notificaciones de estas apps; el resto se ignora sin leerse."))
            add(secondary("Elegir apps") { pickApps() })
        })

        col.add(card().apply {
            add(heading("Cuenta predeterminada"))
            add(strong(store.defaultAccountName ?: "Sin elegir"))
            add(body("Se usa cuando el aviso no indica la tarjeta. Si la indica (••4321), Contabot la busca por sus últimos 4 dígitos."))
            add(secondary("Elegir cuenta") { pickAccount() })
        })

        col.add(heading("Pagos recientes"))
        if (items.isEmpty()) col.add(body("Aún no se ha detectado ningún pago. Cuando pagues con el móvil aparecerá aquí.", Palette.faint))
        items.take(30).forEach { col.add(paymentCard(it)) }

        col.add(space(8))
        if (queue.pending().isNotEmpty()) col.add(secondary("Enviar pendientes ahora") { SyncWorker.enqueue(this@MainActivity); toast("Enviando…") })
        col.add(secondary("Cambiar de servidor", danger = true) { confirmDisconnect() })
        col.add(body("Contabot Android 0.1 · Código abierto", Palette.faint, 12f).apply { gravity = android.view.Gravity.CENTER })
        show(col)
    }

    private fun paymentCard(p: QueuedPayment): View = with(ui) {
        card(gap = 6).apply {
            val badge = when (p.state) {
                PaymentState.SENT -> "Enviado" to Palette.accent
                PaymentState.PENDING -> "Pendiente" to Palette.warn
                PaymentState.REVIEW -> "Revisar" to Palette.negative
                PaymentState.UNPARSED -> "Sin interpretar" to Palette.faint
            }
            if (p.state == PaymentState.UNPARSED) {
                add(row().apply { add(body(badge.first, badge.second, 12.5f)); add(body(appLabel(p.source), Palette.faint, 12.5f)) })
                add(body(p.raw ?: "", Palette.muted, 14f))
                add(secondary("Descartar") { PaymentQueue.get(this@MainActivity).remove(p.id); render() })
            } else {
                add(row().apply {
                    add(strong((if (p.isIncome) "+" else "−") + p.amount.toPlainString() + (p.currency?.let { " $it" } ?: ""), 17f))
                    add(body(badge.first, badge.second, 12.5f))
                })
                add(body(p.merchant + (p.cardLast4?.let { " · ••$it" } ?: ""), Palette.text, 14.5f))
                p.message?.let { add(body(it, Palette.warn, 13f)) }
                if (p.state == PaymentState.REVIEW) add(row().apply {
                    add(secondary("Reintentar") {
                        // Reintento con la cuenta predeterminada de ahora, por si antes faltaba.
                        PaymentQueue.get(this@MainActivity).update(p.id) {
                            it.copy(state = PaymentState.PENDING, message = null, accountId = if (it.cardLast4 == null) store.defaultAccountId else null)
                        }
                        SyncWorker.enqueue(this@MainActivity); render()
                    })
                    add(secondary("Descartar", danger = true) { PaymentQueue.get(this@MainActivity).remove(p.id); render() })
                })
            }
        }
    }

    private fun appLabel(pkg: String): String = try {
        packageManager.getApplicationLabel(packageManager.getApplicationInfo(pkg, 0)).toString()
    } catch (e: PackageManager.NameNotFoundException) {
        if (pkg == SecureStore.GOOGLE_WALLET) "Google Wallet" else pkg
    }

    private fun pickApps() {
        val launcher = Intent(Intent.ACTION_MAIN).addCategory(Intent.CATEGORY_LAUNCHER)
        val apps = packageManager.queryIntentActivities(launcher, 0)
            .map { it.activityInfo.packageName to it.loadLabel(packageManager).toString() }
            .distinctBy { it.first }.filter { it.first != packageName }.sortedBy { it.second.lowercase() }
        val selected = store.watchedPackages.toMutableSet()
        AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle("Apps cuyas notificaciones se leen")
            .setMultiChoiceItems(apps.map { it.second }.toTypedArray(), BooleanArray(apps.size) { apps[it].first in selected }) { _, i, on ->
                if (on) selected.add(apps[i].first) else selected.remove(apps[i].first)
            }
            .setPositiveButton("Guardar") { _, _ -> store.watchedPackages = selected; render() }
            .setNegativeButton("Cancelar", null).show()
    }

    private fun pickAccount() {
        toast("Cargando cuentas…")
        io.execute {
            val result = ContabotApi(store.server!!, store.token).accounts()
            runOnUiThread {
                val accounts = result.getOrNull()?.filter { it.kind != "Expense" && it.kind != "Revenue" }
                if (accounts == null) return@runOnUiThread toast(result.exceptionOrNull()?.message ?: "No se pudieron cargar las cuentas.")
                AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
                    .setTitle("Cuenta predeterminada")
                    .setItems(accounts.map { "${it.name} (${it.currency})" }.toTypedArray()) { _, i ->
                        store.setDefaultAccount(accounts[i].id, accounts[i].name); render()
                    }.setNegativeButton("Cancelar", null).show()
            }
        }
    }

    private fun confirmDisconnect() {
        val pending = PaymentQueue.get(this).pending().size
        AlertDialog.Builder(this, android.R.style.Theme_DeviceDefault_Dialog_Alert)
            .setTitle("Cambiar de servidor")
            .setMessage(
                "Se olvidará el token de este servidor." +
                    (if (pending > 0) " Los $pending pagos pendientes de enviar se descartarán." else "") +
                    "\n\nPara dejar de usar este dispositivo del todo, revoca también su token en Contabot (Mi perfil → Tokens de API).",
            )
            .setPositiveButton("Desconectar") { _, _ ->
                PaymentQueue.get(this).clearPendingAndReview(); store.disconnect(); draftServer = ""; error = null; render()
            }
            .setNegativeButton("Cancelar", null).show()
    }

    private fun toast(text: String) = Toast.makeText(this, text, Toast.LENGTH_SHORT).show()
}
