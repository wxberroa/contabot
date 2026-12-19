package app.contabot.android

import java.math.BigDecimal

data class ParsedPayment(
    val amount: BigDecimal,
    val currency: String?,
    val merchant: String?,
    val cardLast4: String?,
    val isIncome: Boolean,
)

/**
 * Interpreta el texto de una notificación de pago. Los bancos y las carteras no publican un formato fijo, así que es
 * deliberadamente prudente: si no encuentra un importe junto a una palabra de pago, devuelve null y la notificación
 * queda en «Sin interpretar» para que la veas, en vez de registrar algo erróneo.
 */
object PaymentParser {
    private val symbols = mapOf("€" to "EUR", "£" to "GBP", "¥" to "JPY")
    private val codes = "EUR|USD|GBP|MXN|COP|ARS|CLP|PEN|BRL|CHF|CAD|JPY|DOP|UYU|BOB|PYG|VES|GTQ|CRC|HNL|NIO|PAB"

    private const val NUM = """\d{1,3}(?:[.,   ]\d{3})+(?:[.,]\d{1,2})?|\d+(?:[.,]\d{1,2})?"""
    private val amountAfter = Regex("""($NUM)\s?(€|£|¥|US\$|\$|$codes)""", RegexOption.IGNORE_CASE)
    private val amountBefore = Regex("""(€|£|¥|US\$|\$|$codes)\s?($NUM)""", RegexOption.IGNORE_CASE)

    private val cardRegex = Regex(
        """(?:[*•·]{2,}|x{2,}|\.{3}|…|terminad[ao]\s+en|acabad[ao]\s+en|que\s+termina\s+en|ending\s+in|tarjeta\s+(?:con\s+)?(?:final|n[úu]mero)?)\s*[*•·x]*\s*(\d{4})(?![\p{L}\p{N}])""",
        RegexOption.IGNORE_CASE,
    )
    private val paymentWords = Regex(
        """(?<![\p{L}\p{N}])(pago|pagaste|has pagado|compra|cargo|gasto|gastaste|payment|paid|purchase|spent|charged|tap to pay|devoluci[óo]n|reembolso|refund|abono|recibiste|has recibido|ingreso)(?![\p{L}\p{N}])""",
        RegexOption.IGNORE_CASE,
    )
    private val incomeWords = Regex("""(?<![\p{L}\p{N}])(devoluci[óo]n|reembolso|refund|abono|recibiste|has recibido|ingreso|te han enviado|received)(?![\p{L}\p{N}])""", RegexOption.IGNORE_CASE)
    private val merchantAfter = Regex("""(?<![\p{L}\p{N}])(?:en|at|a|to)\s+([^\n.;,|·•]{2,50})""", RegexOption.IGNORE_CASE)
    /** En devoluciones el comercio va tras «de»: «Devolución de 12,00 € de Farmacia Central». */
    private val merchantFrom = Regex("""(?<![\p{L}\p{N}])(?:de|from|desde)\s+([^\n.;,|·•]{2,50})""", RegexOption.IGNORE_CASE)
    private val noise = Regex(
        """(?<![\p{L}\p{N}])(pago|pagaste|has pagado|realizado|compra|cargo|con|tu|tarjeta|visa|mastercard|amex|american express|maestro|debit|credit|d[ée]bito|cr[ée]dito|google wallet|google pay|apple pay|wallet|payment|paid|purchase|with|using|usando|contactless|sin contacto|por|de|la|el|a|en|at)(?![\p{L}\p{N}])""",
        RegexOption.IGNORE_CASE,
    )

    /**
     * Formato de Google Wallet: el título es el comercio y el texto empieza por el importe y sigue con la tarjeta,
     * p. ej. «LAB REF HIGUEY · DOP 5,269.40 con Qik Mastercard ••0912». No trae ninguna palabra de pago.
     */
    private val walletForm = Regex("""^\s*(?:(?:€|£|¥|US\$|\$|$codes)\s?(?:$NUM)|(?:$NUM)\s?(?:€|£|¥|US\$|\$|$codes))\s+(?:con|with|using|usando)\s""", RegexOption.IGNORE_CASE)

