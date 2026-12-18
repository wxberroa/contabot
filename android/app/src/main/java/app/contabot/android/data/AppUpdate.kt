package app.contabot.android.data

import org.json.JSONObject

/**
 * Lo que el servidor sabe de las versiones publicadas (GET /api/v1/updates). La app solo habla con tu servidor:
 * es él quien consulta GitHub. Es un aviso: instalar la versión nueva lo decide la persona.
 */
data class AppUpdate(val serverVersion: String, val latestApp: String?, val apkUrl: String?, val releaseUrl: String?) {

    /** La versión del APK publicado si es posterior a la instalada; null si estás al día o no se sabe. */
    fun newerThan(installed: String?): String? = latestApp?.takeIf { isNewerVersion(it, installed) }

    companion object {
        fun from(o: JSONObject) = AppUpdate(
            o.optString("current"),
            o.optString("latestApp").takeIf { it.isNotBlank() && !o.isNull("latestApp") },
            o.optString("apkUrl").takeIf { it.isNotBlank() && !o.isNull("apkUrl") },
            o.optString("releaseUrl").takeIf { it.isNotBlank() && !o.isNull("releaseUrl") },
        )
    }
}

/** «0.0.6» es posterior a «0.0.5». Una compilación de desarrollo («0.0.0-dev»), una prerelease o un valor ilegible no se anuncian. */
fun isNewerVersion(latest: String?, installed: String?): Boolean {
    val l = parseVersion(latest) ?: return false
    val i = parseVersion(installed) ?: return false
    if (latest!!.contains('-') || i == Triple(0, 0, 0)) return false
    return compareValuesBy(l, i, { it.first }, { it.second }, { it.third }) > 0
}

private fun parseVersion(text: String?): Triple<Int, Int, Int>? {
    val core = text?.trim()?.trimStart('v', 'V')?.substringBefore('+')?.substringBefore('-') ?: return null
    val parts = core.split('.').map { it.toIntOrNull() ?: return null }
    if (parts.isEmpty() || parts.size > 3) return null
    return Triple(parts[0], parts.getOrElse(1) { 0 }, parts.getOrElse(2) { 0 })
}
