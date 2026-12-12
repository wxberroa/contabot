using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using static Contabot.Tests.Domain.TestData;

namespace Contabot.Tests.Domain;

public class TransactionTests
{
    private readonly Account _a = Own("A", AccountKind.Checking);
    private readonly Account _b = Own("B", AccountKind.Savings);
    private readonly Account _shop = External("Tienda", AccountKind.Expense);
    private readonly Account _salary = External("Nómina", AccountKind.Revenue);

    [Theory]
    [InlineData(0)]
    [InlineData(-5)]
    public void Importe_cero_o_negativo_se_rechaza(decimal amount)
    {
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Eur(amount), _a, _b));
    }

    [Fact]
    public void Origen_y_destino_deben_ser_distintos()
    {
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Eur(1m), _a, _a));
    }

    [Fact]
    public void Entre_dos_cuentas_externas_no_se_permite()
    {
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Eur(1m), _salary, _shop));
    }

    [Fact]
    public void Gasto_no_puede_ser_origen_ni_ingreso_destino()
    {
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Eur(1m), _shop, _a));
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Eur(1m), _a, _salary));
    }

    [Fact]
    public void El_importe_debe_estar_en_la_divisa_de_las_cuentas()
    {
        var usd = Money.Of(10m, Currency.Of("USD"));
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", usd, _a, _b));
    }

    [Fact]
    public void Registrar_un_movimiento_emite_un_evento_de_dominio()
    {
        var tx = Transaction.Record(Day, "Compra", Eur(12.50m), _a, _shop);

        var evt = Assert.IsType<TransactionRecorded>(Assert.Single(tx.DomainEvents));
        Assert.Equal(tx.Id, evt.TransactionId);
        Assert.Equal(TransactionType.Expense, evt.Type);

        tx.ClearDomainEvents();
        Assert.Empty(tx.DomainEvents);
    }
}
