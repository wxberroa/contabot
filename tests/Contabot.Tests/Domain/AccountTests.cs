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
        Assert.Throws<DomainException>(() => CreditCardTerms.Of(Eur(100m), 5, 32));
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
}
