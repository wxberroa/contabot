package app.contabot.android.data

import app.contabot.android.i18n.Tr
import org.json.JSONArray
import org.json.JSONObject
import java.io.IOException
import java.net.HttpURLConnection
import java.net.URL
import java.time.LocalDate
import java.util.UUID

/** Resultado de una llamada: datos, falta de permiso del token, o un fallo con su motivo legible. */
sealed interface Call<out T> {
    data class Ok<T>(val value: T) : Call<T>
    /** 403: el token no tiene este permiso (se pide un código de vinculación nuevo con él). */
    data class Denied(val message: String) : Call<Nothing>
    /** 401: el token ya no vale. */
    data class Unauthorized(val message: String) : Call<Nothing>
    data class Failed(val message: String, val offline: Boolean = false) : Call<Nothing>
}

inline fun <T, R> Call<T>.map(f: (T) -> R): Call<R> = when (this) {
    is Call.Ok -> Call.Ok(f(value))
    is Call.Denied -> this
    is Call.Unauthorized -> this
    is Call.Failed -> this
}

/**
 * Cliente de la API v1 de Contabot. Sin librerías: HttpURLConnection y org.json (incluidos en Android).
 * Nunca sigue redirecciones (para no enviar el token a otro sitio) y nunca registra el token.
 */
class Api(private val server: String, private val token: String) {

    fun tokenInfo(): Call<TokenInfo> = get("/api/v1/token") { body ->
        val o = JSONObject(body)
        TokenInfo(o.optString("name"), o.optJSONArray("scopes").strings().toSet(), o.strOrNull("language"))
    }

    fun currencies(): Call<List<Currency>> = get("/api/v1/currencies") { body ->
        JSONArray(body).let { a -> (0 until a.length()).map { a.getJSONObject(it) } }
            .map { Currency(it.getString("code"), it.optString("name"), it.optString("symbol"), it.optInt("decimals", 2)) }
    }

    fun updates(): Call<AppUpdate> = get("/api/v1/updates") { AppUpdate.from(JSONObject(it)) }

    fun accounts(): Call<List<Account>> = get("/api/v1/accounts") { body -> JSONArray(body).objects().map(Account::from) }

    fun categories(): Call<List<Category>> = get("/api/v1/categories") { body -> JSONArray(body).objects().map(Category::from) }

    /** Crea una categoría (409 si ya existe una con ese nombre). El color es opcional, `#RRGGBB`. */
    fun createCategory(name: String, color: String?): Call<Category> =
        send("POST", "/api/v1/categories", categoryBody(name, color), null) { Category.from(JSONObject(it)) }

    fun updateCategory(id: String, name: String, color: String?): Call<Category> =
        send("PATCH", "/api/v1/categories/$id", categoryBody(name, color), null) { Category.from(JSONObject(it)) }

    /** Sus movimientos quedan sin categoría y se borran su presupuesto y sus reglas. */
    fun deleteCategory(id: String): Call<Unit> = send("DELETE", "/api/v1/categories/$id", null, null) { Unit }

    private fun categoryBody(name: String, color: String?) = JSONObject().put("name", name.trim()).apply { color?.let { put("color", it) } }

    fun transactions(accountId: String? = null, from: LocalDate? = null, to: LocalDate? = null, search: String? = null, take: Int = 200, skip: Int = 0): Call<List<Tx>> {
        val q = buildList {
            accountId?.let { add("accountId=$it") }
            from?.let { add("from=$it") }
            to?.let { add("to=$it") }
            if (!search.isNullOrBlank()) add("search=" + java.net.URLEncoder.encode(search.trim(), "UTF-8"))
            add("take=$take")
            if (skip > 0) add("skip=$skip")
        }.joinToString("&")
        return get("/api/v1/transactions?$q") { body -> JSONArray(body).objects().map(Tx::from) }
    }

