using Contabot.Domain;
using Contabot.Domain.Goals;
using Contabot.Domain.SharedKernel;
using static Contabot.Tests.Domain.TestData;

namespace Contabot.Tests.Domain;

public class GoalTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);

    [Fact]
    public void Una_meta_manual_acumula_aportes_y_retiradas()
    {
        var goal = Goal.Create("  Vacaciones ", Eur(1000m), null, null);
        goal.Contribute(Eur(300m));
        goal.Contribute(Eur(-100m));

        Assert.Equal("Vacaciones", goal.Name);
        Assert.Equal(Eur(200m), goal.Saved);
        Assert.Throws<DomainException>(() => goal.Contribute(Eur(-250m)));  // no baja de cero
        Assert.Throws<DomainException>(() => goal.Contribute(Eur(0m)));
    }

    [Fact]
    public void Una_meta_con_cuenta_no_admite_aportes_manuales()
    {
        var goal = Goal.Create("Coche", Eur(5000m), null, new Contabot.Domain.Accounts.AccountId(Guid.NewGuid()));
        Assert.Throws<DomainException>(() => goal.Contribute(Eur(10m)));
    }

    [Fact]
    public void Valida_nombre_y_monto()
    {
        Assert.Throws<DomainException>(() => Goal.Create(" ", Eur(100m), null, null));
        Assert.Throws<DomainException>(() => Goal.Create("Meta", Eur(0m), null, null));
        Assert.Throws<DomainException>(() => Goal.Create(new string('x', Goal.MaxNameLength + 1), Eur(100m), null, null));
    }

    [Theory]
    [InlineData(2026, 12, 18, 1)]   // hoy mismo: queda el mes en curso
    [InlineData(2026, 12, 25, 1)]
    [InlineData(2027, 1, 10, 1)]    // 23 días: aún cabe en un mes natural y medio → 1 mes de cuota
    [InlineData(2027, 1, 18, 1)]
    [InlineData(2027, 1, 19, 2)]
    [InlineData(2027, 12, 18, 12)]
    [InlineData(2027, 12, 19, 13)]
    public void Meses_que_quedan(int y, int m, int d, int expected) =>
        Assert.Equal(expected, GoalMath.MonthsLeft(Today, new DateOnly(y, m, d)));

    [Fact]
    public void Meses_si_la_fecha_ya_paso_es_cero() => Assert.Equal(0, GoalMath.MonthsLeft(Today, Today.AddDays(-1)));

    [Fact]
    public void Cuota_mensual_necesaria()
    {
        Assert.Equal(250m, GoalMath.MonthlyNeeded(3000m, new DateOnly(2027, 12, 18), Today));   // 12 meses
        Assert.Equal(1000m, GoalMath.MonthlyNeeded(1000m, new DateOnly(2026, 12, 25), Today));  // queda un solo mes
        Assert.Null(GoalMath.MonthlyNeeded(0m, new DateOnly(2027, 12, 18), Today));             // ya cumplida
        Assert.Null(GoalMath.MonthlyNeeded(500m, null, Today));                                  // sin fecha
        Assert.Null(GoalMath.MonthlyNeeded(500m, Today.AddDays(-3), Today));                     // vencida
    }
}
