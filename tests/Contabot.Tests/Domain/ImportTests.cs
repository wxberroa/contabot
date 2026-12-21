using Contabot.Application.Import;
using Contabot.Domain.Accounts;

namespace Contabot.Tests.Domain;

public class CsvTests
{
    [Fact]
    public void Lee_comillas_saltos_de_linea_y_comillas_escapadas()
    {
        var rows = Csv.Parse("a,b,c\r\n\"x, y\",\"di \"\"hola\"\"\",\"linea1\nlinea2\"\r\n\r\n1,2,3");

        Assert.Equal(3, rows.Count);
        Assert.Equal(["x, y", "di \"hola\"", "linea1\nlinea2"], rows[1]);
        Assert.Equal(["1", "2", "3"], rows[2]);
    }

    [Theory]
    [InlineData("a;b;c\n1;2;3")]
    [InlineData("a\tb\tc\n1\t2\t3")]
    [InlineData("﻿a,b,c\n1,2,3")]
    public void Detecta_el_delimitador_y_quita_el_BOM(string text)
    {
        var rows = Csv.Parse(text);
        Assert.Equal(["a", "b", "c"], rows[0]);
        Assert.Equal(["1", "2", "3"], rows[1]);
    }
}

public class ImportParserTests
{
    private const string FireflyHeader =
        "user_id,group_id,journal_id,created_at,updated_at,group_title,type,currency_code,currency_name,currency_decimal_places," +
        "amount,foreign_currency_code,foreign_amount,description,date,source_name,source_iban,source_type,destination_name," +
        "destination_iban,destination_type,reconciled,category_name,budget_name,bill_name,tags,notes";

    private static string Firefly(params string[] rows) => FireflyHeader + "\n" + string.Join("\n", rows);

    [Theory]
    [InlineData("12,50", "12.50")]
    [InlineData("12.50", "12.50")]
    [InlineData("1.234,56", "1234.56")]
    [InlineData("1,234.56", "1234.56")]
    [InlineData("-45,00", "-45.00")]
    [InlineData("1.234", "1234")]
    [InlineData("€ 9,99", "9.99")]
    public void Los_importes_se_leen_con_cualquier_formato(string text, string expected)
    {
        Assert.True(ImportParser.TryAmount(text, out var value));
        Assert.Equal(decimal.Parse(expected, System.Globalization.CultureInfo.InvariantCulture), value);
    }

    [Theory]
    [InlineData("2026-12-05", "2026-12-05")]
    [InlineData("05/12/2026", "2026-12-05")]
    [InlineData("5-12-2026", "2026-12-05")]
    [InlineData("2026-12-05T23:30:00+01:00", "2026-12-05")]   // se queda con el día escrito, sin convertir de zona
    public void Las_fechas_se_leen_con_los_formatos_habituales(string text, string expected)
    {
        Assert.True(ImportParser.TryDate(text, out var date));
        Assert.Equal(DateOnly.Parse(expected), date);
    }

    [Fact]
    public void Firefly_se_interpreta_por_tipo_de_movimiento()
    {
        var csv = Firefly(
            "1,1,1,x,x,,Withdrawal,EUR,Euro,2,-45.50,,,Compra,2026-12-01T00:00:00+01:00,Banco,,Asset account,Mercadona,,Expense account,0,Supermercado,,,,",
            "1,2,2,x,x,,Deposit,EUR,Euro,2,2000.00,,,Nómina,2026-12-02T00:00:00+01:00,Empresa,,Revenue account,Banco,,Asset account,0,,,,,",
            "1,3,3,x,x,,Transfer,EUR,Euro,2,150.00,,,Pago tarjeta,2026-12-03T00:00:00+01:00,Banco,,Asset account,Visa,,Asset account,0,,,,,",
            "1,4,4,x,x,,Opening balance,EUR,Euro,2,1000.00,,,Saldo inicial,2026-01-01T00:00:00+01:00,Initial balance,,Initial balance account,Banco,,Asset account,0,,,,,",
            "1,5,5,x,x,,Reconciliation,EUR,Euro,2,5.00,,,Ajuste,2026-12-04T00:00:00+01:00,Banco,,Asset account,Reconciliation,,Reconciliation account,0,,,,,");

        var parsed = ImportParser.Parse(csv, ImportFormat.Firefly);

        Assert.Empty(parsed.Errors);
        Assert.Equal(1, parsed.Skipped);                               // la conciliación se omite
        Assert.Equal(4, parsed.Rows.Count);

        var expense = parsed.Rows[0];
        Assert.Equal((ImportKind.Expense, "Banco", "Mercadona", 45.50m, "Supermercado"),
            (expense.Kind, expense.Own, expense.Other, expense.Amount, expense.Category));   // el signo no importa: manda el tipo
        Assert.Equal(new DateOnly(2026, 12, 1), expense.Date);

        var income = parsed.Rows[1];
        Assert.Equal((ImportKind.Income, "Banco", "Empresa"), (income.Kind, income.Own, income.Other));

        var transfer = parsed.Rows[2];
        Assert.Equal((ImportKind.Transfer, "Banco", "Visa"), (transfer.Kind, transfer.Own, transfer.Other));

        Assert.Equal((ImportKind.Opening, "Banco", 1000m), (parsed.Rows[3].Kind, parsed.Rows[3].Own, parsed.Rows[3].Amount));
    }