    fun summary(month: String? = null, currency: String? = null): Call<Summary> {
        val q = listOfNotNull(month?.let { "month=$it" }, currency?.let { "currency=$it" }).joinToString("&")
        return get("/api/v1/summary" + if (q.isEmpty()) "" else "?$q") { Summary.from(JSONObject(it)) }
    }

    fun budgets(month: String? = null, currency: String? = null): Call<Budgets> {
        val q = listOfNotNull(month?.let { "month=$it" }, currency?.let { "currency=$it" }).joinToString("&")
        return get("/api/v1/budgets" + if (q.isEmpty()) "" else "?$q") { Budgets.from(JSONObject(it)) }
    }

    fun upcoming(days: Int = 14): Call<Upcoming> = get("/api/v1/upcoming?days=$days") { Upcoming.from(JSONObject(it)) }

    fun stats(period: StatsPeriod, currency: String? = null): Call<Stats> {
        val q = listOfNotNull(period.query(), currency?.let { "currency=$it" }).joinToString("&")
        return get("/api/v1/stats?$q") { Stats.from(JSONObject(it)) }
    }

    fun chatModels(): Call<ChatModels> = get("/api/v1/chat/models") { body ->
        val o = JSONObject(body)
        ChatModels(o.optBoolean("succeeded"), o.optJSONArray("models").strings(), o.strOrNull("default"), o.strOrNull("error"))
    }

    /** Pregunta a la IA con los datos de Contabot. Tarda más que el resto (el modelo piensa), de ahí el tiempo de espera largo. */
    fun chat(question: String, history: List<ChatTurn>, model: String?): Call<ChatAnswer> {
        val body = JSONObject().apply {
            put("question", question)
            put("history", JSONArray().also { a -> history.forEach { a.put(JSONObject().put("fromUser", it.fromUser).put("text", it.transcript ?: it.text)) } })
            model?.let { put("model", it) }
        }
        return send("POST", "/api/v1/chat", body, null, readTimeoutMs = 180_000) { text ->
            val o = JSONObject(text)
            ChatAnswer(o.optBoolean("succeeded"), o.strOrNull("text"), o.strOrNull("error"),
                o.optJSONArray("charts")?.objects()?.map(ChatChart::from) ?: emptyList(), o.strOrNull("transcript"),
                o.optJSONArray("proposals")?.objects()?.map(ChatProposal::from) ?: emptyList(),
                o.optJSONObject("reconciliation")?.let(ChatReconciliation::from))
        }
    }

    /** Sube un estado de cuenta en PDF. Si trae contraseña queda pendiente de [unlockStatement]. */
    fun uploadStatement(name: String, pdf: ByteArray): Call<StatementInfo> =
        send("POST", "/api/v1/statements?name=" + java.net.URLEncoder.encode(name, "UTF-8"), null, null, readTimeoutMs = 60_000, rawBody = pdf) { StatementInfo.from(JSONObject(it)) }

    /** La contraseña solo abre el PDF en el servidor: no se guarda ni llega a la IA. */
    fun unlockStatement(id: String, password: String): Call<StatementInfo> =
        send("POST", "/api/v1/statements/$id/unlock", JSONObject().put("password", password), null, readTimeoutMs = 30_000) { StatementInfo.from(JSONObject(it)) }

    fun dropStatement(id: String): Call<Unit> = send("DELETE", "/api/v1/statements/$id", null, null) { Unit }

    /** Pide a la IA categorías para los movimientos sin ella. Tarda (el modelo piensa) y no guarda nada. */
    fun suggestCategories(): Call<CategorySuggestions> = send("POST", "/api/v1/categories/suggest", JSONObject(), null, readTimeoutMs = 180_000) { text ->
        val o = JSONObject(text)
        CategorySuggestions(o.optBoolean("succeeded"), o.strOrNull("error"), o.optJSONArray("items")?.objects()?.map(CategorySuggestion::from) ?: emptyList())
    }

