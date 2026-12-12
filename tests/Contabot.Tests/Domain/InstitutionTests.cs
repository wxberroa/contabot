using Contabot.Domain.Accounts;
using Contabot.Domain.Institutions;
using Contabot.Domain.SharedKernel;
using static Contabot.Tests.Domain.TestData;

namespace Contabot.Tests.Domain;

public class InstitutionTests
{
    [Fact]
    public void El_nombre_se_recorta_y_es_obligatorio()
    {
        Assert.Equal("Banco Popular", FinancialInstitution.Create("  Banco Popular ").Name);
        Assert.Throws<DomainException>(() => FinancialInstitution.Create("   "));
        Assert.Throws<DomainException>(() => FinancialInstitution.Create(new string('x', FinancialInstitution.MaxNameLength + 1)));
    }

    [Fact]
    public void Una_cuenta_propia_puede_tener_entidad_y_quitarla()
    {
        var bank = FinancialInstitution.Create("BHD");
        var card = Own("Visa", AccountKind.CreditCard);

        card.AssignInstitution(bank.Id);
        Assert.Equal(bank.Id, card.InstitutionId);

        card.AssignInstitution(null);
        Assert.Null(card.InstitutionId);
    }

    [Fact]
    public void Se_puede_abrir_la_cuenta_ya_con_entidad()
    {
        var bank = FinancialInstitution.Create("BHD");
        var account = Account.Open("Nómina", AccountKind.Checking, Currency.Eur, null, bank.Id);
        Assert.Equal(bank.Id, account.InstitutionId);
    }

    [Fact]
    public void Comercios_y_fuentes_de_ingreso_no_tienen_entidad()
    {
        var bank = FinancialInstitution.Create("BHD");
        Assert.Throws<DomainException>(() => External("Tienda", AccountKind.Expense).AssignInstitution(bank.Id));
        Assert.Throws<DomainException>(() => External("Empresa", AccountKind.Revenue).AssignInstitution(bank.Id));
    }
}
