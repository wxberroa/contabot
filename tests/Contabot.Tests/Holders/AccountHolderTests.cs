using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;

namespace Contabot.Tests.Holders;

public sealed class AccountHolderTests
{
    private static Account Own() => Account.Open("Corriente", AccountKind.Checking, Currency.Eur);

    [Fact]
    public void Una_cuenta_propia_acepta_titular_y_lo_pierde_con_nulo_o_espacios()
    {
        var account = Own();
        Assert.Null(account.HolderId);

        account.AssignHolder("  user-1 ");
        Assert.Equal("user-1", account.HolderId);

        account.AssignHolder("   ");
        Assert.Null(account.HolderId);

        account.AssignHolder("user-2");
        account.AssignHolder(null);
        Assert.Null(account.HolderId);
    }

    [Fact]
    public void Un_comercio_no_tiene_titular_ni_un_id_enorme_vale()
    {
        var shop = Account.Open("Colmado", AccountKind.Expense, Currency.Eur);
        Assert.Throws<DomainException>(() => shop.AssignHolder("user-1"));
        shop.AssignHolder(null);

        Assert.Throws<DomainException>(() => Own().AssignHolder(new string('x', Account.MaxHolderIdLength + 1)));
    }
}
