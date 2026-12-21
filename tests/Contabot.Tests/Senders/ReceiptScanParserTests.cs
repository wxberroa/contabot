using Contabot.Application.Ai;
using Contabot.Application.Queries;
using Contabot.Domain.Categories;

namespace Contabot.Tests.Senders;

public class ReceiptScanParserTests
{
    private static readonly CategoryDto Food = new(CategoryId.New(), "Supermercado", null);
    private static readonly CategoryDto Health = new(CategoryId.New(), "Salud", null);
    private static readonly CategoryDto[] Categories = [Food, Health];

    [Fact]
    public void Lee_todos_los_datos_aunque_el_modelo_rodee_el_json_de_texto()
    {
        var reply = "Claro, aquí está:\n```json\n{\"comercio\":\" Mercadona \",\"fecha\":\"2026-12-18\",\"total\":45.5,\"moneda\":\"eur\",\"categoria\":\"supermercado\",\"nota\":\"Compra semanal\"}\n```";

        var scan = ReceiptScanParser.Parse(reply, Categories);

        Assert.True(scan.Succeeded);
        Assert.Equal(("Mercadona", new DateOnly(2026, 12, 18), 45.5m, "EUR"), (scan.Merchant, scan.Date, scan.Total, scan.Currency));
        Assert.Equal((Food.Id.Value, "Supermercado", "Compra semanal"), (scan.CategoryId, scan.CategoryName, scan.Note));
        Assert.True(scan.HasAnything);
    }

    [Fact]
    public void El_total_puede_venir_entre_comillas_y_con_coma_decimal()
    {
        Assert.Equal(1234.56m, ReceiptScanParser.Parse("""{"total":"1.234,56"}""", Categories).Total);
        Assert.Equal(12m, ReceiptScanParser.Parse("""{"total":"12"}""", Categories).Total);
    }

    [Fact]
    public void Descarta_lo_que_no_es_valido_sin_inventar_nada()
    {
        var scan = ReceiptScanParser.Parse(
            """{"comercio":"","fecha":"ayer","total":-5,"moneda":"euros","categoria":"Viajes a Marte","nota":null}""", Categories);

        Assert.True(scan.Succeeded);
        Assert.Null(scan.Merchant);
        Assert.Null(scan.Date);
        Assert.Null(scan.Total);
        Assert.Null(scan.Currency);
        Assert.Null(scan.CategoryId);
        Assert.False(scan.HasAnything);
    }

    [Fact]
    public void Recorta_los_textos_largos_y_no_falla_con_tipos_inesperados()
    {
        var scan = ReceiptScanParser.Parse($$"""{"comercio":"{{new string('x', 300)}}","total":true,"fecha":20261218}""", Categories);

        Assert.Equal(120, scan.Merchant!.Length);
        Assert.Null(scan.Total);
        Assert.Null(scan.Date);
    }

    [Theory]
    [InlineData("no tengo nada que decir")]
    [InlineData("{ roto")]
    [InlineData("[1,2,3]")]
    public void Una_respuesta_sin_objeto_json_es_un_fallo(string reply)
    {
        var scan = ReceiptScanParser.Parse(reply, Categories);

        Assert.False(scan.Succeeded);
        Assert.NotNull(scan.Error);
    }
}