    /** Aplica una sugerencia aceptada. Solo toca movimientos que siguen sin categoría. Devuelve cuántos categorizó. */
    fun categorize(ids: List<String>, categoryId: String, rulePattern: String?): Call<Int> {
        val body = JSONObject().put("transactionIds", JSONArray(ids)).put("categoryId", categoryId)
        rulePattern?.let { body.put("rulePattern", it) }
        return send("POST", "/api/v1/transactions/categorize", body, null) { JSONObject(it).optInt("categorized") }
    }

    /** Crea o corrige. La clave de idempotencia evita duplicar si el envío se repite por una mala conexión. */
    fun save(d: TxDraft, idempotencyKey: String = UUID.randomUUID().toString()): Call<Unit> {
        val body = JSONObject().apply {
            put("amount", d.amount)
            put("date", d.date.toString())
            put("accountId", d.accountId)
            if (d.id == null) put("type", d.type.name.replaceFirstChar { it.lowercase() })
            if (d.type == TxType.Transfer) {
                d.targetAccountId?.let { put("targetAccountId", it) }
                d.destinationAmount?.let { put("destinationAmount", it) }
            }
            else put("payee", d.payee.trim())
            put("description", d.description.trim())
            d.categoryId?.let { put("categoryId", it) }
        }
        return if (d.id == null) send("POST", "/api/v1/transactions", body, idempotencyKey) { Unit }
        else send("PATCH", "/api/v1/transactions/${d.id}", body, null) { Unit }
    }

    fun delete(id: String): Call<Unit> = send("DELETE", "/api/v1/transactions/$id", null, null) { Unit }

    // -- transporte -------------------------------------------------------------------------------------------------

    private fun <T> get(path: String, parse: (String) -> T): Call<T> = send("GET", path, null, null, parse = parse)

    private fun <T> send(method: String, path: String, json: JSONObject?, idempotencyKey: String?, readTimeoutMs: Int = 20_000, rawBody: ByteArray? = null, parse: (String) -> T): Call<T> = try {
        val conn = (URL(server + path).openConnection() as HttpURLConnection).apply {
            requestMethod = method
            connectTimeout = 10_000
            readTimeout = readTimeoutMs
            instanceFollowRedirects = false
            setRequestProperty("Accept", "application/json")
            setRequestProperty("Accept-Language", Tr.acceptLanguage)
            setRequestProperty("Authorization", "Bearer $token")
            idempotencyKey?.let { setRequestProperty("Idempotency-Key", it) }
            if (json != null) {
                doOutput = true
                setRequestProperty("Content-Type", "application/json")
                outputStream.use { it.write(json.toString().toByteArray()) }
            } else if (rawBody != null) {
                doOutput = true
                setFixedLengthStreamingMode(rawBody.size)
                setRequestProperty("Content-Type", "application/pdf")
                outputStream.use { it.write(rawBody) }
            }
        }
        val status = conn.responseCode
        when {
            status in 200..299 -> Call.Ok(parse(if (status == 204) "" else conn.inputStream.bufferedReader().use { it.readText() }))
            status == 401 -> Call.Unauthorized("El token ya no es válido. Vincula la app otra vez.")
            status == 403 -> Call.Denied("Este dispositivo no tiene permiso para esto. Genera un código de vinculación nuevo con ese permiso.")
            status == 429 -> Call.Failed("Demasiadas peticiones seguidas. Espera un momento.")
            status in 300..399 -> Call.Failed("El servidor redirige a otra dirección. Usa la dirección final (https://).")
            else -> Call.Failed(problem(conn) ?: Tr.f("El servidor respondió {0}.", status))
        }
    } catch (e: IOException) {
        Call.Failed("No se pudo conectar con el servidor.", offline = true)
    } catch (e: org.json.JSONException) {
        Call.Failed("La respuesta del servidor no se pudo leer.")
    }

    private fun problem(conn: HttpURLConnection): String? = try {
        conn.errorStream?.bufferedReader()?.use { JSONObject(it.readText()).optString("detail").takeIf { d -> d.isNotBlank() } }
    } catch (e: Exception) {
        null
    }

    private fun JSONArray.objects() = (0 until length()).map { getJSONObject(it) }
}
