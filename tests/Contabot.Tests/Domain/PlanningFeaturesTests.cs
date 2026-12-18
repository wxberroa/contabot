using Contabot.Application.Import;
using Contabot.Application.Planning;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;

namespace Contabot.Tests.Domain;

public class CategoryRuleTests
{
    private static readonly CategoryId Food = CategoryId.New();

    [Theory]
    [InlineData("Supermercado Nacional #12", "supermercado nacional")]
    [InlineData("SUPERMERCADO   NACIONAL", "nacional")]
    [InlineData("Cafetería Sol", "cafeteria")]
    public void Compara_sin_mayusculas_tildes_ni_espacios_repetidos(string text, string pattern) =>
        Assert.True(CategoryRule.Create(pattern, Food).Matches(text));

    [Fact]
    public void No_coincide_si_el_texto_no_lo_contiene() =>
        Assert.False(CategoryRule.Create("netflix", Food).Matches("Spotify"));

    [Theory]
    [InlineData("")]
    [InlineData("ab")]
    [InlineData("  a ")]
    public void Un_texto_demasiado_corto_se_rechaza(string pattern) =>
        Assert.Throws<Contabot.Domain.SharedKernel.DomainException>(() => CategoryRule.Create(pattern, Food));
}

public class CardStatementTests
{
    [Theory]
    [InlineData(1000, 0, 1000)]
    [InlineData(1000, 400, 600)]
    [InlineData(1000, 1000, 0)]
    [InlineData(1000, 1500, 0)]   // pagó de más: nada pendiente, nunca negativo
    [InlineData(0, 0, 0)]
    public void Lo_pendiente_es_la_deuda_del_corte_menos_lo_abonado(decimal debt, decimal paid, decimal expected) =>
        Assert.Equal(expected, CardStatement.ToPay(debt, paid));

    [Fact]
    public void Solo_vence_si_queda_algo_y_la_fecha_ya_paso()
    {
        var today = new DateOnly(2026, 12, 18);
        Assert.True(CardStatement.IsOverdue(50, new DateOnly(2026, 12, 17), today));
        Assert.False(CardStatement.IsOverdue(50, today, today));        // hoy aún es plazo
        Assert.False(CardStatement.IsOverdue(0, new DateOnly(2026, 12, 1), today));
    }
}

