using Contabot.Web.Services;

namespace Contabot.Tests.Stats;

public sealed class ChartMathTests
{
    [Fact]
    public void La_escala_redondea_a_pasos_limpios_y_siempre_incluye_el_rango()
    {
        var (min, max, step) = ChartMath.NiceScale(0m, 870m, includeZero: true);
        Assert.Equal(0m, min);
        Assert.True(max >= 870m);
        Assert.Equal(0m, max % step);

        var (lo, hi, _) = ChartMath.NiceScale(120m, 380m, includeZero: false);
        Assert.True(lo <= 120m && hi >= 380m);
        Assert.True(lo > 0m);

        var flat = ChartMath.NiceScale(5m, 5m, includeZero: true);
        Assert.True(flat.Max > flat.Min);                                           // un rango vacío no divide entre cero
    }

    [Theory]
    [InlineData(950, "950")]
    [InlineData(12500, "12,5 k")]
    [InlineData(-12500, "-12,5 k")]
    [InlineData(1500000, "1,5 M")]
    public void Las_etiquetas_del_eje_son_completas_o_compactas(int value, string expected)
    {
        var previous = System.Globalization.CultureInfo.CurrentCulture;
        System.Globalization.CultureInfo.CurrentCulture = System.Globalization.CultureInfo.GetCultureInfo("es-ES");
        try { Assert.Equal(expected, ChartMath.Tick(value)); }
        finally { System.Globalization.CultureInfo.CurrentCulture = previous; }
    }

    [Fact]
    public void Los_dias_y_meses_se_escriben_cortos_y_con_el_mes_en_el_dia_uno()
    {
        Assert.Equal("dic", ChartMath.MonthLabel(new DateOnly(2026, 12, 1)));
        Assert.Equal("ene 2027", ChartMath.MonthLong(new DateOnly(2027, 1, 1)));
        Assert.Equal("1 dic", ChartMath.DayLabel(new DateOnly(2026, 12, 1)));
        Assert.Equal("15", ChartMath.DayLabel(new DateOnly(2026, 12, 15)));
        Assert.Equal("15 dic 2026", ChartMath.DayLong(new DateOnly(2026, 12, 15)));
        Assert.Equal("1.5", ChartMath.F(1.5m));
        Assert.Equal("2", ChartMath.F(2.0));
    }

    [Fact]
    public void La_columna_se_redondea_en_la_punta_hacia_arriba_o_hacia_abajo_y_una_vacia_no_dibuja_nada()
    {
        Assert.Equal(string.Empty, ChartMath.ColumnPath(10, 100, 100.2, 20));
        Assert.StartsWith("M10 100V", ChartMath.ColumnPath(10, 100, 40, 20));
        Assert.Contains("H26", ChartMath.ColumnPath(10, 100, 40, 20));              // sube: la punta está más arriba que la base
        Assert.Contains("V156", ChartMath.ColumnPath(10, 100, 160, 20));            // baja: la punta está más abajo
    }
}
