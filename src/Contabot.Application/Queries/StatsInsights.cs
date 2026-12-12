namespace Contabot.Application.Queries;

public enum InsightKind { Good, Watch, Info }

public sealed record Insight(InsightKind Kind, string Title, string Detail);

/// <summary>
/// Lecturas en lenguaje llano de lo que dicen las cifras: qué mirar y por qué. El formato de importes lo pone quien llama
/// (la capa de aplicación no conoce los símbolos de moneda).
/// </summary>
public static class StatsInsights
{
    public static IReadOnlyList<Insight> Build(StatsReport r, Func<decimal, string> money)
    {
        var list = new List<Insight>();
        if (!r.HasData) return list;

        // 1. ¿Se ahorra o se gasta de más?
        if (r.SavingsRate is { } rate)
        {
            var saved = r.AvgIncome - r.AvgExpenses;
            if (rate >= 0.2m)
                list.Add(new(InsightKind.Good, $"Ahorras el {Pct(rate)} de lo que ingresas",
                    $"Media de {money(saved)} al mes. Por encima del 20\u00A0% que suele recomendarse."));
            else if (rate >= 0)
                list.Add(new(InsightKind.Info, $"Ahorras el {Pct(rate)} de lo que ingresas",
                    $"Media de {money(saved)} al mes. Llegar al 20\u00A0% supondría {money(r.AvgIncome * 0.2m - saved)} más al mes."));
            else
                list.Add(new(InsightKind.Watch, "Gastas más de lo que ingresas",
                    $"De media te faltan {money(-saved)} al mes: se financia con ahorros o con deuda."));
        }
        else if (r.AvgExpenses > 0)
            list.Add(new(InsightKind.Info, "No hay ingresos registrados en este periodo",
                $"Gastas {money(r.AvgExpenses)} al mes de media. Registra tus ingresos para ver tu tasa de ahorro."));

        // 2. Tres meses seguidos subiendo el gasto.
        var done = r.Series.Where(s => !s.InProgress).TakeLast(4).ToList();
        if (done.Count == 4 && done[0].Expenses < done[1].Expenses && done[1].Expenses < done[2].Expenses && done[2].Expenses < done[3].Expenses)
            list.Add(new(InsightKind.Watch, "Tu gasto lleva tres meses subiendo",
                $"De {money(done[0].Expenses)} a {money(done[3].Expenses)} al mes."));

        // 3. Dónde se concentra.
        if (r.Categories.FirstOrDefault(c => c.Name != "Otras") is { Share: >= 0.3m } top)
            list.Add(new(InsightKind.Info, $"{top.Name} concentra el {Pct(top.Share)} de tu gasto",
                $"{money(top.AveragePerMonth)} al mes de media."));

        // 4. Lo que más ha subido.
        var riser = r.Categories.Where(c => c.ChangePercent is >= 0.2m && c.PreviousAverage is > 0 && c.AveragePerMonth - c.PreviousAverage >= r.AvgExpenses * 0.02m)
            .OrderByDescending(c => c.AveragePerMonth - c.PreviousAverage!.Value).FirstOrDefault();
        if (riser is not null)
            list.Add(new(InsightKind.Watch, $"{riser.Name} ha subido un {Pct(riser.ChangePercent!.Value)}",
                $"{money(riser.AveragePerMonth - riser.PreviousAverage!.Value)} más al mes que en el periodo anterior."));

        // …y lo que más ha bajado, para reconocer los avances.
        var faller = r.Categories.Where(c => c.ChangePercent is <= -0.2m && c.PreviousAverage is > 0 && c.PreviousAverage - c.AveragePerMonth >= r.AvgExpenses * 0.02m)
            .OrderBy(c => c.AveragePerMonth - c.PreviousAverage!.Value).FirstOrDefault();
        if (faller is not null)
            list.Add(new(InsightKind.Good, $"{faller.Name} ha bajado un {Pct(-faller.ChangePercent!.Value)}",
                $"{money(faller.PreviousAverage!.Value - faller.AveragePerMonth)} menos al mes que antes."));

        // 5. Microgastos.
        var m = r.Micro;
        if (m.Count > 0 && m.ShareOfSpending >= 0.03m)
        {
            list.Add(new(m.ShareOfSpending >= 0.1m ? InsightKind.Watch : InsightKind.Info,
                $"Tus microgastos suman {money(m.AnnualProjection)} al año",
                $"{m.Count} compras de {money(m.Threshold)} o menos: el {Pct(m.ShareOfMovements)} de tus movimientos, pero el {Pct(m.ShareOfSpending)} de tu dinero."));
            if (m.Payees.FirstOrDefault() is { } p)
                list.Add(new(InsightKind.Info, $"«{p.Name}» es tu microgasto más caro",
                    $"{p.Count} veces, {money(p.Average)} de media: {money(p.AnnualProjection)} al año a este ritmo."));
        }

        return list;
    }

    private static string Pct(decimal fraction) => $"{Math.Round(fraction * 100, 0):0}\u00A0%";
}
