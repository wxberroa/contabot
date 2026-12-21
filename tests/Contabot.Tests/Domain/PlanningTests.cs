using Contabot.Domain.Accounts;
using Contabot.Domain.Budgets;
using Contabot.Domain.Categories;
using Contabot.Domain.Recurring;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using static Contabot.Tests.Domain.TestData;

namespace Contabot.Tests.Domain;

public class RecurrenceTests
{
    [Theory]
    [InlineData(Frequency.Weekly, "2026-12-05", "2026-12-05", "2026-12-12")]
    [InlineData(Frequency.Monthly, "2026-01-31", "2026-01-31", "2026-02-28")]   // mes corto: último día
    [InlineData(Frequency.Monthly, "2026-01-31", "2026-02-28", "2026-03-31")]   // sin deriva: vuelve al 31
    [InlineData(Frequency.Monthly, "2026-12-15", "2026-12-15", "2027-01-15")]   // cambio de año
    [InlineData(Frequency.Yearly, "2028-02-29", "2028-02-29", "2029-02-28")]    // bisiesto → 28
    [InlineData(Frequency.Yearly, "2028-02-29", "2029-02-28", "2030-02-28")]
    public void La_siguiente_ocurrencia_respeta_el_dia_ancla(Frequency f, string anchor, string current, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), Recurrence.Next(f, DateOnly.Parse(anchor), DateOnly.Parse(current)));
    }

    [Fact]
    public void La_primera_ocurrencia_desde_una_fecha_salta_las_pasadas()
    {
        var anchor = new DateOnly(2026, 1, 15);
        Assert.Equal(new DateOnly(2026, 12, 15),
            Recurrence.FirstOnOrAfter(Frequency.Monthly, anchor, anchor, new DateOnly(2026, 12, 2)));
        Assert.Equal(new DateOnly(2026, 12, 15),
            Recurrence.FirstOnOrAfter(Frequency.Monthly, anchor, anchor, new DateOnly(2026, 12, 15)));
    }
}

public class RecurringTransactionTests
{
    private readonly Account _bank = Own("Banco", AccountKind.Checking);
    private readonly Account _landlord = External("Casero", AccountKind.Expense);

    private RecurringTransaction Rent(DateOnly first, DateOnly? end = null) =>
        RecurringTransaction.Create("Alquiler", Eur(600m), _bank, _landlord, null, Frequency.Monthly, first, end);

    [Fact]
    public void Genera_las_ocurrencias_vencidas_y_avanza_el_calendario()
    {
        var rent = Rent(new DateOnly(2026, 10, 5));

        var created = rent.GenerateDue(new DateOnly(2026, 12, 12), _bank, _landlord);

        Assert.Equal([new DateOnly(2026, 10, 5), new DateOnly(2026, 11, 5), new DateOnly(2026, 12, 5)],
            created.Select(t => t.Date));
        Assert.All(created, t => Assert.Equal(TransactionType.Expense, t.Type));
        Assert.Equal(new DateOnly(2027, 1, 5), rent.NextDue);
        Assert.True(rent.IsActive);
        Assert.Empty(rent.GenerateDue(new DateOnly(2026, 12, 12), _bank, _landlord)); // ya al día: no repite
    }

    [Fact]
    public void Termina_sola_al_pasar_la_fecha_final()
    {
        var rent = Rent(new DateOnly(2026, 10, 5), end: new DateOnly(2026, 11, 20));

        var created = rent.GenerateDue(new DateOnly(2027, 6, 1), _bank, _landlord);

        Assert.Equal(2, created.Count);
        Assert.False(rent.IsActive);
        Assert.Null(rent.LastError);
    }

    [Fact]
    public void Se_pausa_con_el_motivo_si_una_ocurrencia_no_es_valida()
    {
        var rent = Rent(new DateOnly(2026, 10, 5));
        _bank.ChangeOpeningDate(new DateOnly(2026, 11, 20)); // la cuenta «empieza» después de la primera ocurrencia

        var created = rent.GenerateDue(new DateOnly(2026, 12, 12), _bank, _landlord);

        Assert.Empty(created);
        Assert.False(rent.IsActive);
        Assert.Contains("05/10/2026", rent.LastError);
        Assert.Equal(new DateOnly(2026, 10, 5), rent.NextDue); // no avanza: al corregirlo se retoma desde ahí
    }

    [Fact]
    public void Reanudar_no_recupera_lo_que_se_salto()
    {
        var rent = Rent(new DateOnly(2026, 1, 5));
        rent.Pause();

        rent.Resume(new DateOnly(2026, 12, 12));

        Assert.True(rent.IsActive);
        Assert.Equal(new DateOnly(2027, 1, 5), rent.NextDue);
    }

