package app.contabot.android

import app.contabot.android.i18n.Tr
import android.content.Context
import android.security.keystore.KeyGenParameterSpec
import android.security.keystore.KeyProperties
import android.util.Base64
import java.security.KeyStore
import javax.crypto.Cipher
import javax.crypto.KeyGenerator
import javax.crypto.SecretKey
import javax.crypto.spec.GCMParameterSpec

/**
 * Credenciales y ajustes. El token se cifra con AES-GCM con una clave del Android Keystore: la clave no sale del
 * chip de seguridad y el valor guardado en disco no sirve fuera de este dispositivo.
 */
class SecureStore(context: Context) {
    private val prefs = context.applicationContext.getSharedPreferences("contabot", Context.MODE_PRIVATE)

    init { Tr.profile = prefs.getString(KEY_LANGUAGE, null) }

    val server: String? get() = prefs.getString(KEY_SERVER, null)
    val token: String? get() = prefs.getString(KEY_TOKEN, null)?.let { runCatching { decrypt(it) }.getOrNull() }
    val isConnected: Boolean get() = server != null && token != null

    fun connect(server: String, token: String) {
        // Un token nuevo vuelve a mostrar el aviso de la IA si le falta ese permiso.
        prefs.edit().putString(KEY_SERVER, server).putString(KEY_TOKEN, encrypt(token)).remove(KEY_AI_NOTICE).apply()
    }

    /** «Cambiar de servidor»: se olvida todo lo que pertenece al servidor anterior. */
    fun disconnect() {
        prefs.edit().remove(KEY_WIDGET).remove(KEY_WEEK).remove(KEY_SERVER).remove(KEY_TOKEN).remove(KEY_ACCOUNT_ID).remove(KEY_ACCOUNT_NAME).remove(KEY_LANGUAGE).remove(KEY_AI_NOTICE).apply()
        Tr.profile = null
    }

    var defaultAccountId: String?
        get() = prefs.getString(KEY_ACCOUNT_ID, null)
        private set(value) { prefs.edit().putString(KEY_ACCOUNT_ID, value).apply() }
    val defaultAccountName: String? get() = prefs.getString(KEY_ACCOUNT_NAME, null)

    fun setDefaultAccount(id: String, name: String) {
        prefs.edit().putString(KEY_ACCOUNT_ID, id).putString(KEY_ACCOUNT_NAME, name).apply()
    }

    /** Idioma del perfil en la web, recordado para que también los avisos en segundo plano salgan en él. */
    var profileLanguage: String?
        get() = prefs.getString(KEY_LANGUAGE, null)
        set(value) { prefs.edit().putString(KEY_LANGUAGE, value).apply(); Tr.profile = value }

    /** La persona cerró el aviso «esta app no tiene permiso para la IA»: no se vuelve a mostrar con este token. */
    var aiNoticeDismissed: Boolean
        get() = prefs.getBoolean(KEY_AI_NOTICE, false)
        set(value) { prefs.edit().putBoolean(KEY_AI_NOTICE, value).apply() }

    /** Apariencia: "system" (por defecto), "dark" o "light". */
    var themeMode: String
        get() = prefs.getString(KEY_THEME, null) ?: "system"
        set(value) { prefs.edit().putString(KEY_THEME, value).apply() }

    /** Avisos propios del móvil: presupuestos al 80/100 % y pagos próximos. Apagado hasta que la persona lo active (pide permiso de notificaciones). */
    var alertsEnabled: Boolean
        get() = prefs.getBoolean(KEY_ALERTS, false)
        set(value) { prefs.edit().putBoolean(KEY_ALERTS, value).apply() }

    /** PIN de la app («sal:derivación», cifrado con el Keystore). Nulo = sin bloqueo. */
    var pinData: String?
        get() = prefs.getString(KEY_PIN, null)?.let { runCatching { decrypt(it) }.getOrNull() }
        set(value) { prefs.edit().apply { if (value == null) remove(KEY_PIN) else putString(KEY_PIN, encrypt(value)) }.apply() }
    val pinEnabled: Boolean get() = pinData != null

    /** Entrar con la huella o la cara en lugar de escribir el PIN. */
    var biometricEnabled: Boolean
        get() = prefs.getBoolean(KEY_BIOMETRIC, false)
        set(value) { prefs.edit().putBoolean(KEY_BIOMETRIC, value).apply() }

    /** Cifras ocultas («••••») hasta que se desactive: para abrir la app en público. */
    var hideBalances: Boolean
        get() = prefs.getBoolean(KEY_HIDE, false)
        set(value) { prefs.edit().putBoolean(KEY_HIDE, value).apply() }

    /** PIN fallado seguidos y hasta cuándo hay que esperar; se guardan para que reiniciar la app no los borre. */
    var pinFailures: Int
        get() = prefs.getInt(KEY_PIN_FAILS, 0)
        set(value) { prefs.edit().putInt(KEY_PIN_FAILS, value).apply() }
    var pinLockedUntil: Long
        get() = prefs.getLong(KEY_PIN_UNTIL, 0L)
        set(value) { prefs.edit().putLong(KEY_PIN_UNTIL, value).apply() }

