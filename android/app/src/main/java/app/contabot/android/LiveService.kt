package app.contabot.android

import app.contabot.android.i18n.Tr
import android.app.Notification
import android.app.NotificationChannel
import android.app.NotificationManager
import android.app.PendingIntent
import android.app.Service
import android.content.BroadcastReceiver
import android.content.Context
import android.content.Intent
import android.content.pm.ServiceInfo
import android.net.ConnectivityManager
import android.net.Network
import android.os.Build
import android.os.IBinder
import androidx.compose.runtime.getValue
import androidx.compose.runtime.mutableStateOf
import androidx.compose.runtime.setValue
import androidx.core.app.NotificationCompat
import androidx.core.app.ServiceCompat
import androidx.core.content.ContextCompat
import com.microsoft.signalr.HubConnection
import com.microsoft.signalr.HubConnectionBuilder
import com.microsoft.signalr.HubConnectionState
import io.reactivex.rxjava3.core.Single
import java.util.concurrent.Semaphore
import java.util.concurrent.TimeUnit

/**
 * Mantiene una conexión SignalR con TU servidor (/api/v1/live) para recibir sus avisos al instante, sin Google ni
 * terceros. Android exige que un servicio así muestre un aviso fijo (el mínimo, sin sonido). Se activa en Ajustes;
 * al volver tras una desconexión pide lo publicado mientras tanto (el servidor lo guarda 24 horas).
 */
class LiveService : Service() {

    @Volatile private var running = false
    private var worker: Thread? = null
    private val wake = Semaphore(0)
    private var networkCallback: ConnectivityManager.NetworkCallback? = null

    override fun onBind(intent: Intent?): IBinder? = null

    override fun onStartCommand(intent: Intent?, flags: Int, startId: Int): Int {
        val store = SecureStore(this)
        if (!store.liveEnabled || !store.isConnected) { stopSelf(); return START_NOT_STICKY }
        goForeground()
        if (!running) {
            running = true
            registerNetwork()
            worker = Thread({ loop(store) }, "contabot-live").apply { isDaemon = true; start() }
        }
        return START_STICKY
    }

    override fun onDestroy() {
        running = false
        status = Status.Off
        wake.release()
        worker?.interrupt()
        networkCallback?.let { cb -> runCatching { getSystemService(ConnectivityManager::class.java)?.unregisterNetworkCallback(cb) } }
        networkCallback = null
        super.onDestroy()
    }

    private fun registerNetwork() {
        val cm = getSystemService(ConnectivityManager::class.java) ?: return
        val cb = object : ConnectivityManager.NetworkCallback() {
            override fun onAvailable(network: Network) { wake.release() } // vuelve la red: se reintenta ya, sin esperar la pausa
        }
        runCatching { cm.registerDefaultNetworkCallback(cb); networkCallback = cb }
    }

    private fun loop(store: SecureStore) {
        var pause = MIN_PAUSE
        while (running) {
            val server = store.server
            val token = store.token
            if (server == null || token == null || !store.liveEnabled) break
            val closed = Semaphore(0)
            var connection: HubConnection? = null
            try {
                status = Status.Connecting
                connection = HubConnectionBuilder.create("$server/api/v1/live")
                    .withAccessTokenProvider(Single.just(token))
                    .build()
                connection.on("notify", { n: LiveNotice -> deliver(store, n) }, LiveNotice::class.java)
                connection.onClosed { closed.release() }
                connection.start().blockingAwait(20, TimeUnit.SECONDS)
                if (connection.connectionState != HubConnectionState.CONNECTED) throw IllegalStateException("sin conexión")

                status = Status.Connected
                pause = MIN_PAUSE
                catchUp(connection, store)
                closed.acquire() // hasta que se cierre (red caída, servidor reiniciado, token revocado…)
            } catch (e: InterruptedException) {
                break
            } catch (e: Exception) {
                // sin red o servidor caído: se reintenta con espera creciente
            } finally {
                runCatching { connection?.stop()?.blockingAwait(3, TimeUnit.SECONDS) }
            }
            if (!running) break
            status = Status.Waiting
            wake.drainPermits()
            runCatching { wake.tryAcquire(pause, TimeUnit.SECONDS) }
            pause = (pause * 2).coerceAtMost(MAX_PAUSE)
        }
    }

    /** Lo publicado mientras no había conexión. La primera vez no se pide nada antiguo: se parte de ahora. */
    private fun catchUp(connection: HubConnection, store: SecureStore) {
        if (store.liveLastId == 0L) { store.liveLastId = System.currentTimeMillis(); return }
        val missed = runCatching { connection.invoke(Array<LiveNotice>::class.java, "Since", store.liveLastId).blockingGet() }.getOrNull() ?: return
        missed.sortedBy { it.id }.forEach { deliver(store, it) }
    }

    @Synchronized
    private fun deliver(store: SecureStore, notice: LiveNotice) {
        if (notice.id <= store.liveLastId) return // ya mostrado (llegó por el repaso y por el directo a la vez)
        store.liveLastId = notice.id
        Notices.show(applicationContext, notice)
    }

    private fun goForeground() {
        val manager = getSystemService(NotificationManager::class.java)
        if (manager.getNotificationChannel(CHANNEL) == null)
            manager.createNotificationChannel(NotificationChannel(CHANNEL, Tr.t("Conexión en tiempo real"), NotificationManager.IMPORTANCE_MIN).apply {
                description = Tr.t("Aviso fijo y discreto que Android exige mientras Contabot escucha a tu servidor.")
                setShowBadge(false)
            })
        val open = PendingIntent.getActivity(this, 0, Intent(this, MainActivity::class.java), PendingIntent.FLAG_IMMUTABLE)
        val notification: Notification = NotificationCompat.Builder(this, CHANNEL)
            .setSmallIcon(R.drawable.ic_stat_contabot)
            .setContentTitle(Tr.t("Contabot escucha a tu servidor"))
            .setContentText(Tr.t("Avisos en tiempo real activados"))
            .setPriority(NotificationCompat.PRIORITY_MIN).setOngoing(true).setContentIntent(open)
            .build()
        ServiceCompat.startForeground(
            this, ID, notification,
            if (Build.VERSION.SDK_INT >= 34) ServiceInfo.FOREGROUND_SERVICE_TYPE_SPECIAL_USE else 0,
        )
    }

    enum class Status { Off, Connecting, Connected, Waiting }

    companion object {
        private const val CHANNEL = "conexion"
        private const val ID = 4200
        private const val MIN_PAUSE = 5L
        private const val MAX_PAUSE = 120L

        /** Para mostrarlo en Ajustes. */
        var status by mutableStateOf(Status.Off); private set

        /** Arranca o detiene el servicio según el ajuste. Solo se llama con la app visible o desde el arranque del sistema. */
        fun sync(context: Context, enabled: Boolean) {
            val intent = Intent(context, LiveService::class.java)
            if (enabled) runCatching { ContextCompat.startForegroundService(context, intent) } else context.stopService(intent)
        }
    }
}

/** Tras reiniciar el teléfono o actualizar la app, vuelve a abrir la conexión si estaba activada. */
class LiveBootReceiver : BroadcastReceiver() {
    override fun onReceive(context: Context, intent: Intent) {
        val store = SecureStore(context)
        if (store.liveEnabled && store.isConnected) LiveService.sync(context, true)
    }
}
