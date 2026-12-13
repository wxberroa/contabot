package app.contabot.android

import android.app.Activity
import android.annotation.SuppressLint
import android.app.AlertDialog
import android.app.DownloadManager
import android.content.ComponentName
import android.content.Intent
import android.content.pm.PackageManager
import android.net.Uri
import android.os.Bundle
import android.os.Environment
import android.net.http.SslError
import android.provider.Settings
import android.view.View
import android.view.ViewGroup
import android.webkit.CookieManager
import android.webkit.URLUtil
import android.webkit.ValueCallback
import android.webkit.WebChromeClient
import android.webkit.WebResourceError
import android.webkit.WebResourceRequest
import android.webkit.WebView
import android.webkit.WebViewClient
import android.widget.FrameLayout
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
    private companion object { const val REQ_FILE = 4711 }

    private lateinit var store: SecureStore
    private lateinit var ui: Ui
    private lateinit var scroll: ScrollView
    private lateinit var content: FrameLayout
    private lateinit var tabBar: LinearLayout
    private lateinit var tabWeb: TextView
    private lateinit var tabSettings: TextView
    private var web: WebView? = null
    private var webServer: String? = null
    private var showSettings = false
    private var fileCallback: ValueCallback<Array<Uri>>? = null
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
        content = FrameLayout(this).apply { addView(scroll, ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT) }
        tabWeb = tab("Contabot") { selectTab(false) }
        tabSettings = tab("Notificaciones") { selectTab(true) }
        tabBar = LinearLayout(this).apply {
            orientation = LinearLayout.HORIZONTAL; setBackgroundColor(Palette.card); visibility = View.GONE
            addView(tabWeb, LinearLayout.LayoutParams(0, ui.dp(48), 1f))
            addView(tabSettings, LinearLayout.LayoutParams(0, ui.dp(48), 1f))
        }
        val root = LinearLayout(this).apply {
            orientation = LinearLayout.VERTICAL; setBackgroundColor(Palette.bg)
            addView(content, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, 0, 1f))
            addView(tabBar, LinearLayout.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.WRAP_CONTENT))
        }
        setContentView(root)
        ViewCompat.setOnApplyWindowInsetsListener(root) { v, insets ->
            // El teclado (ime) también empuja el contenido hacia arriba.
            val bars = insets.getInsets(WindowInsetsCompat.Type.systemBars() or WindowInsetsCompat.Type.displayCutout() or WindowInsetsCompat.Type.ime())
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
        CookieManager.getInstance().flush()
        PaymentQueue.get(this).onChange = null
        super.onPause()
    }

    override fun onDestroy() {
        io.shutdown()
        web?.destroy()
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
        if (!store.isConnected) {
            clearWeb(); tabBar.visibility = View.GONE
            scroll.visibility = View.VISIBLE
            renderConnect()
            return
        }
        tabBar.visibility = View.VISIBLE
        ensureWeb(store.server!!)
        val y = scroll.scrollY
        renderHome()
        scroll.post { scroll.scrollTo(0, y) } // al refrescarse no salta al principio
        applyTab()
    }

    // ---------------------------------------------------------------------------------------------
    // Contabot (la web / PWA) dentro de la app

    private fun tab(label: String, onClick: () -> Unit) = TextView(this).apply {
        text = label; textSize = 14f; gravity = android.view.Gravity.CENTER
        typeface = android.graphics.Typeface.create("sans-serif-medium", android.graphics.Typeface.NORMAL)
        setOnClickListener { onClick() }
    }

    private fun selectTab(settings: Boolean) { showSettings = settings; applyTab() }

    private fun applyTab() {
        web?.visibility = if (showSettings) View.GONE else View.VISIBLE
        scroll.visibility = if (showSettings) View.VISIBLE else View.GONE
        tabWeb.setTextColor(if (showSettings) Palette.faint else Palette.accent)
        // Un punto avisa si falta el permiso de notificaciones o hay pagos por revisar.
        val attention = !listenerEnabled() || PaymentQueue.get(this).all().any { it.state == PaymentState.REVIEW }
        tabSettings.text = if (attention) "Notificaciones ●" else "Notificaciones"
        tabSettings.setTextColor(if (!showSettings) (if (attention) Palette.warn else Palette.faint) else Palette.accent)
    }

    @SuppressLint("SetJavaScriptEnabled") // es la web de Contabot, el servidor del propio usuario
    private fun ensureWeb(server: String) {
        if (web != null && webServer == server) return
        clearWeb()
        webServer = server
        // Solo en compilaciones de depuración: permite inspeccionar la web desde el ordenador.
        if (applicationInfo.flags and android.content.pm.ApplicationInfo.FLAG_DEBUGGABLE != 0) WebView.setWebContentsDebuggingEnabled(true)
        web = WebView(this).apply {
            setBackgroundColor(Palette.bg)
            // Sin barras de desplazamiento nativas: la web ya cuida su propio scroll (y la barra horizontal sobraba).
            isVerticalScrollBarEnabled = false
            isHorizontalScrollBarEnabled = false
            overScrollMode = View.OVER_SCROLL_NEVER
            settings.javaScriptEnabled = true
            settings.domStorageEnabled = true
            settings.allowFileAccess = false
            settings.allowContentAccess = false
            CookieManager.getInstance().setAcceptCookie(true)
            webViewClient = object : WebViewClient() {
                override fun shouldOverrideUrlLoading(view: WebView, request: WebResourceRequest): Boolean {
                    val uri = request.url
                    if (uri.scheme == "data" || sameOrigin(uri, server)) return false
                    try { startActivity(Intent(Intent.ACTION_VIEW, uri)) } catch (_: Exception) {}
                    return true
                }
                override fun onReceivedError(view: WebView, request: WebResourceRequest, error: WebResourceError) {
                    if (request.isForMainFrame) showLoadError(view, server)
                }
                // Certificados no válidos: no se continúa (la conexión no sería segura).
                override fun onReceivedSslError(view: WebView, handler: android.webkit.SslErrorHandler, error: SslError) {
                    handler.cancel()
                }
            }
            webChromeClient = object : WebChromeClient() {
                override fun onShowFileChooser(view: WebView, callback: ValueCallback<Array<Uri>>, params: FileChooserParams): Boolean {
                    fileCallback?.onReceiveValue(null)
                    fileCallback = callback
                    return try { startActivityForResult(params.createIntent(), REQ_FILE); true }
                    catch (_: Exception) { fileCallback = null; false }
                }
            }
            setDownloadListener { url, _, disposition, mime, _ ->
                try {
                    val name = URLUtil.guessFileName(url, disposition, mime)
                    val request = DownloadManager.Request(Uri.parse(url))
                        .addRequestHeader("Cookie", CookieManager.getInstance().getCookie(url) ?: "")
                        .setNotificationVisibility(DownloadManager.Request.VISIBILITY_VISIBLE_NOTIFY_COMPLETED)
                        .setDestinationInExternalPublicDir(Environment.DIRECTORY_DOWNLOADS, name)
                    (getSystemService(DOWNLOAD_SERVICE) as DownloadManager).enqueue(request)
                    toast("Descargando $name…")
                } catch (_: Exception) { toast("No se pudo descargar el archivo.") }
            }
            loadUrl(server)
        }
        content.addView(web, 0, ViewGroup.LayoutParams(ViewGroup.LayoutParams.MATCH_PARENT, ViewGroup.LayoutParams.MATCH_PARENT))
    }

    private fun sameOrigin(uri: Uri, server: String): Boolean {
        val s = Uri.parse(server)
        return uri.scheme == s.scheme && uri.host == s.host && uri.port == s.port
    }

    private fun showLoadError(view: WebView, server: String) {
        val html = """<html><body style="background:#0B0E12;color:#E7E9EC;font-family:sans-serif;padding:32px;text-align:center">
            <h2>No se pudo conectar</h2><p style="color:#A0A8B1">No hay respuesta de<br>${Pairing.displayName(server)}</p>
            <p style="color:#A0A8B1">Comprueba que el servidor está encendido y que estás en su red (o con la VPN activa).</p>
            <p><a href="$server" style="color:#5EEAD4;font-size:18px">Reintentar</a></p></body></html>"""
        view.loadDataWithBaseURL(null, html, "text/html", "utf-8", null)
    }

    private fun clearWeb() {
        web?.let { content.removeView(it); it.destroy() }
        web = null; webServer = null; showSettings = false
        if (!store.isConnected) { CookieManager.getInstance().removeAllCookies(null); CookieManager.getInstance().flush() }
    }

    @Deprecated("Atrás: primero dentro de la web, luego sale")
    override fun onBackPressed() {
        when {
            store.isConnected && showSettings -> selectTab(false)
            store.isConnected && web?.canGoBack() == true -> web?.goBack()
            else -> @Suppress("DEPRECATION") super.onBackPressed()
        }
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
        if (requestCode == REQ_FILE) {
            fileCallback?.onReceiveValue(WebChromeClient.FileChooserParams.parseResult(resultCode, data))
            fileCallback = null
            return
        }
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

        col.add(space(8), title("Notificaciones"), row(8).apply {
            add(body("Pagos del móvil → " + Pairing.displayName(server), Palette.accent, 14f))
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
        col.add(secondary("Abrir Contabot en el navegador") { openWeb(server) })
        col.add(secondary("Cambiar de servidor", danger = true) { confirmDisconnect() })
        col.add(body("Contabot Android ${packageManager.getPackageInfo(packageName, 0).versionName} · Código abierto", Palette.faint, 12f).apply { gravity = android.view.Gravity.CENTER })
        show(col)
    }

    private fun openWeb(server: String) {
        try {
            startActivity(Intent(Intent.ACTION_VIEW, Uri.parse(server)))
        } catch (e: Exception) {
            toast("No hay ningún navegador para abrir $server")
        }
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