    fun parse(title: String?, text: String?): ParsedPayment? {
        val full = listOfNotNull(title, text).joinToString("\n").trim()
        val wallet = !title.isNullOrBlank() && text != null && walletForm.containsMatchIn(text) && cardRegex.containsMatchIn(text)
        if (full.isEmpty() || (!wallet && !paymentWords.containsMatchIn(full))) return null

        val (amount, currency, span) = findAmount(full) ?: return null
        if (amount.signum() <= 0) return null

        val card = cardRegex.find(full)?.groupValues?.get(1)
        val withoutAmount = full.removeRange(span)
        return ParsedPayment(
            amount = amount,
            currency = currency,
            merchant = if (wallet) tidy(title!!) else findMerchant(title, text, withoutAmount, incomeWords.containsMatchIn(full)),
            cardLast4 = card,
            isIncome = incomeWords.containsMatchIn(full),
        )
    }

    private fun findAmount(text: String): Triple<BigDecimal, String?, IntRange>? {
        val after = amountAfter.find(text)
        val before = amountBefore.find(text)
        val match = listOfNotNull(after, before).minByOrNull { it.range.first } ?: return null
        val isAfter = match === after
        val number = match.groupValues[if (isAfter) 1 else 2]
        val unit = match.groupValues[if (isAfter) 2 else 1].uppercase()
        val currency = symbols[unit] ?: unit.takeIf { it.length == 3 && it.all(Char::isLetter) } // «$» es ambiguo: no se asume
        return normalizeNumber(number)?.let { Triple(it, currency, match.range) }
    }

    /** «1.234,56», «1,234.56», «4,50», «4.5», «1 234» → decimal. El último separador con 1–2 cifras detrás es el decimal. */
    fun normalizeNumber(raw: String): BigDecimal? {
        val s = raw.trim().replace(' ', ' ').replace(' ', ' ')
        val lastSep = s.indexOfLast { it == ',' || it == '.' }
        val decimalAt = if (lastSep >= 0 && s.length - lastSep - 1 in 1..2) lastSep else -1
        val digits = StringBuilder()
        s.forEachIndexed { i, c ->
            when {
                c.isDigit() -> digits.append(c)
                i == decimalAt -> digits.append('.')
            }
        }
        return digits.toString().toBigDecimalOrNull()
    }

    private fun findMerchant(title: String?, text: String?, withoutAmount: String, income: Boolean): String? {
        // 1) «… en Cafetería Sol» / «… at Starbucks»
        for (source in listOfNotNull(text, title)) {
            val cleaned = source.replace(amountAfter, " ").replace(amountBefore, " ")
            merchantAfter.find(cleaned)?.groupValues?.get(1)?.let { tidy(it) }?.let { return it }
        }
        if (income) for (source in listOfNotNull(text, title)) {
            val cleaned = source.replace(amountAfter, " ").replace(amountBefore, " ")
            merchantFrom.findAll(cleaned).map { m -> m.groupValues[1] }.mapNotNull { tidy(it) }.firstOrNull()?.let { return it }
        }
        // 2) Una línea que, quitado el ruido, conserve algo con letras: suele ser el comercio.
        return withoutAmount.lines()
            .map { tidy(it) }
            .firstOrNull { it != null && it.any(Char::isLetter) }
    }

    private fun tidy(raw: String): String? {
        var s = raw.replace(cardRegex, " ").replace(amountAfter, " ").replace(amountBefore, " ")
        s = s.replace(noise, " ").replace(Regex("""[^\p{L}\p{N}&'’.\- ]"""), " ").replace(Regex("""\s+"""), " ").trim(' ', '.', '-')
        return s.takeIf { it.length >= 2 && it.any(Char::isLetter) }?.take(50)
    }
}
