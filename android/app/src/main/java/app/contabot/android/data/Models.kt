package app.contabot.android.data

import org.json.JSONArray
import org.json.JSONObject
import java.math.BigDecimal
import java.time.LocalDate

/** Modelos de lectura de la API v1. Los importes son BigDecimal: nunca coma flotante con dinero. */

data class Account(
    val id: String,
    val name: String,
    val kind: String,
    val group: String,
    val currency: String,
    val balance: BigDecimal,
    val isActive: Boolean,
    val creditLimit: BigDecimal?,
    val availableCredit: BigDecimal?,
    val institution: String?,
    val statementDay: Int?,
    val graceDays: Int?,
    val monthlyPayment: BigDecimal?,
    val termMonths: Int?,
    val accountNumber: String?,
    /** Tarjetas con corte configurado: lo que falta por pagar del último corte. */
    val statement: CardStatement? = null,
) {
    val isLiability get() = group == "Liability"
    val isCard get() = kind == "CreditCard"

    /** Porcentaje usado del límite (solo tarjetas con límite). */
    val usedPercent: Int?
        get() {
            val limit = creditLimit ?: return null
            if (limit.signum() <= 0) return null
            return balance.negate().max(BigDecimal.ZERO).multiply(BigDecimal(100)).divide(limit, 0, java.math.RoundingMode.HALF_UP).toInt()
        }

    /** Últimos dígitos guardados, para el «•••• 1234». */
    val last4: String? get() = accountNumber?.filter { it.isDigit() }?.takeLast(4)?.takeIf { it.isNotEmpty() }

    companion object {
        fun from(o: JSONObject) = Account(
            id = o.getString("id"), name = o.getString("name"), kind = o.optString("kind"), group = o.optString("group"),
            currency = o.optString("currency"), balance = o.money("balance"), isActive = o.optBoolean("isActive", true),
            creditLimit = o.moneyOrNull("creditLimit"), availableCredit = o.moneyOrNull("availableCredit"),
            institution = o.strOrNull("institution"), statementDay = o.intOrNull("statementDay"), graceDays = o.intOrNull("graceDays"),
            monthlyPayment = o.moneyOrNull("monthlyPayment"), termMonths = o.intOrNull("termMonths"), accountNumber = o.strOrNull("accountNumber"),
            statement = o.optJSONObject("statement")?.let(CardStatement::from),
        )
    }
}

/** Último corte de una tarjeta: [toPay] es lo que falta por pagar de él (lo gastado después va al ciclo siguiente). */
data class CardStatement(
    val statementDate: LocalDate,
    val dueDate: LocalDate,
    val statementBalance: BigDecimal,
    val paidSince: BigDecimal,
    val toPay: BigDecimal,
    val overdue: Boolean,
) {
    companion object {
        fun from(o: JSONObject) = CardStatement(
            LocalDate.parse(o.getString("statementDate")), LocalDate.parse(o.getString("dueDate")),
            o.money("statementBalance"), o.money("paidSince"), o.money("toPay"), o.optBoolean("overdue"),
        )
    }
}

data class Category(val id: String, val name: String, val color: String?) {
    companion object { fun from(o: JSONObject) = Category(o.getString("id"), o.getString("name"), o.strOrNull("color")) }
}

enum class TxType { Expense, Income, Transfer;
    companion object { fun from(s: String) = entries.firstOrNull { it.name.equals(s, ignoreCase = true) } ?: Expense }
}