public class RecurringDetectorTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);
    private static readonly AccountId Bank = AccountId.New();
    private static readonly AccountId Shop = AccountId.New();
    private static readonly CategoryId Streaming = CategoryId.New();

    private static TransactionDto Expense(string description, string date, decimal amount, AccountId? own = null, CategoryId? category = null) =>
        new(TransactionId.New(), DateOnly.Parse(date), description, amount, "DOP", TransactionType.Expense,
            own ?? Bank, "Banco", Shop, description, category, category is null ? null : "Streaming", 0);

    private static RecurringDto Existing(string description, AccountId own) =>
        new(RecurringTransactionId.New(), description, 10, "DOP", TransactionType.Expense, own, "Banco", Shop, "x",
            null, null, Frequency.Monthly, Today.AddDays(5), null, true, null, Today);

    private static IEnumerable<TransactionDto> Monthly(string name, decimal amount, params string[] dates) =>
        dates.Select(d => Expense(name, d, amount, category: Streaming));

    [Fact]
    public void Reconoce_un_pago_mensual_estable_y_calcula_la_proxima_fecha()
    {
        var history = Monthly("Netflix", 15.99m, "2026-09-05", "2026-10-05", "2026-11-05", "2026-12-05");

        var s = Assert.Single(RecurringDetector.Detect(history, [], Today));

        Assert.Equal(Frequency.Monthly, s.Frequency);
        Assert.Equal(15.99m, s.Amount);
        Assert.Equal(4, s.Occurrences);
        Assert.Equal(new DateOnly(2027, 1, 5), s.NextDate);
        Assert.Equal(Streaming, s.CategoryId);
    }

    [Fact]
    public void Ignora_numeros_y_fechas_en_la_descripcion()
    {
        var history = new[]
        {
            Expense("Netflix 09/2026", "2026-09-05", 15.99m), Expense("Netflix 10/2026", "2026-10-05", 15.99m),
            Expense("NETFLIX 11/2026", "2026-11-05", 15.99m), Expense("Netflix 12/2026", "2026-12-05", 15.99m),
        };
        Assert.Single(RecurringDetector.Detect(history, [], Today));
    }

    [Fact]
    public void Tolera_que_el_importe_varie_un_poco_como_una_factura_de_luz()
    {
        var history = new[]
        {
            Expense("Edenorte", "2026-08-10", 2400m), Expense("Edenorte", "2026-09-10", 2900m),
            Expense("Edenorte", "2026-10-10", 2650m), Expense("Edenorte", "2026-11-10", 2500m),
        };
        Assert.Equal(2575m, Assert.Single(RecurringDetector.Detect(history, [], Today.AddDays(-10))).Amount);
    }

    [Fact]
    public void Con_solo_dos_repeticiones_no_sugiere_nada() =>
        Assert.Empty(RecurringDetector.Detect(Monthly("Gimnasio", 30, "2026-11-03", "2026-12-03"), [], Today));

    [Fact]
    public void Los_gastos_sueltos_irregulares_no_son_recurrentes()
    {
        var history = new[]
        {
            Expense("Colmado", "2026-12-01", 120), Expense("Colmado", "2026-12-03", 80), Expense("Colmado", "2026-12-09", 300),
            Expense("Colmado", "2026-12-10", 45), Expense("Colmado", "2026-12-17", 95),
        };
        Assert.Empty(RecurringDetector.Detect(history, [], Today));
    }

    [Fact]
    public void Un_importe_muy_distinto_rompe_el_patron() =>
        Assert.Empty(RecurringDetector.Detect(Monthly("Tienda", 100, "2026-09-05", "2026-10-05", "2026-11-05").Append(Expense("Tienda", "2026-12-05", 900)), [], Today));

    [Fact]
    public void Si_se_dejo_de_pagar_hace_meses_no_se_sugiere() =>
        Assert.Empty(RecurringDetector.Detect(Monthly("Revista", 9, "2026-03-05", "2026-04-05", "2026-05-05", "2026-06-05"), [], Today));

    [Fact]
    public void Si_ya_es_recurrente_en_esa_cuenta_no_se_vuelve_a_sugerir()
    {
        var history = Monthly("Netflix", 15.99m, "2026-09-05", "2026-10-05", "2026-11-05", "2026-12-05").ToList();
        Assert.Empty(RecurringDetector.Detect(history, [Existing("Netflix", Bank)], Today));
        // En otra cuenta sí es otro pago distinto.
        Assert.Single(RecurringDetector.Detect(history, [Existing("Netflix", AccountId.New())], Today));
    }

    [Fact]
    public void Reconoce_un_pago_semanal()
    {
        var history = new[] { "2026-11-20", "2026-11-27", "2026-12-04", "2026-12-11", "2026-12-18" }
            .Select(d => Expense("Clase de yoga", d, 25));
        Assert.Equal(Frequency.Weekly, Assert.Single(RecurringDetector.Detect(history, [], Today)).Frequency);
    }
}

public class FixedExpensesTests
{
    private static readonly DateOnly Today = new(2026, 12, 18);

    private static RecurringDto Item(decimal amount, Frequency f, string nextDue, TransactionType type = TransactionType.Expense,
        bool active = true, string? end = null, string anchor = "2026-01-05", string currency = "DOP") =>
        new(RecurringTransactionId.New(), "x", amount, currency, type, AccountId.New(), "A", AccountId.New(), "B", null, null,
            f, DateOnly.Parse(nextDue), end is null ? null : DateOnly.Parse(end), active, null, DateOnly.Parse(anchor));

    [Fact]
    public void Suma_solo_lo_que_aun_no_se_ha_registrado_este_mes()
    {
        var left = FixedExpenses.LeftThisMonth([
            Item(1000, Frequency.Monthly, "2026-12-25", anchor: "2026-01-25"),   // falta
            Item(500, Frequency.Monthly, "2027-01-05"),                          // ya registrado este mes
        ], Today);

        var only = Assert.Single(left);
        Assert.Equal(("DOP", 1000m, 1), (only.Currency, only.Amount, only.Count));
    }

    [Fact]
    public void Una_cuota_semanal_cuenta_cada_semana_que_queda()
    {
        // Lunes 21 y 28: dos más antes de fin de mes.
        var left = Assert.Single(FixedExpenses.LeftThisMonth([Item(100, Frequency.Weekly, "2026-12-21", anchor: "2026-01-05")], Today));
        Assert.Equal((200m, 2), (left.Amount, left.Count));
    }

