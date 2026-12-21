using Contabot.Application.Planning;
using Contabot.Web.Services;

namespace Contabot.Tests.Calendar;

public sealed class SankeyTests
{
    private static CategoryYearRow Row(string name, decimal total, bool uncategorized = false) =>
        new(name, uncategorized, [total, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0, 0]);

    private static CategoryYearReport Report(decimal income, params CategoryYearRow[] expenses) =>
        new(2026, "DOP", income > 0 ? [Row("Sueldo", income)] : [], expenses);

    [Fact]
    public void Con_ahorro_los_destinos_son_las_categorias_mas_el_ahorro()
    {
        var (sources, sinks) = Sankey.FromReport(Report(1000, Row("Casa", 400), Row("Comida", 200)));

        Assert.Equal([Sankey.IncomeLabel], sources.Select(s => s.Label));
        Assert.Equal(["Casa", "Comida", Sankey.SavingLabel], sinks.Select(s => s.Label));
        Assert.Equal(400, sinks[^1].Amount);
        Assert.Equal(SankeyKind.Saving, sinks[^1].Kind);
    }

    [Fact]
    public void Si_se_gasta_mas_de_lo_que_entra_aparece_un_origen_que_cubre_la_diferencia()
    {
        var (sources, sinks) = Sankey.FromReport(Report(500, Row("Casa", 400), Row("Comida", 300)));

        Assert.Equal([Sankey.IncomeLabel, Sankey.DeficitLabel], sources.Select(s => s.Label));
        Assert.Equal(200, sources[1].Amount);
        Assert.DoesNotContain(sinks, s => s.Label == Sankey.SavingLabel);
    }

    [Fact]
    public void Las_categorias_pequenas_se_agrupan_en_otras_y_sin_categoria_conserva_su_nombre()
    {
        var rows = Enumerable.Range(1, 10).Select(i => Row($"C{i}", 100 - i)).Append(Row("x", 1, uncategorized: true)).ToArray();
        var (_, sinks) = Sankey.FromReport(Report(5000, rows));

        Assert.Equal(Sankey.MaxCategories + 2, sinks.Count);   // 8 + Otras + Ahorro
        var other = sinks.Single(s => s.Label == Sankey.OtherLabel);
        Assert.Equal(rows.Skip(Sankey.MaxCategories).Sum(r => r.Total), other.Amount);

        var (_, small) = Sankey.FromReport(Report(100, Row("x", 1, uncategorized: true)));
        Assert.Contains(small, s => s.Label == CategoryYearReportBuilder.NoCategory);
    }

    [Fact]
    public void Sin_ingresos_ni_gastos_no_hay_diagrama()
    {
        var (sources, sinks) = Sankey.FromReport(Report(0));
        Assert.True(Sankey.Layout(sources, sinks, 0, 100, 100).IsEmpty);
    }

    [Fact]
    public void Cada_cinta_nace_y_muere_dentro_de_su_nodo_y_todo_cuadra()
    {
        var (sources, sinks) = Sankey.FromReport(Report(500, Row("Casa", 400), Row("Comida", 300)));
        var d = Sankey.Layout(sources, sinks, 10, 510, 300);

        Assert.Equal(sources.Count + sinks.Count, d.Nodes.Count);
        Assert.Equal(sinks.Sum(s => s.Amount), d.Links.Sum(l => l.Amount));
        Assert.All(d.Nodes, n => Assert.InRange(n.Y, -0.001, 300.001));
        Assert.All(d.Nodes, n => Assert.InRange(n.Y + n.Height, 0, 300.001));
        Assert.All(d.Links, l => { Assert.StartsWith("M", l.Path); Assert.EndsWith("Z", l.Path); });
        Assert.Contains(d.Links, l => l.Kind == SankeyKind.Deficit);
        // La misma altura por unidad en toda la columna: 400 mide el doble que 200.
        var casa = d.Nodes.Single(n => n.Label == "Casa");
        var deficit = d.Nodes.Single(n => n.Label == Sankey.DeficitLabel);
        Assert.Equal(casa.Height / 400, deficit.Height / 200, 6);
    }

    [Fact]
    public void Una_cinta_de_ahorro_se_marca_como_ahorro()
    {
        var (sources, sinks) = Sankey.FromReport(Report(1000, Row("Casa", 400)));
        var d = Sankey.Layout(sources, sinks, 0, 400, 200);
        Assert.Contains(d.Links, l => l.Kind == SankeyKind.Saving && l.To == Sankey.SavingLabel);
        Assert.Contains(d.Links, l => l.Kind == SankeyKind.Expense && l.To == "Casa");
    }

    [Fact]
    public void Las_etiquetas_de_categorias_pequenas_no_se_superponen()
    {
        var (sources, sinks) = Sankey.FromReport(Report(5000,
            Row("Vivienda", 2000), Row("C1", 20), Row("C2", 18), Row("C3", 15), Row("C4", 12), Row("C5", 10), Row("C6", 8)));
        const double maxY = 320;
        const double minStep = 34;
        var d = Sankey.Layout(sources, sinks, 150, 588, maxY - 20);
        var right = d.Nodes.Where(n => !n.IsSource).ToList();
        var positions = Sankey.LabelPositions(right, minStep, maxY);

        var ys = right.Select(n => positions[n]).Order().ToList();
        Assert.Equal(right.Count, ys.Count);
        Assert.True(ys[0] >= minStep / 2 - 0.001);
        Assert.True(ys[^1] <= maxY - minStep / 2 + 0.001);
        for (var i = 1; i < ys.Count; i++)
            Assert.True(ys[i] - ys[i - 1] >= minStep - 0.001);
    }
}