    /** Último resumen para el widget («moneda|patrimonio|gasto|hora»). */
    var widgetSnapshot: String?
        get() = prefs.getString(KEY_WIDGET, null)
        set(value) { prefs.edit().putString(KEY_WIDGET, value).apply() }

    /** Últimos 7 días de ingresos y gastos para el widget de la gráfica (ver `WeekFlow.encode`). */
    var weekSnapshot: String?
        get() = prefs.getString(KEY_WEEK, null)
        set(value) { prefs.edit().putString(KEY_WEEK, value).apply() }

    /** Conexión en tiempo real con el servidor (SignalR) para recibir sus avisos al instante. Apagada por defecto. */
    var liveEnabled: Boolean
        get() = prefs.getBoolean(KEY_LIVE, false)
        set(value) { prefs.edit().putBoolean(KEY_LIVE, value).apply() }

    /** Último aviso del servidor ya mostrado (id = milisegundos Unix). 0 = aún ninguno. */
    var liveLastId: Long
        get() = prefs.getLong(KEY_LIVE_LAST, 0L)
        set(value) { prefs.edit().putLong(KEY_LIVE_LAST, value).apply() }

    /** Avisar cuando un pago leído de una notificación queda registrado, con atajo para categorizarlo. Activado por defecto. */
    var paymentNotices: Boolean
        get() = prefs.getBoolean(KEY_PAY_NOTICE, true)
        set(value) { prefs.edit().putBoolean(KEY_PAY_NOTICE, value).apply() }

    /** Aplicaciones cuyas notificaciones se leen. Por defecto, solo Google Wallet. */
    var watchedPackages: Set<String>
        get() = prefs.getStringSet(KEY_PACKAGES, null) ?: setOf(GOOGLE_WALLET)
        set(value) { prefs.edit().putStringSet(KEY_PACKAGES, value).apply() }

    private fun key(): SecretKey {
        val ks = KeyStore.getInstance("AndroidKeyStore").apply { load(null) }
        (ks.getKey(ALIAS, null) as? SecretKey)?.let { return it }
        val gen = KeyGenerator.getInstance(KeyProperties.KEY_ALGORITHM_AES, "AndroidKeyStore")
        gen.init(
            KeyGenParameterSpec.Builder(ALIAS, KeyProperties.PURPOSE_ENCRYPT or KeyProperties.PURPOSE_DECRYPT)
                .setBlockModes(KeyProperties.BLOCK_MODE_GCM)
                .setEncryptionPaddings(KeyProperties.ENCRYPTION_PADDING_NONE)
                .setKeySize(256)
                .build(),
        )
        return gen.generateKey()
    }

    private fun encrypt(plain: String): String {
        val cipher = Cipher.getInstance(TRANSFORM).apply { init(Cipher.ENCRYPT_MODE, key()) }
        val out = cipher.iv + cipher.doFinal(plain.toByteArray())
        return Base64.encodeToString(out, Base64.NO_WRAP)
    }

    private fun decrypt(encoded: String): String {
        val data = Base64.decode(encoded, Base64.NO_WRAP)
        val cipher = Cipher.getInstance(TRANSFORM).apply {
            init(Cipher.DECRYPT_MODE, key(), GCMParameterSpec(128, data, 0, IV_LENGTH))
        }
        return String(cipher.doFinal(data, IV_LENGTH, data.size - IV_LENGTH))
    }

    companion object {
        const val GOOGLE_WALLET = "com.google.android.apps.walletnfcrel"
        private const val ALIAS = "contabot.token"
        private const val TRANSFORM = "AES/GCM/NoPadding"
        private const val IV_LENGTH = 12
        private const val KEY_SERVER = "server"
        private const val KEY_TOKEN = "token"
        private const val KEY_ACCOUNT_ID = "default_account_id"
        private const val KEY_ACCOUNT_NAME = "default_account_name"
        private const val KEY_PACKAGES = "watched_packages"
        private const val KEY_LANGUAGE = "profile_language"
        private const val KEY_THEME = "theme_mode"
        private const val KEY_AI_NOTICE = "ai_notice_dismissed"
        private const val KEY_ALERTS = "alerts_enabled"
        private const val KEY_LIVE = "live_enabled"
        private const val KEY_WIDGET = "widget_snapshot"
        private const val KEY_WEEK = "week_snapshot"
        private const val KEY_PIN = "pin"
        private const val KEY_BIOMETRIC = "pin_biometric"
        private const val KEY_HIDE = "hide_balances"
        private const val KEY_PIN_FAILS = "pin_failures"
        private const val KEY_PIN_UNTIL = "pin_locked_until"
        private const val KEY_LIVE_LAST = "live_last_id"
        private const val KEY_PAY_NOTICE = "payment_notices"
    }
}
