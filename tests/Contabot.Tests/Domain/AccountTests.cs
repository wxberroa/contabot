using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using static Contabot.Tests.Domain.TestData;

namespace Contabot.Tests.Domain;

public class AccountTests
{
    [Fact]
    public void Saldo_inicial_negativo_se_rechaza()
    {
        Assert.Throws<DomainException>(() => Own("Visa", AccountKind.CreditCard, -10m));
    }

    [Fact]
    public void Las_cuentas_externas_no_admiten_saldo_inicial()
    {
        Assert.Throws<DomainException>(() => Account.Open("Tienda", AccountKind.Expense, Currency.Eur, Eur(5m)));
    }

    [Theory]
    [InlineData(AccountKind.Checking, AccountGroup.Asset)]
    [InlineData(AccountKind.Savings, AccountGroup.Asset)]
    [InlineData(AccountKind.CreditCard, AccountGroup.Liability)]
    [InlineData(AccountKind.Loan, AccountGroup.Liability)]
    [InlineData(AccountKind.Mortgage, AccountGroup.Liability)]
    [InlineData(AccountKind.Expense, AccountGroup.External)]
    [InlineData(AccountKind.Revenue, AccountGroup.External)]
    public void Cada_tipo_pertenece_a_su_grupo(AccountKind kind, AccountGroup group)
    {
        Assert.Equal(group, kind.GroupOf());
    }

    [Fact]
    public void Configurar_tarjeta_en_una_cuenta_que_no_lo_es_falla()
    {
        var account = Own("A", AccountKind.Checking);
        Assert.Throws<DomainException>(() =>
            account.ConfigureCreditCard(CreditCardTerms.Of(Eur(100m), 1, 1)));
    }

    [Fact]
    public void Condiciones_con_valores_invalidos_se_rechazan()
    {
        Assert.Throws<DomainException>(() => CreditCardTerms.Of(Eur(100m), 0, 5));
        Assert.Throws<DomainException>(() => CreditCardTerms.Of(Eur(100m), 5, 61));
        Assert.Throws<DomainException>(() => LoanTerms.Of(Eur(100m), 0));
    }

    [Fact]
    public void Abrir_una_cuenta_emite_un_evento()
    {
        var account = Own("Ahorro", AccountKind.Savings);
        Assert.IsType<AccountOpened>(Assert.Single(account.DomainEvents));
    }

    [Fact]
    public void Las_cuentas_sin_nombre_se_rechazan()
    {
        Assert.Throws<DomainException>(() => Own("  ", AccountKind.Cash));
    }
}

public class MoneyTests
{
    [Fact]
    public void No_admite_mas_de_dos_decimales()
    {
        Assert.Throws<DomainException>(() => Eur(1.234m));
    }

    [Fact]
    public void No_mezcla_divisas()
    {
        var usd = Money.Of(1m, Currency.Of("USD"));
        Assert.Throws<DomainException>(() => Eur(1m) + usd);
    }

    [Fact]
    public void Es_comparable_por_valor()
    {
        Assert.Equal(Eur(5m), Eur(2m) + Eur(3m));
    }

    [Theory]
    [InlineData("")]
    [InlineData("EU")]
    [InlineData("E1R")]
    public void Divisa_invalida_se_rechaza(string code)
    {
        Assert.Throws<DomainException>(() => Currency.Of(code));
    }

    [Fact]
    public void La_fecha_de_apertura_no_puede_quedar_despues_del_primer_movimiento()
    {
        var account = Account.Open("Corriente", AccountKind.Checking, Currency.Eur, Eur(10m), openingDate: new DateOnly(2026, 12, 1));
        var firstMovement = new DateOnly(2026, 12, 5);

        account.ChangeOpeningDate(new DateOnly(2026, 11, 20), firstMovement);   // antes: bien
        account.ChangeOpeningDate(firstMovement, firstMovement);                // el mismo día: bien
        Assert.Throws<DomainException>(() => account.ChangeOpeningDate(firstMovement.AddDays(1), firstMovement));
        Assert.Equal(firstMovement, account.OpeningDate);

        account.ChangeOpeningDate(null, firstMovement);                          // quitarla siempre se puede
        Assert.Null(account.OpeningDate);
        Assert.Throws<DomainException>(() => External("Tienda", AccountKind.Expense).ChangeOpeningDate(Day));
    }