data class Tx(
    val id: String,
    val date: LocalDate,
    val description: String,
    val amount: BigDecimal,
    val currency: String,
    val type: TxType,
    val sourceId: String,
    val sourceName: String,
    val destinationId: String,
    val destinationName: String,
    val categoryId: String?,
    val categoryName: String?,
    /** Solo transferencias entre monedas distintas: lo que recibe el destino, en su moneda. */
    val destinationAmount: BigDecimal? = null,
    val destinationCurrency: String? = null,
) {
    /** Lo que se ve como «comercio»: el destino de un gasto, la fuente de un ingreso. */
    val counterparty: String get() = when (type) { TxType.Expense -> destinationName; TxType.Income -> sourceName; TxType.Transfer -> "$sourceName → $destinationName" }

    companion object {
        fun from(o: JSONObject) = Tx(
            id = o.getString("id"), date = LocalDate.parse(o.getString("date")), description = o.optString("description"),
            amount = o.money("amount"), currency = o.optString("currency"), type = TxType.from(o.optString("type")),
            sourceId = o.getString("sourceAccountId"), sourceName = o.optString("sourceName"),
            destinationId = o.getString("destinationAccountId"), destinationName = o.optString("destinationName"),
            categoryId = o.strOrNull("categoryId"), categoryName = o.strOrNull("categoryName"),
            destinationAmount = o.moneyOrNull("destinationAmount"),
            destinationCurrency = o.strOrNull("destinationCurrency"),
        )
    }
}

data class CategorySpend(val category: String, val amount: BigDecimal)

data class Summary(
    val month: String,
    val currency: String,
    val assets: BigDecimal,
    val debts: BigDecimal,
    val netWorth: BigDecimal,
    val income: BigDecimal,
    val expenses: BigDecimal,
    val net: BigDecimal,
    val byCategory: List<CategorySpend>,
    val currencies: List<String>,
) {
    companion object {
        fun from(o: JSONObject) = Summary(
            month = o.optString("month"), currency = o.optString("currency"), assets = o.money("assets"), debts = o.money("debts"),
            netWorth = o.money("netWorth"), income = o.money("monthIncome"), expenses = o.money("monthExpenses"), net = o.money("monthNet"),
            byCategory = o.optJSONArray("spendingByCategory").list { CategorySpend(it.optString("category"), it.money("amount")) },
            currencies = o.optJSONArray("currenciesInUse").strings(),
        )
    }
}

/** Presupuesto de una categoría en el mes. [percent] puede pasar de 100. */
data class BudgetLine(val categoryId: String, val category: String, val limit: BigDecimal, val spent: BigDecimal, val remaining: BigDecimal, val percent: Double)

data class Budgets(val month: String, val currency: String, val lines: List<BudgetLine>) {
    companion object {
        fun from(o: JSONObject) = Budgets(
            month = o.optString("month"), currency = o.optString("currency"),
            lines = o.optJSONArray("budgets").list {
                BudgetLine(it.getString("categoryId"), it.optString("category"), it.money("limit"), it.money("spent"), it.money("remaining"), it.optDouble("percent", 0.0))
            },
        )
    }
}

/** Un pago próximo: un recurrente que toca o la fecha límite de una tarjeta (con lo que queda por pagar de su corte). */
data class UpcomingPayment(val date: LocalDate, val name: String, val amount: BigDecimal, val currency: String, val isCard: Boolean, val account: String?, val overdue: Boolean)

data class FixedLeft(val currency: String, val amount: BigDecimal, val count: Int)

data class Upcoming(val payments: List<UpcomingPayment>, val fixedLeft: List<FixedLeft>) {
    companion object {
        fun from(o: JSONObject) = Upcoming(
            payments = o.optJSONArray("payments").list {
                UpcomingPayment(LocalDate.parse(it.getString("date")), it.optString("name"), it.money("amount"), it.optString("currency"),
                    it.optString("kind") == "card", it.strOrNull("account"), it.optBoolean("overdue"))
            },
            fixedLeft = o.optJSONArray("fixedLeftThisMonth").list { FixedLeft(it.optString("currency"), it.money("amount"), it.optInt("count")) },
        )
    }
}

data class MonthPoint(val month: LocalDate, val income: BigDecimal, val expenses: BigDecimal, val netWorth: BigDecimal, val inProgress: Boolean)

