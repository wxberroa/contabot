package app.contabot.android

import app.contabot.android.i18n.Tr
import app.contabot.android.data.BudgetLine
import app.contabot.android.data.Budgets
import app.contabot.android.data.Fmt
import app.contabot.android.data.Upcoming
import java.time.LocalDate
import java.time.temporal.ChronoUnit

/**
 * Qué avisar y qué no: presupuestos al 80 % y al 100 % y pagos que vencen hoy, mañana o en 3 días (o ya vencidos).
 * Es lógica pura (sin Android) para poder probarla: recibe los datos del servidor y lo que ya se avisó, y devuelve lo nuevo.
 * La clave de cada aviso incluye el mes (presupuestos) o la fecha del pago, así que no se repite aunque el trabajador corra cada hora.
 */
object Alerts {
    const val WARN_PERCENT = 80.0
    const val LIMIT_PERCENT = 100.0

    data class Item(val key: String, val text: String, val urgent: Boolean = false)
    data class Plan(val budgets: List<Item>, val payments: List<Item>) {
        val isEmpty get() = budgets.isEmpty() && payments.isEmpty()
        val keys get() = (budgets + payments).map { it.key }
    }

    fun plan(budgets: List<Budgets>, upcoming: Upcoming?, today: LocalDate, seen: Set<String>): Plan = Plan(
        budgets = budgets.flatMap { b -> b.lines.mapNotNull { budgetItem(b, it) } }.filter { it.key !in seen },
        payments = payments(upcoming, today).filter { it.key !in seen },
    )

    /** Umbral alcanzado: 100, 80 o 0. Un salto directo al 100 % avisa solo del 100, no también del 80. */
    fun level(line: BudgetLine): Int = when {
        line.limit.signum() <= 0 -> 0
        line.percent >= LIMIT_PERCENT -> 100
        line.percent >= WARN_PERCENT -> 80
        else -> 0
    }

    private fun budgetItem(b: Budgets, line: BudgetLine): Item? {
        val level = level(line).takeIf { it > 0 } ?: return null
        val text = Tr.f("{0}: {1} de {2} ({3} %)", line.category, Fmt.money(line.spent, b.currency), Fmt.money(line.limit, b.currency), line.percent.toInt())
        return Item("budget:${b.month}:${b.currency}:${line.categoryId}:$level", Tr.t(if (level >= 100) "Límite alcanzado · " else "Casi agotado · ") + text)
    }

    private fun payments(upcoming: Upcoming?, today: LocalDate): List<Item> = upcoming?.payments.orEmpty().mapNotNull { p ->
        val days = ChronoUnit.DAYS.between(today, p.date).toInt()
        val amount = Fmt.money(p.amount, p.currency)
        when {
            p.overdue -> Item("pay:late:${p.name}:${p.date}", Tr.f("Vencido · {0}: {1}", p.name, amount), urgent = true)
            days in 0..3 -> {
                val bucket = if (days >= 2) 3 else days     // 3 días antes, el día anterior y el mismo día
                val whenText = when (days) { 0 -> Tr.t("Hoy"); 1 -> Tr.t("Mañana"); else -> Tr.f("En {0} días ({1})", days, Fmt.dayShort(p.date)) }
                Item("pay:${p.name}:${p.date}:$bucket", "$whenText · ${p.name}: $amount", urgent = days == 0)
            }
            else -> null
        }
    }
}
