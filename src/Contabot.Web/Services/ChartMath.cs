using System.Globalization;

namespace Contabot.Web.Services;

/// <summary>Una serie de un gráfico. <c>Css</c> elige el color (clases <c>s-inc</c>, <c>s-exp</c>, <c>s-acc</c>… de app.css).</summary>
public sealed record ChartSeries(string Name, IReadOnlyList<decimal> Values, string Css);

/// <summary>Escalas "bonitas" y formatos de eje para los gráficos SVG (sin JavaScript ni librerías).</summary>
public static class ChartMath
{
    private static CultureInfo Es => CultureInfo.CurrentCulture;

    /// <summary>Marcas del eje con pasos 1-2-2,5-5 × 10ⁿ que incluyen el rango pedido (y el cero si <paramref name="includeZero"/>).</summary>
    public static (decimal Min, decimal Max, decimal Step) NiceScale(decimal min, decimal max, bool includeZero, int target = 4)
    {
        if (includeZero) { min = Math.Min(min, 0); max = Math.Max(max, 0); }
        if (max == min) { max = min + 1; }

        var rough = (max - min) / target;
        var magnitude = (decimal)Math.Pow(10, Math.Floor(Math.Log10((double)rough)));
        var step = new[] { 1m, 2m, 2.5m, 5m, 10m }.Select(s => s * magnitude).First(s => s >= rough);
        return (Math.Floor(min / step) * step, Math.Ceiling(max / step) * step, step);
    }

    /// <summary>Etiqueta de eje: completa por debajo de 10.000 y compacta (12 k, 1,5 M) a partir de ahí.</summary>
    public static string Tick(decimal v)
    {
        var abs = Math.Abs(v);
        if (abs >= 1_000_000m) return (v / 1_000_000m).ToString("0.#", Es) + " M";
        if (abs >= 10_000m) return (v / 1_000m).ToString("0.#", Es) + " k";
        return v.ToString("0.##", Es);
    }

    private static readonly string[] MonthShort = ["ene", "feb", "mar", "abr", "may", "jun", "jul", "ago", "sep", "oct", "nov", "dic"];
    public static string MonthLabel(DateOnly month) => MonthShort[month.Month - 1];
    public static string MonthLong(DateOnly month) => $"{MonthShort[month.Month - 1]} {month.Year}";

    /// <summary>Día para el eje de un gráfico diario: el número, y con el mes en el día 1.</summary>
    public static string DayLabel(DateOnly day) => day.Day == 1 ? $"1 {MonthShort[day.Month - 1]}" : day.Day.ToString(CultureInfo.InvariantCulture);
    public static string DayLong(DateOnly day) => $"{day.Day} {MonthShort[day.Month - 1]} {day.Year}";

    public static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
    public static string F(decimal v) => ((double)v).ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>Columna con el extremo (el de la punta) redondeado 4 px y la base recta, anclada a la línea base.</summary>
    public static string ColumnPath(double x, double baseline, double tip, double width)
    {
        var h = Math.Abs(tip - baseline);
        if (h < 0.5) return string.Empty;
        var r = Math.Min(4, Math.Min(width / 2, h));
        var up = tip < baseline;
        return up
            ? $"M{F(x)} {F(baseline)}V{F(tip + r)}Q{F(x)} {F(tip)} {F(x + r)} {F(tip)}H{F(x + width - r)}Q{F(x + width)} {F(tip)} {F(x + width)} {F(tip + r)}V{F(baseline)}Z"
            : $"M{F(x)} {F(baseline)}V{F(tip - r)}Q{F(x)} {F(tip)} {F(x + r)} {F(tip)}H{F(x + width - r)}Q{F(x + width)} {F(tip)} {F(x + width)} {F(tip - r)}V{F(baseline)}Z";
    }
}
