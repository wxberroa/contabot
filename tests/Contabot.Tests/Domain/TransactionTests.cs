using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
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

    [Fact]
    public void No_se_admiten_movimientos_anteriores_a_la_apertura_de_una_cuenta_propia()
    {
        var opened = new DateOnly(2026, 12, 10);
        var account = Account.Open("Corriente", AccountKind.Checking, Currency.Eur, Eur(100m), openingDate: opened);

        var ex = Assert.Throws<DomainException>(() => Transaction.Record(opened.AddDays(-1), "x", Eur(5m), account, _shop));
        Assert.Contains("10/12/2026", ex.Message);
        Assert.Throws<DomainException>(() => Transaction.Record(opened.AddDays(-1), "x", Eur(5m), _salary, account));
        Assert.Throws<DomainException>(() => Transaction.Record(opened.AddDays(-1), "x", Eur(5m), _a, account)); // transferencia: cuenta nueva como destino

        // El mismo día de apertura y posteriores sí; los comercios y fuentes (sin fecha) no restringen nada.
        Assert.NotNull(Transaction.Record(opened, "x", Eur(5m), account, _shop));
        Assert.NotNull(Transaction.Record(opened.AddDays(3), "x", Eur(5m), account, _shop));
    }

    [Fact]
    public void Sin_fecha_de_apertura_no_hay_restriccion()
    {
        Assert.Null(_a.OpeningDate);
        Assert.NotNull(Transaction.Record(new DateOnly(2000, 1, 1), "x", Eur(5m), _a, _shop));
    }

    [Fact]
    public void Corregir_un_movimiento_respeta_las_mismas_reglas_que_crearlo()
    {
        var expense = Transaction.Record(Day, "Compra", Eur(20m), _a, _shop);
        var otherShop = External("Otra tienda", AccountKind.Expense);
        var groceries = CategoryId.New();

        expense.Amend(Day.AddDays(2), Eur(35.5m), "Ferretería", groceries, _b, otherShop);

        Assert.Equal(Day.AddDays(2), expense.Date);
        Assert.Equal(35.5m, expense.Amount.Amount);
        Assert.Equal("Ferretería", expense.Description);
        Assert.Equal(groceries, expense.CategoryId);
        Assert.Equal(_b.Id, expense.SourceAccountId);
        Assert.Equal(otherShop.Id, expense.DestinationAccountId);
        Assert.Equal(TransactionType.Expense, expense.Type);

        Assert.Throws<DomainException>(() => expense.Amend(Day, Eur(0m), null, null, _a, _shop));          // importe
        Assert.Throws<DomainException>(() => expense.Amend(Day, Eur(5m), null, null, _a, _a));              // mismas cuentas
        Assert.Throws<DomainException>(() => expense.Amend(Day, Eur(5m), null, null, _a, _b));              // cambiaría el tipo
        Assert.Throws<DomainException>(() => expense.Amend(Day, Money.Of(5m, Currency.Of("USD")), null, null, _a, _shop)); // moneda
    }

    [Fact]
    public void Corregir_la_fecha_no_puede_dejar_el_movimiento_antes_de_la_apertura()
    {
        var account = Account.Open("Corriente", AccountKind.Checking, Currency.Eur, Eur(100m), openingDate: new DateOnly(2026, 12, 10));
        var expense = Transaction.Record(new DateOnly(2026, 12, 12), "x", Eur(5m), account, _shop);

        Assert.Throws<DomainException>(() => expense.Amend(new DateOnly(2026, 12, 9), Eur(5m), "x", null, account, _shop));
        Assert.Equal(new DateOnly(2026, 12, 12), expense.Date);
    }

    // ---- Transferencias entre monedas (p. ej. pagar una tarjeta en USD desde una cuenta en pesos) ----

    private static readonly Currency Dop = Currency.Of("DOP");
    private static readonly Currency Usd = Currency.Of("USD");
    private readonly Account _pesos = Account.Open("Pesos", AccountKind.Checking, Dop, Money.Of(10_000m, Dop));
    private readonly Account _tarjetaUsd = Account.Open("Visa USD", AccountKind.CreditCard, Usd, Money.Of(250m, Usd));

    [Fact]
    public void Pagar_una_tarjeta_en_dolares_desde_pesos_guarda_lo_que_sale_y_lo_que_entra()
    {
        var tx = Transaction.Record(Day, "Pago", Money.Of(6920m, Dop), _pesos, _tarjetaUsd, destinationAmount: 100m);

        Assert.Equal(TransactionType.Transfer, tx.Type);
        Assert.Equal(6920m, tx.Amount.Amount);
        Assert.Equal(Dop, tx.Amount.Currency);
        Assert.Equal(100m, tx.DestinationAmount);
    }

    [Fact]
    public void Entre_monedas_distintas_hace_falta_el_importe_de_destino()
    {
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Money.Of(6920m, Dop), _pesos, _tarjetaUsd));
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Money.Of(6920m, Dop), _pesos, _tarjetaUsd, destinationAmount: 0m));
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Money.Of(6920m, Dop), _pesos, _tarjetaUsd, destinationAmount: 1.234m));
    }

    [Fact]
    public void El_importe_que_sale_debe_estar_en_la_moneda_del_origen()
    {
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Money.Of(100m, Usd), _pesos, _tarjetaUsd, destinationAmount: 6920m));
    }

    [Fact]
    public void Con_la_misma_moneda_no_se_admite_importe_de_destino()
    {
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Eur(10m), _a, _b, destinationAmount: 10m));
    }

    [Fact]
    public void Un_gasto_o_ingreso_no_lleva_importe_de_destino()
    {
        Assert.Throws<DomainException>(() => Transaction.Record(Day, "x", Eur(10m), _a, _shop, destinationAmount: 10m));
    }

    [Fact]
    public void Corregir_la_tasa_actualiza_lo_que_entra()
    {
        var tx = Transaction.Record(Day, "Pago", Money.Of(6920m, Dop), _pesos, _tarjetaUsd, destinationAmount: 100m);
        tx.Amend(Day, Money.Of(7000m, Dop), "Pago", null, _pesos, _tarjetaUsd, 100m);
        Assert.Equal(7000m, tx.Amount.Amount);
        Assert.Equal(100m, tx.DestinationAmount);
    }

    [Fact]
    public void Un_texto_mas_largo_que_la_columna_se_rechaza_en_el_dominio()
    {
        var bank = TestData.Own("Banco", AccountKind.Checking, 100);
        var shop = TestData.External("Tienda", AccountKind.Expense);
        var tooLong = new string('x', Transaction.MaxDescriptionLength + 1);

        Assert.Throws<DomainException>(() => Transaction.Record(TestData.Day, tooLong, TestData.Eur(5), bank, shop));

        var tx = Transaction.Record(TestData.Day, new string('x', Transaction.MaxDescriptionLength), TestData.Eur(5), bank, shop);
        Assert.Throws<DomainException>(() => tx.Redescribe(tooLong));
        Assert.Throws<DomainException>(() => tx.Amend(TestData.Day, TestData.Eur(5), tooLong, null, bank, shop));
        Assert.Throws<DomainException>(() => Account.Open(new string('x', Account.MaxNameLength + 1), AccountKind.Checking, Currency.Eur));
    }
}