    [Theory]
    [InlineData(AccountKind.Checking, "ES91 2100 0418 4502 0005 1332", "ES91 2100 0418 4502 0005 1332")]
    [InlineData(AccountKind.Checking, "  000123   456  ", "000123 456")]
    [InlineData(AccountKind.Loan, "PR-2026-77", "PR-2026-77")]
    [InlineData(AccountKind.CreditCard, "4321", "4321")]
    [InlineData(AccountKind.Savings, "   ", null)]
    public void El_numero_de_cuenta_se_normaliza(AccountKind kind, string input, string? expected)
    {
        var account = Account.Open("X", kind, Currency.Eur);
        account.ChangeAccountNumber(input);
        Assert.Equal(expected, account.AccountNumber);
    }

    [Theory]
    [InlineData(AccountKind.CreditCard, "4111111111111111")]   // número completo de tarjeta: no se guarda
    [InlineData(AccountKind.CreditCard, "43")]
    [InlineData(AccountKind.CreditCard, "43AB")]
    [InlineData(AccountKind.Checking, "ES91 <script>")]
    [InlineData(AccountKind.Checking, "12345678901234567890123456789012345")] // más de 34
    public void Numeros_no_validos_se_rechazan(AccountKind kind, string input)
    {
        var account = Account.Open("X", kind, Currency.Eur);
        Assert.Throws<DomainException>(() => account.ChangeAccountNumber(input));
    }

    [Fact]
    public void Los_comercios_no_tienen_numero_de_cuenta()
    {
        Assert.Throws<DomainException>(() => External("Tienda", AccountKind.Expense).ChangeAccountNumber("1234"));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-3)]
    [InlineData(61)]
    public void Los_dias_para_pagar_tienen_limites(int days)
    {
        Assert.Throws<DomainException>(() => CreditCardTerms.Of(Eur(1000m), 15, days));
    }

    [Theory]
    // corte día 15, 20 días para pagar → límite el día 4 del mes siguiente
    [InlineData(15, 20, "2026-12-10", "2027-01-04")]   // el corte del 15/11 venció el 05/12 → el siguiente (15/12 + 20)
    [InlineData(15, 20, "2026-12-03", "2026-12-05")]   // corte 15/11 + 20 = 05/12, aún vigente
    [InlineData(15, 20, "2026-12-05", "2026-12-05")]   // el mismo día límite cuenta
    [InlineData(15, 20, "2026-12-16", "2027-01-04")]   // corte 15/12 + 20 = 04/01
    [InlineData(31, 20, "2026-03-05", "2026-03-20")]   // febrero corta el 28 (+20 = 20/03)
    [InlineData(31, 10, "2026-02-28", "2026-03-10")]   // hoy es el corte de febrero (28) → +10
    [InlineData(5, 25, "2026-12-31", "2027-01-30")]    // corte 05/12 + 25 = 30/12 vencido → siguiente (05/01 + 25)
    public void La_fecha_limite_se_calcula_desde_el_corte(int cut, int grace, string today, string expected)
    {
        Assert.Equal(DateOnly.Parse(expected), CardCycle.NextDueDate(cut, grace, DateOnly.Parse(today)));
    }

    [Fact]
    public void Los_cortes_en_meses_cortos_caen_en_el_ultimo_dia()
    {
        Assert.Equal(new DateOnly(2026, 2, 28), CardCycle.StatementDate(2026, 2, 31));
        Assert.Equal(new DateOnly(2028, 2, 29), CardCycle.StatementDate(2028, 2, 31)); // bisiesto
        Assert.Equal(new DateOnly(2026, 12, 15), CardCycle.LastStatement(15, new DateOnly(2026, 12, 15)));
        Assert.Equal(new DateOnly(2026, 11, 15), CardCycle.LastStatement(15, new DateOnly(2026, 12, 14)));
        Assert.Equal(new DateOnly(2027, 1, 15), CardCycle.NextStatement(15, new DateOnly(2026, 12, 20)));
    }
}