data class CategoryTrend(val name: String, val averagePerMonth: BigDecimal, val share: Double, val changePercent: Double?, val monthly: List<BigDecimal>)

data class MicroPayee(val name: String, val count: Int, val total: BigDecimal)

/** Periodo de las estadísticas: los mismos que ofrece la web. */
sealed interface StatsPeriod {
    data class Months(val n: Int) : StatsPeriod
    data class Days(val n: Int) : StatsPeriod
    /**
     * Del día 1 a hoy, comparado con el mismo tramo del mes anterior. Se manda también `days` para que un servidor anterior,
     * que no conoce `monthToDate`, devuelva igualmente los totales del mes (solo compararía con los días previos).
     */
    data object ThisMonth : StatsPeriod

    fun query(today: LocalDate = LocalDate.now()): String = when (this) {
        is Months -> "months=$n"
        is Days -> "days=$n"
        ThisMonth -> "days=${today.dayOfMonth}&monthToDate=true"
    }
}

data class Stats(
    val currency: String,
    val currencies: List<String>,
    val months: Int,
    /** Modo por días: N días analizados. Las cifras son el total del periodo, no medias mensuales. */
    val days: Int?,
    val hasData: Boolean,
    val provisional: Boolean,
    val series: List<MonthPoint>,
    val avgIncome: BigDecimal,
    val avgExpenses: BigDecimal,
    val incomeChange: Double?,
    val expensesChange: Double?,
    val savingsRate: Double?,
    val netWorth: BigDecimal,
    val netWorthChange: BigDecimal,
    val categories: List<CategoryTrend>,
    val microTotal: BigDecimal,
    val microCount: Int,
    val microAnnual: BigDecimal,
    val microPayees: List<MicroPayee>,
) {
    companion object {
        fun from(o: JSONObject): Stats {
            val micro = o.optJSONObject("micro")
            return Stats(
                currency = o.optString("currency"), currencies = o.optJSONArray("currenciesInUse").strings(), months = o.optInt("months"), days = o.intOrNull("days"),
                hasData = o.optBoolean("hasData"), provisional = o.optBoolean("provisional"),
                series = o.optJSONArray("series").list {
                    MonthPoint(LocalDate.parse(it.getString("month")), it.money("income"), it.money("expenses"), it.money("netWorth"), it.optBoolean("inProgress"))
                },
                avgIncome = o.money("avgIncome"), avgExpenses = o.money("avgExpenses"),
                incomeChange = o.doubleOrNull("incomeChangePercent"), expensesChange = o.doubleOrNull("expensesChangePercent"),
                savingsRate = o.doubleOrNull("savingsRate"), netWorth = o.money("netWorth"), netWorthChange = o.money("netWorthChange"),
                categories = o.optJSONArray("categories").list {
                    CategoryTrend(it.optString("name"), it.money("averagePerMonth"), it.optDouble("share", 0.0), it.doubleOrNull("changePercent"),
                        it.optJSONArray("monthly").values { v -> BigDecimal(v.toString()) })
                },
                microTotal = micro?.money("total") ?: BigDecimal.ZERO, microCount = micro?.optInt("count") ?: 0,
                microAnnual = micro?.money("annualProjection") ?: BigDecimal.ZERO,
                microPayees = micro?.optJSONArray("payees").list { MicroPayee(it.optString("name"), it.optInt("count"), it.money("total")) },
            )
        }
    }
}

data class Currency(val code: String, val name: String, val symbol: String, val decimals: Int)

/** Qué token es este y qué puede hacer hoy (ya recortado al rol de su dueño). */
data class TokenInfo(val name: String, val scopes: Set<String>, val language: String? = null) {
    fun can(scope: String) = scope in scopes
}

object Scope {
    const val AccountsRead = "accounts:read"
    const val CategoriesRead = "categories:read"
    const val CategoriesWrite = "categories:write"
    const val TransactionsRead = "transactions:read"
    const val TransactionsWrite = "transactions:write"
    const val TransactionsUpdate = "transactions:update"
    const val TransactionsDelete = "transactions:delete"
    const val StatsRead = "stats:read"
    const val SummaryRead = "summary:read"
    const val AiChat = "ai:chat"
}