    [Fact]
    public void Firefly_pagar_una_deuda_es_una_transferencia_hacia_ella()
    {
        var csv = Firefly("1,1,1,x,x,,Withdrawal,EUR,Euro,2,-200.00,,,Cuota,2026-12-01T00:00:00+01:00,Banco,,Asset account,Préstamo coche,,Loan,0,,,,,");

        var row = Assert.Single(ImportParser.Parse(csv, ImportFormat.Firefly).Rows);

        Assert.Equal((ImportKind.Transfer, "Banco", "Préstamo coche", AccountKind.Loan), (row.Kind, row.Own, row.Other, row.OtherKind));
    }

    [Fact]
    public void Firefly_con_columnas_que_faltan_se_rechaza_con_un_mensaje_claro()
    {
        var parsed = ImportParser.Parse("fecha,importe\n2026-12-01,5", ImportFormat.Firefly);
        Assert.Empty(parsed.Rows);
        Assert.Contains("Firefly", Assert.Single(parsed.Errors).Message);
    }

    [Fact]
    public void Las_filas_malas_se_reportan_con_su_numero_de_linea_y_las_buenas_siguen()
    {
        var csv = Firefly(
            "1,1,1,x,x,,Withdrawal,EUR,Euro,2,-5.00,,,Ok,2026-12-01,Banco,,Asset account,Tienda,,Expense account,0,,,,,",
            "1,2,2,x,x,,Withdrawal,EUR,Euro,2,abc,,,Mal,2026-12-02,Banco,,Asset account,Tienda,,Expense account,0,,,,,",
            "1,3,3,x,x,,Withdrawal,EUR,Euro,2,-5.00,,,Mal,no-es-fecha,Banco,,Asset account,Tienda,,Expense account,0,,,,,");

        var parsed = ImportParser.Parse(csv, ImportFormat.Firefly);

        Assert.Single(parsed.Rows);
        Assert.Equal([3, 4], parsed.Errors.Select(e => e.Line));
    }

    [Fact]
    public void El_csv_generico_usa_el_signo_para_distinguir_gasto_de_ingreso()
    {
        var csv = "Fecha;Concepto;Importe;Comercio;Categoría\n" +
                  "01/12/2026;Compra semanal;-45,50;Mercadona;Supermercado\n" +
                  "02/12/2026;Nómina;2.000,00;Empresa;\n";

        var parsed = ImportParser.Parse(csv, ImportFormat.Generic, "Banco");

        Assert.Empty(parsed.Errors);
        Assert.Equal((ImportKind.Expense, 45.50m, "Mercadona", "Supermercado", "Banco"),
            (parsed.Rows[0].Kind, parsed.Rows[0].Amount, parsed.Rows[0].Other, parsed.Rows[0].Category, parsed.Rows[0].Own));
        Assert.Equal((ImportKind.Income, 2000m, (string?)null), (parsed.Rows[1].Kind, parsed.Rows[1].Amount, parsed.Rows[1].Category));
    }

    [Fact]
    public void El_csv_generico_pide_cuenta_y_las_columnas_minimas()
    {
        Assert.Contains("cuenta", Assert.Single(ImportParser.Parse("fecha,importe\n2026-12-01,5", ImportFormat.Generic, null).Errors).Message);
        Assert.Contains("fecha", Assert.Single(ImportParser.Parse("concepto,saldo\nx,5", ImportFormat.Generic, "Banco").Errors).Message);
    }

    private const string YnabCsv =
        "\"Account\",\"Flag\",\"Date\",\"Payee\",\"Category Group/Category\",\"Category Group\",\"Category\",\"Memo\",\"Outflow\",\"Inflow\",\"Cleared\"\n" +
        "\"Cuenta\",\"\",\"15/12/2026\",\"Super\",\"Comida: Super\",\"Comida\",\"Super\",\"semana\",\"45.50\",\"0.00\",\"Cleared\"\n" +
        "\"Cuenta\",\"\",\"16/12/2026\",\"Empresa\",\"\",\"\",\"\",\"nómina\",\"0.00\",\"2000.00\",\"Cleared\"\n";

    private const string MintCsv =
        "\"Date\",\"Description\",\"Original Description\",\"Amount\",\"Transaction Type\",\"Category\",\"Account Name\",\"Labels\",\"Notes\"\n" +
        "\"12/31/2026\",\"Cafe\",\"CAFE SHOP 123\",\"4.50\",\"debit\",\"Coffee\",\"Visa\",\"\",\"\"\n" +
        "\"1/2/2027\",\"Paycheck\",\"ACME PAYROLL\",\"1500.00\",\"credit\",\"Income\",\"Checking\",\"\",\"\"\n" +
        "\"1/3/2027\",\"Raro\",\"X\",\"9.00\",\"otro\",\"\",\"Visa\",\"\",\"\"\n";