    [Fact]
    public void No_cuenta_ingresos_pausados_ni_los_que_terminaron_antes()
    {
        var left = FixedExpenses.LeftThisMonth([
            Item(900, Frequency.Monthly, "2026-12-30", TransactionType.Income, anchor: "2026-01-30"),
            Item(100, Frequency.Monthly, "2026-12-28", active: false, anchor: "2026-01-28"),
            Item(100, Frequency.Monthly, "2026-12-28", end: "2026-12-20", anchor: "2026-01-28"),
        ], Today);
        Assert.Empty(left);
    }

    [Fact]
    public void Separa_por_moneda()
    {
        var left = FixedExpenses.LeftThisMonth([
            Item(10, Frequency.Monthly, "2026-12-20", currency: "USD", anchor: "2026-01-20"),
            Item(300, Frequency.Monthly, "2026-12-22", anchor: "2026-01-22"),
        ], Today);
        Assert.Equal(["DOP", "USD"], left.Select(l => l.Currency));
    }
}

public class OfxParserTests
{
    private const string Sgml = """
        OFXHEADER:100
        DATA:OFXSGML
        VERSION:102

        <OFX><BANKMSGSRSV1><STMTTRNRS><STMTRS>
        <CURDEF>DOP
        <BANKTRANLIST>
        <STMTTRN>
        <TRNTYPE>DEBIT
        <DTPOSTED>20261105120000[-4:AST]
        <TRNAMT>-1250.50
        <FITID>1
        <NAME>SUPERMERCADO NACIONAL
        <MEMO>COMPRA POS
        </STMTTRN>
        <STMTTRN>
        <TRNTYPE>CREDIT
        <DTPOSTED>20261110
        <TRNAMT>45000.00
        <FITID>2
        <NAME>NOMINA &amp; BONO
        </STMTTRN>
        </BANKTRANLIST>
        </STMTRS></STMTTRNRS></BANKMSGSRSV1></OFX>
        """;

    [Fact]
    public void Lee_el_formato_SGML_con_gasto_ingreso_moneda_y_entidades()
    {
        var parsed = ImportParser.Parse(Sgml, ImportFormat.Ofx, "Banco");

        Assert.Empty(parsed.Errors);
        Assert.Equal(2, parsed.Rows.Count);
        var (spend, income) = (parsed.Rows[0], parsed.Rows[1]);
        Assert.Equal((ImportKind.Expense, new DateOnly(2026, 11, 5), 1250.50m, "DOP", "Banco"), (spend.Kind, spend.Date, spend.Amount, spend.Currency, spend.Own));
        Assert.Equal("SUPERMERCADO NACIONAL", spend.Other);
        Assert.Equal("SUPERMERCADO NACIONAL · COMPRA POS", spend.Description);
        Assert.Equal((ImportKind.Income, 45000m, "NOMINA & BONO"), (income.Kind, income.Amount, income.Other));
    }

    [Fact]
    public void Lee_el_formato_XML()
    {
        const string xml = "<?xml version=\"1.0\"?><OFX><CURDEF>USD</CURDEF><STMTTRN><DTPOSTED>20261201</DTPOSTED><TRNAMT>-9.99</TRNAMT><NAME>Spotify</NAME></STMTTRN></OFX>";
        var row = Assert.Single(ImportParser.Parse(xml, ImportFormat.Ofx, "Tarjeta").Rows);
        Assert.Equal((ImportKind.Expense, 9.99m, "USD", "Spotify"), (row.Kind, row.Amount, row.Currency, row.Description));
    }

    [Theory]
    [InlineData("esto no es un extracto", "OFX")]
    [InlineData("<OFX><BANKTRANLIST></BANKTRANLIST></OFX>", "no contiene")]
    public void Un_archivo_que_no_sirve_da_un_error_claro(string content, string fragment)
    {
        var parsed = ImportParser.Parse(content, ImportFormat.Ofx, "Banco");
        Assert.Empty(parsed.Rows);
        Assert.Contains(fragment, Assert.Single(parsed.Errors).Message);
    }

    [Fact]
    public void Una_fila_con_fecha_o_importe_invalido_se_reporta_y_el_resto_se_lee()
    {
        const string ofx = "<OFX><STMTTRN><DTPOSTED>xx<TRNAMT>-5<NAME>A</STMTTRN><STMTTRN><DTPOSTED>20261201<TRNAMT>-7<NAME>B</STMTTRN></OFX>";
        var parsed = ImportParser.Parse(ofx, ImportFormat.Ofx, "Banco");
        Assert.Single(parsed.Rows);
        Assert.Single(parsed.Errors);
    }
}
