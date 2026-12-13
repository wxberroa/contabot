package app.contabot.android

import java.net.URLDecoder

/** Servidor + token que viajan en el QR de «Mi perfil → App móvil». */
data class PairingLink(val server: String, val token: String)

object Pairing {
    /** `contabot://connect?server=https%3A%2F%2F…&token=ctb_…` → datos, o null si no es un enlace de Contabot. */
    fun parseLink(text: String): PairingLink? {
        val trimmed = text.trim()
        if (!trimmed.startsWith("contabot://connect", ignoreCase = true)) return null
        val query = trimmed.substringAfter('?', "")
        val params = query.split('&').filter { it.contains('=') }.associate {
            URLDecoder.decode(it.substringBefore('='), "UTF-8") to URLDecoder.decode(it.substringAfter('='), "UTF-8")
        }
        val server = params["server"]?.takeIf { it.isNotBlank() } ?: return null
        val token = params["token"]?.takeIf { looksLikeToken(it) } ?: return null
        return PairingLink(normalizeServer(server), token.trim())
    }

    /** Acepta «finanzas.example.com», «192.168.1.5:8080» o una URL completa. Sin esquema se asume https. */
    fun normalizeServer(input: String): String {
        var s = input.trim().trimEnd('/')
        if (s.isEmpty()) return s
        if (!s.contains("://")) s = "https://$s"
        return s
    }

    fun looksLikeToken(value: String): Boolean {
        val t = value.trim()
        return t.startsWith("ctb_") && t.length >= 20 && t.none { it.isWhitespace() }
    }

    fun isInsecure(server: String) = server.startsWith("http://", ignoreCase = true)

    /** Para mostrar: sin esquema. */
    fun displayName(server: String) = server.substringAfter("://")
}