/** Un movimiento que la persona escribe o corrige. [id] != null = corrección. */
data class TxDraft(
    val id: String?,
    val type: TxType,
    val date: LocalDate,
    val amount: BigDecimal,
    val accountId: String,
    val targetAccountId: String?,
    val payee: String,
    val description: String,
    val categoryId: String?,
    /** Transferencia entre monedas distintas: lo que recibe la cuenta de destino. */
    val destinationAmount: BigDecimal? = null,
)

// -- ayudas de JSON ----------------------------------------------------------------------------------------------------

internal fun JSONObject.strOrNull(key: String): String? = if (isNull(key) || !has(key)) null else optString(key).takeIf { it.isNotEmpty() }
internal fun JSONObject.intOrNull(key: String): Int? = if (isNull(key) || !has(key)) null else optInt(key)
internal fun JSONObject.doubleOrNull(key: String): Double? = if (isNull(key) || !has(key)) null else optDouble(key)

/** Importe exacto: se lee del texto del JSON, no de un Double. */
internal fun JSONObject.money(key: String): BigDecimal = if (isNull(key) || !has(key)) BigDecimal.ZERO else BigDecimal(get(key).toString())
internal fun JSONObject.moneyOrNull(key: String): BigDecimal? = if (isNull(key) || !has(key)) null else BigDecimal(get(key).toString())

internal fun JSONArray?.strings(): List<String> = if (this == null) emptyList() else (0 until length()).map { getString(it) }
internal fun <T> JSONArray?.list(map: (JSONObject) -> T): List<T> =
    if (this == null) emptyList() else (0 until length()).map { map(getJSONObject(it)) }
internal fun <T> JSONArray?.values(map: (Any) -> T): List<T> =
    if (this == null) emptyList() else (0 until length()).map { map(get(it)) }

/** Modelos de IA entre los que se puede elegir; [succeeded] = false trae el motivo en [error] (chat desactivado, proveedor caído…). */
data class ChatModels(val succeeded: Boolean, val models: List<String>, val default: String?, val error: String?)

data class ChatAnswer(val succeeded: Boolean, val text: String?, val error: String?, val charts: List<ChatChart> = emptyList(), val transcript: String? = null,
    val proposals: List<ChatProposal> = emptyList(), val reconciliation: ChatReconciliation? = null)

/** Gráfica pedida por la respuesta, con datos reales del servidor. [kind]: columns, line o bars; [role] de cada serie: income, expense o accent. */
data class ChatChart(
    val id: String, val kind: String, val currency: String, val daily: Boolean,
    val dates: List<LocalDate>, val names: List<String>, val series: List<ChatSeries>, val lastInProgress: Boolean,
    val from: LocalDate? = null, val to: LocalDate? = null, val grain: String? = null,
) {
    companion object {
        fun from(o: JSONObject): ChatChart {
            fun strings(key: String) = o.optJSONArray(key)?.let { a -> (0 until a.length()).map { a.getString(it) } } ?: emptyList()
            val series = o.optJSONArray("series")?.let { a ->
                (0 until a.length()).map { i ->
                    val s = a.getJSONObject(i)
                    val v = s.getJSONArray("values")
                    ChatSeries(s.optString("role"), (0 until v.length()).map { BigDecimal(v.get(it).toString()) })
                }
            } ?: emptyList()
            return ChatChart(o.optString("id"), o.optString("kind"), o.optString("currency"), o.optBoolean("daily"),
                strings("dates").map { LocalDate.parse(it) }, strings("names"), series, o.optBoolean("lastInProgress"),
                o.strOrNull("from")?.let { LocalDate.parse(it) }, o.strOrNull("to")?.let { LocalDate.parse(it) }, o.strOrNull("grain"))
        }
    }
}

