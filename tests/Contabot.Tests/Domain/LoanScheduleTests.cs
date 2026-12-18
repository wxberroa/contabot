using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using static Contabot.Tests.Domain.TestData;

namespace Contabot.Tests.Domain;

public class LoanScheduleTests
{
    [Fact]
    public void Cuota_francesa_conocida() =>
        Assert.Equal(888.49m, LoanSchedule.Payment(10_000m, 12m, 12)); // referencia de cualquier calculadora de préstamos

    [Fact]
    public void Cuota_sin_interes_es_capital_entre_plazo() =>
        Assert.Equal(250m, LoanSchedule.Payment(3000m, null, 12));

    [Fact]
    public void La_tabla_salda_el_prestamo_y_cuadra()
    {
        var payment = LoanSchedule.Payment(10_000m, 12m, 12);
        var p = LoanSchedule.Project(10_000m, 12m, payment, new DateOnly(2026, 2, 15));

        Assert.True(p.PaysOff);
        Assert.Equal(12, p.Months);
        Assert.Equal(0m, p.Rows[^1].Balance);
        Assert.Equal(new DateOnly(2027, 1, 15), p.PayoffDate);
        Assert.Equal(10_000m, p.Rows.Sum(r => r.Principal)); // el capital pagado es exactamente el prestado
        Assert.Equal(p.TotalPaid, 10_000m + p.TotalInterest);
        Assert.Equal(100m, p.Rows[0].Interest); // 10.000 × 1 %
    }

    [Fact]
    public void Un_pago_extra_acorta_el_plazo_y_ahorra_intereses()
    {
        var payment = LoanSchedule.Payment(10_000m, 12m, 12);
        var normal = LoanSchedule.Project(10_000m, 12m, payment, new DateOnly(2026, 2, 15));
        var extra = LoanSchedule.Project(10_000m, 12m, payment, new DateOnly(2026, 2, 15), extra: 200m);

        Assert.True(extra.Months < normal.Months);
        Assert.True(extra.TotalInterest < normal.TotalInterest);
        Assert.Equal(0m, extra.Rows[^1].Balance);
    }

    [Fact]
    public void Si_la_cuota_no_cubre_los_intereses_nunca_se_salda()
    {
        var p = LoanSchedule.Project(10_000m, 12m, 50m, new DateOnly(2026, 2, 15)); // interés del primer mes: 100
        Assert.False(p.PaysOff);
        Assert.Null(p.PayoffDate);
        Assert.Empty(p.Rows);
    }

    [Fact]
    public void Sin_deuda_no_hay_tabla()
    {
        var p = LoanSchedule.Project(0m, 12m, 100m, new DateOnly(2026, 2, 15));
        Assert.True(p.PaysOff);
        Assert.Empty(p.Rows);
    }

    [Theory]
    [InlineData(2026, 1, 31, 1, 2026, 2, 28)]  // el día 31 se ajusta a fin de mes
    [InlineData(2026, 1, 31, 2, 2026, 3, 31)]
    [InlineData(2024, 1, 31, 1, 2024, 2, 29)]  // bisiesto
    [InlineData(2026, 12, 10, 1, 2027, 1, 10)]
    public void Fecha_de_cuota_ajusta_a_fin_de_mes(int y, int m, int d, int n, int ey, int em, int ed) =>
        Assert.Equal(new DateOnly(ey, em, ed), LoanSchedule.InstallmentDate(new DateOnly(y, m, d), null, n));

    [Fact]
    public void Dia_de_pago_propio_manda_sobre_el_de_inicio() =>
        Assert.Equal(new DateOnly(2026, 3, 5), LoanSchedule.InstallmentDate(new DateOnly(2026, 2, 20), 5, 1));

    [Theory]
    [InlineData(2026, 12, 18, 5, 2027, 1, 5)]
    [InlineData(2026, 12, 18, 18, 2026, 12, 18)] // hoy cuenta
    [InlineData(2026, 12, 18, 31, 2026, 12, 31)]
    [InlineData(2027, 1, 31, 30, 2027, 2, 28)]
    public void Proxima_fecha_de_pago(int y, int m, int d, int day, int ey, int em, int ed) =>
        Assert.Equal(new DateOnly(ey, em, ed), LoanSchedule.NextPaymentDate(new DateOnly(y, m, d), day));

    [Fact]
    public void Saldo_previsto_sigue_la_tabla_original()
    {
        var original = LoanSchedule.Project(10_000m, 12m, LoanSchedule.Payment(10_000m, 12m, 12), new DateOnly(2026, 2, 15));
        Assert.Equal(10_000m, LoanSchedule.ScheduledBalance(original, 10_000m, new DateOnly(2026, 2, 14)));
        Assert.Equal(original.Rows[2].Balance, LoanSchedule.ScheduledBalance(original, 10_000m, new DateOnly(2026, 4, 20)));
    }

    [Fact]
    public void Condiciones_con_datos_nuevos_validan_y_calculan_el_fin()
    {
        var terms = LoanTerms.Of(Eur(200m), 30, 6.5m, 5000m, new DateOnly(2026, 1, 10), 12);
        Assert.Equal(new DateOnly(2028, 7, 12), terms.EndDate);
        Assert.Throws<DomainException>(() => LoanTerms.Of(Eur(200m), 30, null, 0m));
        Assert.Throws<DomainException>(() => LoanTerms.Of(Eur(200m), 30, null, null, null, 32));
        Assert.Throws<DomainException>(() => LoanTerms.Of(Eur(200m), 0));
        Assert.Null(LoanTerms.Of(Eur(200m), 30).EndDate); // sin fecha de inicio no hay fin
    }
}
