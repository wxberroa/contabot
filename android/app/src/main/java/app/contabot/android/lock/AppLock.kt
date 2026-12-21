package app.contabot.android.lock

import java.security.MessageDigest
import java.security.SecureRandom
import javax.crypto.SecretKeyFactory
import javax.crypto.spec.PBEKeySpec

/**
 * Reglas del bloqueo con PIN, sin tocar Android para poder probarlas. El PIN nunca se guarda: solo su derivación
 * PBKDF2 con una sal propia, y el valor guardado se cifra además con la clave del Keystore (ver SecureStore).
 */
object AppLock {
    const val MIN_PIN = 4
    const val MAX_PIN = 8
    /** Tiempo fuera de la app sin volver a pedir el PIN: lo justo para contestar un mensaje y volver. */
    const val GRACE_MS = 30_000L

    private const val ITERATIONS = 120_000
    private const val KEY_BITS = 256
    private const val SALT_BYTES = 16

    fun isValidPin(pin: String): Boolean = pin.length in MIN_PIN..MAX_PIN && pin.all { it in '0'..'9' }

    /** Valor a guardar: «sal:derivación» en hexadecimal. */
    fun create(pin: String, random: SecureRandom = SecureRandom()): String {
        require(isValidPin(pin)) { "PIN no válido" }
        val salt = ByteArray(SALT_BYTES).also(random::nextBytes)
        return hex(salt) + ":" + hex(derive(pin, salt))
    }

    fun verify(pin: String, stored: String?): Boolean {
        if (stored == null || !isValidPin(pin)) return false
        val parts = stored.split(':')
        if (parts.size != 2) return false
        val salt = unhex(parts[0]) ?: return false
        val expected = unhex(parts[1]) ?: return false
        return MessageDigest.isEqual(expected, derive(pin, salt))   // comparación en tiempo constante
    }

    /** Se pide el PIN al arrancar y cuando se estuvo fuera más del margen; sin PIN configurado nunca. */
    fun shouldLock(enabled: Boolean, leftAt: Long?, now: Long, graceMs: Long = GRACE_MS): Boolean =
        enabled && (leftAt == null || now - leftAt >= graceMs)

    /** Espera tras fallar: 5 fallos seguidos bloquean 30 s y cada fallo más la duplica, hasta 15 minutos. */
    fun lockoutMs(failures: Int): Long {
        if (failures < 5) return 0
        val doublings = (failures - 5).coerceAtMost(5)
        return (30_000L shl doublings).coerceAtMost(15 * 60_000L)
    }

    private fun derive(pin: String, salt: ByteArray): ByteArray =
        SecretKeyFactory.getInstance("PBKDF2WithHmacSHA256").generateSecret(PBEKeySpec(pin.toCharArray(), salt, ITERATIONS, KEY_BITS)).encoded

    private fun hex(bytes: ByteArray) = bytes.joinToString("") { "%02x".format(it) }

    private fun unhex(text: String): ByteArray? =
        if (text.isEmpty() || text.length % 2 != 0) null
        else runCatching { ByteArray(text.length / 2) { text.substring(it * 2, it * 2 + 2).toInt(16).toByte() } }.getOrNull()
}
