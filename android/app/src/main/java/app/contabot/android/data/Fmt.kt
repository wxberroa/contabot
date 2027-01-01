package app.contabot.android.data

import app.contabot.android.i18n.Tr
import java.math.BigDecimal
import java.math.RoundingMode
import java.text.DecimalFormat
import java.text.DecimalFormatSymbols
import java.time.LocalDate
import java.time.format.TextStyle
import java.util.Locale

/**
 * Formato de presentación, idéntico al de la web (`Fmt.cs`): es-ES, signo tipográfico «−», símbolo y decimales del
 * catálogo de monedas del servidor.
 */
object Fmt {
    private val es = Locale.forLanguageTag("es-ES")   // el euro se escribe a la española en cualquier idioma
    private val symbols = DecimalFormatSymbols(es)
    private val loc get() = Tr.locale
    private const val MINUS = "−"

    @Volatile private var catalog: Map<String, Currency> = emptyMap()

    fun load(currencies: List<Currency>) { catalog = currencies.associateBy { it.code } }

    fun symbol(code: String) = catalog[code]?.symbol ?: code
    private fun decimals(code: String) = catalog[code]?.decimals ?: 2

    private val enSymbols = DecimalFormatSymbols(Locale.US)

    /** Misma regla que la web: el euro a la española («1.234,56 €»); el resto con el símbolo delante («RD$1,234.56»). */
    private fun symbolAfter(code: String) = code == "EUR"

    private fun number(v: BigDecimal, decimals: Int, code: String): String {
        val df = DecimalFormat(if (decimals > 0) "#,##0." + "0".repeat(decimals) else "#,##0", if (symbolAfter(code)) symbols else enSymbols)
        return df.format(v.abs().setScale(decimals, RoundingMode.HALF_UP))
    }

    private fun write(sign: String, v: BigDecimal, code: String): String {
        val n = number(v, decimals(code), code)
        return if (symbolAfter(code)) "$sign$n ${symbol(code)}" else "$sign${symbol(code)}$n"
    }

    /** «−8.636,73 €» o «−RD$8,636.73». */
    fun money(v: BigDecimal, currency: String): String {
        val negative = v.setScale(decimals(currency), RoundingMode.HALF_UP).signum() < 0
        return write(if (negative) MINUS else "", v, currency)
    }

    fun abs(v: BigDecimal, currency: String) = money(v.abs(), currency)

    /** Con signo explícito: «+12,00 €» (ingreso), «−12,00 €» (gasto). */
    fun signed(v: BigDecimal, currency: String, positive: Boolean) =
        write(if (positive) "+" else MINUS, v, currency)

    fun percent(v: Double) = (if (v > 0) "+" else if (v < 0) MINUS else "") + Math.abs(v).let { "%.0f".format(loc, it) } + " %"

    /** Lee un importe escrito por una persona: «12,50», «12.50» y «1.234,56». Misma regla que la web. */
    fun parseAmount(text: String): BigDecimal? {
        var t = text.trim().replace(" ", "").replace("€", "").replace("$", "")
        if (t.isEmpty()) return null
        val comma = t.lastIndexOf(',')
        val dot = t.lastIndexOf('.')
        t = when {
            comma >= 0 && dot >= 0 -> if (comma > dot) t.replace(".", "").replace(',', '.') else t.replace(",", "")
            comma >= 0 -> t.replace(',', '.')
            dot >= 0 && Regex("^\\d{1,3}(\\.\\d{3})+$").matches(t) -> t.replace(".", "")
            else -> t
        }
        return t.toBigDecimalOrNull()
    }

    fun kind(kind: String) = when (kind) {
        "Checking" -> Tr.t("Cuenta corriente"); "Savings" -> Tr.t("Ahorro"); "Cash" -> Tr.t("Efectivo"); "Investment" -> Tr.t("Inversión")
        "CreditCard" -> Tr.t("Tarjeta de crédito"); "Loan" -> Tr.t("Préstamo"); "Mortgage" -> Tr.t("Hipoteca")
        else -> kind
    }

    fun type(t: TxType) = when (t) { TxType.Expense -> Tr.t("Gasto"); TxType.Income -> Tr.t("Ingreso"); TxType.Transfer -> Tr.t("Transferencia") }

    private fun month(d: LocalDate) = d.month.getDisplayName(TextStyle.SHORT, loc).trimEnd('.')

    fun day(d: LocalDate) = "${d.dayOfMonth} ${month(d)} ${d.year}"
    fun dayShort(d: LocalDate) = "%02d/%02d".format(d.dayOfMonth, d.monthValue)
    /** Etiqueta de un día en el eje de una gráfica diaria: con muchos días solo salen algunos (cada 2 o cada 5) para que no se amontonen. */
    fun dayLabel(d: LocalDate, index: Int, total: Int): String {
        val step = when { total <= 8 -> 1; total <= 16 -> 2; else -> 5 }
        val last = index == total - 1
        return if (index % step == 0 || last) d.dayOfMonth.toString() else ""
    }

    fun monthShort(d: LocalDate) = d.month.getDisplayName(TextStyle.SHORT, loc).trimEnd('.').replaceFirstChar { it.uppercase() }

    fun monthName(d: LocalDate) = d.month.getDisplayName(TextStyle.FULL, loc).replaceFirstChar { it.uppercase() } + " " + d.year

    /** Cabecera de día de la lista: «Hoy», «Ayer» o «14 dic». */
    fun dayHeader(d: LocalDate, today: LocalDate): String = when (d) {
        today -> Tr.t("Hoy")
        today.minusDays(1) -> Tr.t("Ayer")
        else -> "${d.dayOfMonth} ${month(d)}" + if (d.year != today.year) " ${d.year}" else ""
    }
}