data class ChatSeries(val role: String, val values: List<BigDecimal>)

/** Un turno ya mostrado en la conversación. [model] es el que respondió (solo en respuestas); [failed] = es un aviso de error, no una respuesta. */
data class ChatTurn(val fromUser: Boolean, val text: String, val model: String? = null, val failed: Boolean = false, val charts: List<ChatChart> = emptyList(), val transcript: String? = null,
    val proposals: List<ChatProposal> = emptyList(), val reconciliation: ChatReconciliation? = null)

/** Estado de un PDF subido: ready, needspassword, wrongpassword o failed. */
data class StatementInfo(val id: String, val fileName: String, val state: String, val chunks: Int, val error: String?) {
    val ready get() = state == "ready"
    val locked get() = state == "needspassword" || state == "wrongpassword"

    companion object {
        fun from(o: JSONObject) = StatementInfo(o.optString("id"), o.optString("fileName"), o.optString("state"), o.optInt("chunks"), o.strOrNull("error"))
    }
}

/**
 * Resultado de conciliar un estado de cuenta de tarjeta. Los [missing] NO están guardados: se registran solo al confirmar.
 * Los pagos a la tarjeta y los sobrantes son solo informativos.
 */
data class ChatReconciliation(
    val accountName: String, val currency: String, val statementLines: Int, val matched: Int,
    val missing: List<ChatProposal>, val payments: List<String>, val notOnStatement: List<String>,
) {
    companion object {
        fun from(o: JSONObject): ChatReconciliation {
            fun strings(name: String) = o.optJSONArray(name)?.let { a -> (0 until a.length()).map { a.getString(it) } } ?: emptyList()
            return ChatReconciliation(
                o.optString("accountName"), o.optString("currency"), o.optInt("statementLines"), o.optInt("matched"),
                o.optJSONArray("missing")?.let { a -> (0 until a.length()).map { ChatProposal.from(a.getJSONObject(it)) } } ?: emptyList(),
                strings("payments"), strings("notOnStatement"),
            )
        }
    }
}

/**
 * Un movimiento que la IA propone a partir de lo que contó la persona. NO está guardado: solo se crea al confirmar.
 * [key] identifica la propuesta (y sirve de clave de idempotencia, así un doble toque nunca duplica).
 */
data class ChatProposal(
    val key: String, val type: TxType, val date: LocalDate, val amount: BigDecimal, val currency: String,
    val accountId: String, val accountName: String, val payee: String, val description: String?, val categoryId: String?, val categoryName: String?,
) {
    companion object {
        fun from(o: JSONObject) = ChatProposal(
            java.util.UUID.randomUUID().toString(), TxType.from(o.optString("type")), LocalDate.parse(o.getString("date")), BigDecimal(o.get("amount").toString()),
            o.optString("currency"), o.getString("accountId"), o.optString("accountName"), o.optString("payee"),
            o.strOrNull("description"), o.strOrNull("categoryId"), o.strOrNull("categoryName"),
        )
    }
}

/** Una categoría que la IA propone para varios movimientos sin categoría del mismo comercio. NO se aplica hasta que la persona la acepta. */
data class CategorySuggestion(
    val text: String, val count: Int, val total: BigDecimal, val currency: String,
    val categoryId: String, val categoryName: String, val transactionIds: List<String>,
) {
    /** Clave estable dentro de la lista: dos grupos nunca comparten texto y moneda. */
    val key get() = "$text|$currency"

    companion object {
        fun from(o: JSONObject) = CategorySuggestion(
            o.optString("text"), o.optInt("count"), BigDecimal(o.get("total").toString()), o.optString("currency"),
            o.getString("categoryId"), o.optString("categoryName"), o.optJSONArray("transactionIds").strings(),
        )
    }
}

data class CategorySuggestions(val succeeded: Boolean, val error: String?, val items: List<CategorySuggestion>)
