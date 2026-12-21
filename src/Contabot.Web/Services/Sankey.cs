using System.Globalization;
using Contabot.Application.Planning;

namespace Contabot.Web.Services;

public enum SankeyKind { Income, Expense, Saving, Deficit }

public sealed record SankeyItem(string Label, decimal Amount, SankeyKind Kind);

/// <summary>Un nodo ya colocado: rectángulo en la columna de origen (<see cref="IsSource"/>) o de destino.</summary>
public sealed record SankeyNode(string Label, decimal Amount, SankeyKind Kind, bool IsSource, double X, double Y, double Height);

/// <summary>Una cinta entre un origen y un destino, como trazado SVG cerrado.</summary>
public sealed record SankeyLink(string Path, decimal Amount, SankeyKind Kind, string From, string To);

public sealed record SankeyDiagram(IReadOnlyList<SankeyNode> Nodes, IReadOnlyList<SankeyLink> Links)
{
    public bool IsEmpty => Nodes.Count == 0;
}

/// <summary>
/// Diagrama de flujo (Sankey) en SVG puro: de dónde viene el dinero y a dónde va. Calcula las posiciones sin ninguna
/// biblioteca de gráficos; el resultado son rectángulos y trazados que la página dibuja tal cual.
/// </summary>
public static class Sankey
{
    public const int MaxCategories = 8;
    public const string OtherLabel = "Otras";
    public const string SavingLabel = "Ahorro";
    public const string IncomeLabel = "Ingresos";
    public const string DeficitLabel = "Ahorros previos o deudas";

    /// <summary>
    /// Ingresos → categorías de gasto → ahorro. Si se gastó más de lo que entró aparece un origen «Ahorros previos o deudas»
    /// que cubre la diferencia (así el diagrama siempre cuadra). Las categorías pequeñas se agrupan en «Otras».
    /// </summary>
    public static (IReadOnlyList<SankeyItem> Sources, IReadOnlyList<SankeyItem> Sinks) FromReport(CategoryYearReport report)
    {
        var income = report.IncomeTotal;
        var expense = report.ExpenseTotal;

        var sources = new List<SankeyItem>();
        if (income > 0) sources.Add(new(IncomeLabel, income, SankeyKind.Income));
        if (expense > income) sources.Add(new(DeficitLabel, expense - income, SankeyKind.Deficit));

        var rows = report.Expenses.Where(r => r.Total > 0).ToList();   // ya vienen de mayor a menor, con «Sin categoría» al final
        var shown = rows.Take(MaxCategories).ToList();
        var sinks = shown.Select(r => new SankeyItem(r.Uncategorized ? CategoryYearReportBuilder.NoCategory : r.Name, r.Total, SankeyKind.Expense)).ToList();
        if (rows.Count > shown.Count) sinks.Add(new(OtherLabel, rows.Skip(shown.Count).Sum(r => r.Total), SankeyKind.Expense));
        if (income > expense) sinks.Add(new(SavingLabel, income - expense, SankeyKind.Saving));
        return (sources, sinks);
    }

    /// <param name="x0">Borde izquierdo del origen.</param>
    /// <param name="x1">Borde derecho del destino.</param>
    public static SankeyDiagram Layout(IReadOnlyList<SankeyItem> sources, IReadOnlyList<SankeyItem> sinks,
        double x0, double x1, double height, double nodeWidth = 12, double gap = 8)
    {
        var total = Math.Max(sources.Sum(s => s.Amount), sinks.Sum(s => s.Amount));
        if (total <= 0 || sources.Count == 0 || sinks.Count == 0) return new SankeyDiagram([], []);

        var usable = Math.Min(height - gap * (sources.Count - 1), height - gap * (sinks.Count - 1));
        var scale = usable / (double)total;

        var left = Stack(sources, true, x0, scale, gap, height);
        var right = Stack(sinks, false, x1 - nodeWidth, scale, gap, height);

        var links = BuildLinks(sources, sinks, left, right, scale, x0 + nodeWidth, x1 - nodeWidth);
        return new SankeyDiagram([.. left, .. right], links);
    }