    [Fact]
    public void Saltar_la_proxima_avanza_el_calendario_sin_crear_el_movimiento()
    {
        var rent = Rent(new DateOnly(2026, 12, 5));

        rent.SkipNext();

        Assert.Equal(new DateOnly(2027, 1, 5), rent.NextDue);
        Assert.True(rent.IsActive);
        Assert.Empty(rent.GenerateDue(new DateOnly(2026, 12, 31), _bank, _landlord)); // diciembre ya no se crea
    }

    [Fact]
    public void Saltar_la_ultima_ocurrencia_lo_termina_y_uno_pausado_no_se_puede_saltar()
    {
        var rent = Rent(new DateOnly(2026, 12, 5), end: new DateOnly(2026, 12, 31));
        rent.SkipNext();
        Assert.False(rent.IsActive);
        Assert.Throws<DomainException>(() => rent.SkipNext());

        var paused = Rent(Day);
        paused.Pause();
        Assert.Throws<DomainException>(() => paused.SkipNext());
    }

    [Fact]
    public void Los_movimientos_generados_quedan_enlazados_con_su_recurrente()
    {
        var rent = Rent(new DateOnly(2026, 11, 5));
        var created = rent.GenerateDue(new DateOnly(2026, 12, 31), _bank, _landlord);

        Assert.Equal(2, created.Count);
        Assert.All(created, t => Assert.Equal(rent.Id.Value, t.RecurringId));
    }

    [Fact]
    public void No_se_puede_reanudar_si_ya_paso_la_fecha_final()
    {
        var rent = Rent(new DateOnly(2026, 1, 5), end: new DateOnly(2026, 6, 5));
        rent.Pause();
        Assert.Throws<DomainException>(() => rent.Resume(new DateOnly(2026, 12, 12)));
    }

    [Fact]
    public void Las_mismas_reglas_que_un_movimiento_normal()
    {
        Assert.Throws<DomainException>(() =>
            RecurringTransaction.Create("x", Eur(0m), _bank, _landlord, null, Frequency.Monthly, Day, null));
        Assert.Throws<DomainException>(() =>
            RecurringTransaction.Create("x", Eur(5m), _bank, _bank, null, Frequency.Monthly, Day, null));
        Assert.Throws<DomainException>(() =>
            RecurringTransaction.Create("x", Eur(5m), _bank, _landlord, null, Frequency.Monthly, Day, Day.AddDays(-1)));
    }

    [Fact]
    public void Corregir_no_cambia_el_tipo()
    {
        var rent = Rent(Day);
        var salary = External("Nómina", AccountKind.Revenue);
        Assert.Throws<DomainException>(() =>
            rent.Amend("x", Eur(10m), salary, _bank, null, Frequency.Monthly, Day, null));
    }
}

public class BudgetTests
{
    [Fact]
    public void El_limite_debe_ser_positivo()
    {
        Assert.Throws<DomainException>(() => Budget.Create(CategoryId.New(), Eur(0m)));
        var budget = Budget.Create(CategoryId.New(), Eur(100m));
        Assert.Throws<DomainException>(() => budget.ChangeLimit(Eur(-1m)));
        budget.ChangeLimit(Eur(250m));
        Assert.Equal(250m, budget.Limit.Amount);
    }

    [Fact]
    public void Un_mes_puede_tener_su_propio_limite_sin_cambiar_el_habitual()
    {
        var budget = Budget.Create(CategoryId.New(), Eur(100m), new DateOnly(2026, 3, 17));
        Assert.Equal(new DateOnly(2026, 3, 1), budget.StartMonth);

        budget.SetMonthLimit(new DateOnly(2026, 12, 20), 180m);   // cualquier día del mes vale
        Assert.Equal(180m, budget.LimitFor(new DateOnly(2026, 12, 1)));
        Assert.Equal(100m, budget.LimitFor(new DateOnly(2026, 11, 1)));
        Assert.Equal(100m, budget.Limit.Amount);
        Assert.True(budget.HasMonthLimit(new DateOnly(2026, 12, 31)));

        budget.SetMonthLimit(new DateOnly(2026, 12, 1), 200m);     // sustituye, no duplica
        Assert.Single(budget.MonthLimits);
        Assert.Equal(200m, budget.LimitFor(new DateOnly(2026, 12, 9)));

        Assert.True(budget.ClearMonthLimit(new DateOnly(2026, 12, 1)));
        Assert.False(budget.ClearMonthLimit(new DateOnly(2026, 12, 1)));
        Assert.Equal(100m, budget.LimitFor(new DateOnly(2026, 12, 1)));
        Assert.Throws<DomainException>(() => budget.SetMonthLimit(new DateOnly(2026, 12, 1), 0m));
    }

    [Fact]
    public void El_arrastre_se_activa_y_desactiva()
    {
        var budget = Budget.Create(CategoryId.New(), Eur(100m), rollover: true);
        Assert.True(budget.Rollover);
        budget.SetRollover(false);
        Assert.False(budget.Rollover);
    }
}
