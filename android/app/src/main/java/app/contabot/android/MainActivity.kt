package app.contabot.android

import android.content.Intent
import android.os.Bundle
import androidx.activity.compose.setContent
import androidx.activity.enableEdgeToEdge
import androidx.activity.viewModels
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.fragment.app.FragmentActivity
import app.contabot.android.ui.ContabotApp

/**
 * Contabot Android: interfaz nativa (Jetpack Compose) sobre la API v1 del servidor de cada persona, más la lectura de
 * pagos desde las notificaciones. Ya no hay WebView: todo se dibuja aquí con los tokens de diseño de la web.
 */
class MainActivity : FragmentActivity() {
    private val vm: AppViewModel by viewModels()

    // contabot://connect?server=…&token=… (desde el navegador o la cámara) rellena los datos y conecta.
    private var linkServer by mutableStateOf("")
    private var linkToken by mutableStateOf("")

    override fun onCreate(savedInstanceState: Bundle?) {
        super.onCreate(savedInstanceState)
        enableEdgeToEdge()
        handleLink(intent)
        handleRoute(intent)
        setContent { ContabotApp(vm, linkServer, linkToken) }
    }

    override fun onNewIntent(intent: Intent) {
        super.onNewIntent(intent)
        handleLink(intent)
        handleRoute(intent)
    }

    override fun onStop() {
        super.onStop()
        vm.appLeft(System.currentTimeMillis())
    }

    override fun onResume() {
        super.onResume()
        vm.appReturned(System.currentTimeMillis())
        if (vm.connected) { SyncWorker.enqueue(this); SyncWorker.schedulePeriodic(this); AlertsWorker.sync(this, vm.store.alertsEnabled && AlertsWorker.canNotify(this)); LiveService.sync(this, vm.store.liveEnabled) }
    }

    /** Un aviso tocado trae a dónde ir (p. ej. «tx/…» o «account/…»). */
    private fun handleRoute(intent: Intent?) {
        val raw = intent?.getStringExtra(Notices.EXTRA_ROUTE) ?: return
        intent.removeExtra(Notices.EXTRA_ROUTE)
        vm.openRoute(Route.parse(raw))
    }

    private fun handleLink(intent: Intent?) {
        val link = intent?.data?.toString()?.let(Pairing::parseLink) ?: return
        linkServer = link.server
        linkToken = link.token
        intent.data = null
    }
}