    private const string ActualCsv =
        "Account,Date,Payee,Notes,Category,Amount,Cleared\n" +
        "Checking,2026-12-20,Netflix,suscripción,Ocio,-12.99,Cleared\n" +
        "Checking,2026-12-21,Refund,,,20.00,\n";

    [Fact]
    public void Se_reconoce_de_que_app_viene_el_archivo_por_sus_columnas()
    {
        Assert.Equal(ImportPreset.Ynab, ImportPresets.Detect(ImportParser.Headers(YnabCsv)));
        Assert.Equal(ImportPreset.Mint, ImportPresets.Detect(ImportParser.Headers(MintCsv)));
        Assert.Equal(ImportPreset.Actual, ImportPresets.Detect(ImportParser.Headers(ActualCsv)));
        Assert.Null(ImportPresets.Detect(ImportParser.Headers("fecha,importe\n2026-12-01,5")));
        Assert.Empty(ImportParser.Headers(string.Empty));
    }

    [Fact]
    public void El_preset_de_ynab_une_salidas_y_entradas()
    {
        var parsed = ImportParser.Parse(YnabCsv, ImportFormat.Generic, "Banco");   // Auto lo reconoce

        Assert.Empty(parsed.Errors);
        Assert.Equal((ImportKind.Expense, 45.50m, "Super", "Super", "semana"),
            (parsed.Rows[0].Kind, parsed.Rows[0].Amount, parsed.Rows[0].Other, parsed.Rows[0].Category, parsed.Rows[0].Description));
        Assert.Equal((ImportKind.Income, 2000m, new DateOnly(2026, 12, 16)), (parsed.Rows[1].Kind, parsed.Rows[1].Amount, parsed.Rows[1].Date));
    }

    [Fact]
    public void El_preset_de_mint_usa_la_columna_de_tipo_y_fechas_mes_dia_ano()
    {
        var parsed = ImportParser.Parse(MintCsv, ImportFormat.Generic, "Visa", ImportPreset.Mint);

        Assert.Equal((ImportKind.Expense, 4.50m, new DateOnly(2026, 12, 31), "Coffee"),
            (parsed.Rows[0].Kind, parsed.Rows[0].Amount, parsed.Rows[0].Date, parsed.Rows[0].Category));
        Assert.Equal((ImportKind.Income, new DateOnly(2027, 1, 2)), (parsed.Rows[1].Kind, parsed.Rows[1].Date));
        Assert.Equal("Cafe", parsed.Rows[0].Description);
        Assert.Equal("CAFE SHOP 123", parsed.Rows[0].Other);
        Assert.Equal(2, parsed.Rows.Count);
        Assert.Equal(4, Assert.Single(parsed.Errors).Line);   // «otro» no es ni cargo ni abono
    }

    [Fact]
    public void El_preset_de_actual_lee_el_importe_con_signo()
    {
        var parsed = ImportParser.Parse(ActualCsv, ImportFormat.Generic, "Checking", ImportPreset.Actual);

        Assert.Empty(parsed.Errors);
        Assert.Equal((ImportKind.Expense, 12.99m, "Netflix", "Ocio"), (parsed.Rows[0].Kind, parsed.Rows[0].Amount, parsed.Rows[0].Other, parsed.Rows[0].Category));
        Assert.Equal(ImportKind.Income, parsed.Rows[1].Kind);
    }

    [Fact]
    public void Las_columnas_elegidas_a_mano_mandan_sobre_los_nombres()
    {
        var csv = "Dia;Cargo;Abono;Texto\n03/04/2027;10,00;;Pan\n04/04/2027;;7,00;Devolución\n";
        var map = new ImportMapping("Dia", null, "Texto", Outflow: "Cargo", Inflow: "Abono", MonthFirst: true);

        var parsed = ImportParser.Parse(csv, ImportFormat.Generic, "Banco", ImportPreset.Custom, map);

        Assert.Empty(parsed.Errors);
        Assert.Equal(new DateOnly(2027, 3, 4), parsed.Rows[0].Date);   // mes/día/año
        Assert.Equal((ImportKind.Expense, 10m, "Pan"), (parsed.Rows[0].Kind, parsed.Rows[0].Amount, parsed.Rows[0].Description));
        Assert.Equal((ImportKind.Income, 7m), (parsed.Rows[1].Kind, parsed.Rows[1].Amount));

        // Sin fecha o sin importe elegidos, se avisa.
        var missing = ImportParser.Parse(csv, ImportFormat.Generic, "Banco", ImportPreset.Custom, new ImportMapping("Dia", null));
        Assert.Contains("columnas", Assert.Single(missing.Errors).Message);
        Assert.True(map.HasAmount);
        Assert.False(new ImportMapping("Dia", null).HasAmount);
    }

    [Fact]
    public void Una_fila_sin_ningun_importe_legible_se_rechaza_en_ynab()
    {
        var csv = "Date,Outflow,Inflow\n2026-12-01,,\n2026-12-02,3.00,\n";
        var parsed = ImportParser.Parse(csv, ImportFormat.Generic, "Banco", ImportPreset.Ynab);

        Assert.Equal(2, Assert.Single(parsed.Errors).Line);
        Assert.Single(parsed.Rows);
    }
}
