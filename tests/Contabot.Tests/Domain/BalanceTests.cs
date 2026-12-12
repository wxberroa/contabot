using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using static Contabot.Tests.Domain.TestData;

namespace Contabot.Tests.Domain;

public class BalanceTests
{
    private readonly Account _checking = Own("Corriente", AccountKind.Checking, 1000m);
    private readonly Account _card = Own("Visa", AccountKind.CreditCard, 200m);
    private readonly Account _shop = External("Mercadona", AccountKind.Expense);
    private readonly Account _salary = External("Nómina", AccountKind.Revenue);

    private static Money Balance(Account a, decimal inflow = 0, decimal outflow = 0) =>
        BalanceCalculator.SignedBalance(a, Eur(inflow), Eur(outflow));

    [Fact]
    public void Deuda_inicial_se_muestra_en_negativo()
    {
        Assert.Equal(Eur(-200m), Balance(_card));
        Assert.Equal(Eur(200m), BalanceCalculator.AmountOwed(_card, Eur(0), Eur(0)));
    }

    [Fact]
    public void Compra_con_tarjeta_aumenta_la_deuda()
    {
        var buy = Transaction.Record(Day, "Compra", Eur(50m), _card, _shop);
        Assert.Equal(TransactionType.Expense, buy.Type);
        Assert.Equal(Eur(-250m), Balance(_card, outflow: 50m));
    }

    [Fact]
    public void Pagar_la_tarjeta_es_transferencia_y_baja_la_deuda_sin_ser_gasto()
    {
        var pay = Transaction.Record(Day, "Pago tarjeta", Eur(150m), _checking, _card);
        Assert.Equal(TransactionType.Transfer, pay.Type);
        Assert.Equal(Eur(850m), Balance(_checking, outflow: 150m));
        Assert.Equal(Eur(-50m), Balance(_card, inflow: 150m));
    }

    [Fact]
    public void Ingreso_suma_a_la_cuenta()
    {
        var salary = Transaction.Record(Day, "Nómina", Eur(2000m), _salary, _checking);
        Assert.Equal(TransactionType.Income, salary.Type);
        Assert.Equal(Eur(3000m), Balance(_checking, inflow: 2000m));
    }

    [Fact]
    public void Cuota_de_prestamo_en_dos_partes_capital_e_intereses()
    {
        var loan = Own("Préstamo coche", AccountKind.Loan, 5000m);
        var bank = External("Banco (intereses)", AccountKind.Expense);
        var group = Guid.NewGuid();

        var principal = Transaction.Record(Day, "Capital", Eur(180m), _checking, loan, groupId: group);
        var interest = Transaction.Record(Day, "Intereses", Eur(20m), _checking, bank, groupId: group);

        Assert.Equal(TransactionType.Transfer, principal.Type);
        Assert.Equal(TransactionType.Expense, interest.Type);
        Assert.Equal(Eur(-4820m), Balance(loan, inflow: 180m));
        Assert.Equal(Eur(800m), Balance(_checking, outflow: 200m));
    }

    [Fact]
    public void Credito_disponible_descuenta_la_deuda_del_limite()
    {
        _card.ConfigureCreditCard(CreditCardTerms.Of(Eur(1000m), statementDay: 25, graceDays: 20));
        Assert.Equal(Eur(700m), BalanceCalculator.AvailableCredit(_card, Eur(0), Eur(100m)));
    }

    [Fact]
    public void Una_tarjeta_a_favor_no_cuenta_como_deuda()
    {
        Assert.Equal(Eur(100m), Balance(_card, inflow: 300m));
        Assert.Equal(Eur(0m), BalanceCalculator.AmountOwed(_card, Eur(300m), Eur(0)));
    }

    [Fact]
    public void Las_cuentas_externas_no_tienen_saldo()
    {
        Assert.Throws<DomainException>(() => Balance(_shop));
    }
}
