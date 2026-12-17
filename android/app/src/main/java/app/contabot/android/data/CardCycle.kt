package app.contabot.android.data

import java.time.LocalDate

/** Ciclo de una tarjeta de crédito. Mismas reglas que `CardCycle.cs` del servidor, para que la app y la web coincidan. */
object CardCycle {
    private fun statement(year: Int, month: Int, day: Int): LocalDate {
        val first = LocalDate.of(year, month, 1)
        return first.withDayOfMonth(minOf(day, first.lengthOfMonth()))
    }

    /** Último corte ocurrido hasta [today] (incluido hoy). */
    fun lastStatement(day: Int, today: LocalDate): LocalDate {
        val thisMonth = statement(today.year, today.monthValue, day)
        if (!thisMonth.isAfter(today)) return thisMonth
        val previous = today.withDayOfMonth(1).minusMonths(1)
        return statement(previous.year, previous.monthValue, day)
    }

    fun nextStatement(day: Int, today: LocalDate): LocalDate {
        val next = lastStatement(day, today).withDayOfMonth(1).plusMonths(1)
        return statement(next.year, next.monthValue, day)
    }

    /** Próxima fecha límite de pago: la del último corte si aún no ha vencido (hoy incluido); si no, la del siguiente. */
    fun nextDueDate(day: Int, graceDays: Int, today: LocalDate): LocalDate {
        val due = lastStatement(day, today).plusDays(graceDays.toLong())
        return if (!due.isBefore(today)) due else nextStatement(day, today).plusDays(graceDays.toLong())
    }
}
