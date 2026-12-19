package app.contabot.android

import app.contabot.android.i18n.Tr
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL

data class RemoteAccount(val id: String, val name: String, val kind: String, val currency: String)

/** Resultado de comprobar una dirección. */
sealed interface ServerCheck {
    data object Ok : ServerCheck
    data class Failed(val message: String) : ServerCheck
}

sealed interface IngestResult {
    /** Creado (201) o ya existía (200, reintento): en ambos casos el pago está en Contabot. */
    data class Done(val replayed: Boolean, val transactionId: String? = null) : IngestResult
    /** El servidor lo rechaza y reintentar no lo arregla (cuenta no encontrada, ambigua, datos…). */
    data class Rejected(val code: String, val message: String) : IngestResult
    /** El token ya no vale (revocado, caducado o sin permiso). */
    data class Unauthorized(val message: String) : IngestResult
    /** Sin red o error del servidor: se reintenta más tarde. */
    data class Retry(val message: String) : IngestResult
}

class ContabotApi(private val server: String, private val token: String? = null) {

    /** ¿Esta dirección es un Contabot? Es pública y no se envía ninguna credencial. */
    fun checkServer(): ServerCheck = try {
        val conn = open("/api/v1/server-info", auth = false)
        val status = conn.responseCode
        when {
            status in 300..399 -> ServerCheck.Failed("La dirección redirige a otra. Prueba con https:// o con la dirección final.")
            status != 200 -> ServerCheck.Failed(Tr.f("Respondió con el código {0}: no parece un Contabot.", status))
            else -> {
                val json = JSONObject(conn.inputStream.bufferedReader().use { it.readText() })
                if (json.optString("app") == "contabot") ServerCheck.Ok
                else ServerCheck.Failed("Esa dirección responde, pero no es un Contabot.")
            }
        }
    } catch (e: org.json.JSONException) {
        ServerCheck.Failed("Esa dirección responde, pero no es un Contabot.")
    } catch (e: IOException) {
        ServerCheck.Failed(Tr.f("No se pudo conectar ({0}). Revisa la dirección y que el servidor sea accesible desde este teléfono.", e.message ?: Tr.t("sin red")))
    }

    /** Cuentas propias. Sirve también para comprobar que el token funciona. */
    fun accounts(): Result<List<RemoteAccount>> = try {
        val conn = open("/api/v1/accounts", auth = true)
        when (val status = conn.responseCode) {
            200 -> {
                val arr = JSONArray(conn.inputStream.bufferedReader().use { it.readText() })
                Result.success((0 until arr.length()).map {
                    val o = arr.getJSONObject(it)
                    RemoteAccount(o.getString("id"), o.getString("name"), o.optString("kind"), o.optString("currency"))
                })
            }
            401, 403 -> Result.failure(IllegalStateException("El token no es válido o no tiene permiso para leer cuentas."))
            else -> Result.failure(IllegalStateException(Tr.f("El servidor respondió {0}.", status)))
        }
    } catch (e: Exception) {
        Result.failure(e)
    }

    fun ingest(p: QueuedPayment): IngestResult = try {
        val body = JSONObject().apply {
            put("amount", p.amount.toDouble())
            put("merchant", p.merchant)
            p.cardLast4?.let { put("cardLast4", it) }
            // accountId manda sobre cardLast4 en el servidor: solo se envía cuando no hay tarjeta.
            if (p.cardLast4 == null) p.accountId?.let { put("accountId", it) }
            p.currency?.let { put("currency", it) }
            put("occurredAt", p.occurredAt)
            if (p.isIncome) put("direction", "income")
            if (p.allowDuplicate) put("allowDuplicate", true)
        }.toString()

        val conn = open("/api/v1/ingest", auth = true).apply {
            requestMethod = "POST"
            doOutput = true
            setRequestProperty("Content-Type", "application/json")
            setRequestProperty("Idempotency-Key", p.id)
            outputStream.use { it.write(body.toByteArray()) }
        }
        val status = conn.responseCode
        when (status) {
            200 -> IngestResult.Done(replayed = true, transactionId = createdId(conn))
            201 -> IngestResult.Done(replayed = false, transactionId = createdId(conn))
            401, 403 -> IngestResult.Unauthorized(problem(conn).second.ifBlank { "El token ya no es válido." })
            400, 404, 409, 422 -> problem(conn).let { (code, msg) -> IngestResult.Rejected(code, msg) }
            429 -> IngestResult.Retry("Demasiadas peticiones; se reintentará.")
            else -> IngestResult.Retry(Tr.f("El servidor respondió {0}.", status))
        }
    } catch (e: IOException) {
        IngestResult.Retry(e.message ?: "Sin conexión")
    }

    private fun createdId(conn: HttpURLConnection): String? = try {
        JSONObject(conn.inputStream.bufferedReader().use { it.readText() }).optString("id").ifBlank { null }
    } catch (e: Exception) { null }

    private fun problem(conn: HttpURLConnection): Pair<String, String> = try {
        val stream = conn.errorStream ?: return "" to ""
        val json = JSONObject(stream.bufferedReader().use { it.readText() })
        json.optString("code") to json.optString("detail")
    } catch (e: Exception) {
        "" to ""
    }

    private fun open(path: String, auth: Boolean): HttpURLConnection =
        (URL(server + path).openConnection() as HttpURLConnection).apply {
            connectTimeout = 10_000
            readTimeout = 15_000
            instanceFollowRedirects = false // un redirect http→https no se sigue solo: evita enviar el token a otro sitio
            setRequestProperty("Accept", "application/json")
            setRequestProperty("Accept-Language", Tr.acceptLanguage)
            if (auth) setRequestProperty("Authorization", "Bearer $token")
        }
}