    private static SankeyKind LinkKind(SankeyItem source, SankeyItem sink)
    {
        if (sink.Kind == SankeyKind.Saving) return SankeyKind.Saving;
        return source.Kind == SankeyKind.Deficit ? SankeyKind.Deficit : SankeyKind.Expense;
    }

    private static List<SankeyLink> BuildLinks(IReadOnlyList<SankeyItem> sources, IReadOnlyList<SankeyItem> sinks,
        List<SankeyNode> left, List<SankeyNode> right, double scale, double xa, double xb)
    {
        var links = new List<SankeyLink>();
        var sourceUsed = new double[sources.Count];
        var sinkUsed = new double[sinks.Count];
        var si = 0;
        var remaining = sources.Count > 0 ? sources[0].Amount : 0m;

        for (var ti = 0; ti < sinks.Count; ti++)
        {
            var need = sinks[ti].Amount;
            while (need > 0 && si < sources.Count)
            {
                var part = Math.Min(need, remaining);
                if (part > 0)
                {
                    var thickness = (double)part * scale;
                    var y0 = left[si].Y + sourceUsed[si];
                    var y1 = right[ti].Y + sinkUsed[ti];
                    links.Add(new SankeyLink(Ribbon(xa, y0, xb, y1, thickness), part, LinkKind(sources[si], sinks[ti]),
                        sources[si].Label, sinks[ti].Label));
                    sourceUsed[si] += thickness;
                    sinkUsed[ti] += thickness;
                    need -= part;
                    remaining -= part;
                }
                if (remaining <= 0 && ++si < sources.Count) remaining = sources[si].Amount;
                else if (remaining <= 0) break;
            }
        }
        return links;
    }

    private static List<SankeyNode> Stack(IReadOnlyList<SankeyItem> items, bool isSource, double x, double scale, double gap, double height)
    {
        var used = items.Sum(i => (double)i.Amount * scale) + gap * (items.Count - 1);
        var y = (height - used) / 2;    // la columna más corta se centra
        var nodes = new List<SankeyNode>();
        foreach (var item in items)
        {
            var h = (double)item.Amount * scale;
            nodes.Add(new SankeyNode(item.Label, item.Amount, item.Kind, isSource, x, y, h));
            y += h + gap;
        }
        return nodes;
    }

    private static string Ribbon(double xa, double ya, double xb, double yb, double t)
    {
        var mid = (xa + xb) / 2;
        static string F(double v) => v.ToString("0.##", CultureInfo.InvariantCulture);
        return $"M{F(xa)},{F(ya)} C{F(mid)},{F(ya)} {F(mid)},{F(yb)} {F(xb)},{F(yb)} L{F(xb)},{F(yb + t)} C{F(mid)},{F(yb + t)} {F(mid)},{F(ya + t)} {F(xa)},{F(ya + t)} Z";
    }

    /// <summary>
    /// Posiciones verticales de las etiquetas de una columna sin que se pisen entre sí.
    /// Empuja hacia abajo si están demasiado juntas y, si la última se sale del alto, reajusta hacia arriba.
    /// </summary>
    public static IReadOnlyDictionary<SankeyNode, double> LabelPositions(
        IReadOnlyList<SankeyNode> column, double minStep, double maxY)
    {
        var result = new Dictionary<SankeyNode, double>();
        if (column.Count == 0) return result;

        var ordered = column.OrderBy(n => n.Y + n.Height / 2).ToList();
        var half = minStep / 2;
        var ys = ordered.Select(n => n.Y + n.Height / 2).ToArray();

        ys[0] = Math.Max(half, ys[0]);
        for (var i = 1; i < ys.Length; i++)
            ys[i] = Math.Max(ys[i], ys[i - 1] + minStep);

        var overflow = ys[^1] - (maxY - half);
        if (overflow > 0)
        {
            ys[^1] -= overflow;
            for (var i = ys.Length - 2; i >= 0; i--)
                ys[i] = Math.Min(ys[i], ys[i + 1] - minStep);
            if (ys[0] < half)
            {
                var shift = half - ys[0];
                for (var i = 0; i < ys.Length; i++) ys[i] += shift;
            }
        }

        for (var i = 0; i < ordered.Count; i++) result[ordered[i]] = ys[i];
        return result;
    }
}
