using Contabot.Application.Abstractions;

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
                list.Add(new(InsightKind.Good, Tr.T("Ahorras el {0} de lo que ingresas", Pct(rate)),
                    Tr.T("Media de {0} al mes. Por encima del 20 % que suele recomendarse.", money(saved))));
            else if (rate >= 0)
                list.Add(new(InsightKind.Info, Tr.T("Ahorras el {0} de lo que ingresas", Pct(rate)),
                    Tr.T("Media de {0} al mes. Llegar al 20 % supondría {1} más al mes.", money(saved), money(r.AvgIncome * 0.2m - saved))));
            else
                list.Add(new(InsightKind.Watch, "Gastas más de lo que ingresas",
                    Tr.T("De media te faltan {0} al mes: se financia con ahorros o con deuda.", money(-saved))));
        }
        else if (r.AvgExpenses > 0)
            list.Add(new(InsightKind.Info, "No hay ingresos registrados en este periodo",
                Tr.T("Gastas {0} al mes de media. Registra tus ingresos para ver tu tasa de ahorro.", money(r.AvgExpenses))));

        // 2. Tres meses seguidos subiendo el gasto.
        var done = r.Series.Where(s => !s.InProgress).TakeLast(4).ToList();
        if (done.Count == 4 && done[0].Expenses < done[1].Expenses && done[1].Expenses < done[2].Expenses && done[2].Expenses < done[3].Expenses)
            list.Add(new(InsightKind.Watch, "Tu gasto lleva tres meses subiendo",
                Tr.T("De {0} a {1} al mes.", money(done[0].Expenses), money(done[3].Expenses))));

        // 3. Dónde se concentra.
        if (r.Categories.FirstOrDefault(c => c.Name != "Otras") is { Share: >= 0.3m } top)
            list.Add(new(InsightKind.Info, Tr.T("{0} concentra el {1} de tu gasto", top.Name, Pct(top.Share)),
                Tr.T("{0} al mes de media.", money(top.AveragePerMonth))));

        // 4. Lo que más ha subido.
        var riser = r.Categories.Where(c => c.ChangePercent is >= 0.2m && c.PreviousAverage is > 0 && c.AveragePerMonth - c.PreviousAverage >= r.AvgExpenses * 0.02m)
            .OrderByDescending(c => c.AveragePerMonth - c.PreviousAverage!.Value).FirstOrDefault();
        if (riser is not null)
            list.Add(new(InsightKind.Watch, Tr.T("{0} ha subido un {1}", riser.Name, Pct(riser.ChangePercent!.Value)),
                Tr.T("{0} más al mes que en el periodo anterior.", money(riser.AveragePerMonth - riser.PreviousAverage!.Value))));

        // …y lo que más ha bajado, para reconocer los avances.
        var faller = r.Categories.Where(c => c.ChangePercent is <= -0.2m && c.PreviousAverage is > 0 && c.PreviousAverage - c.AveragePerMonth >= r.AvgExpenses * 0.02m)
            .OrderBy(c => c.AveragePerMonth - c.PreviousAverage!.Value).FirstOrDefault();
        if (faller is not null)
            list.Add(new(InsightKind.Good, Tr.T("{0} ha bajado un {1}", faller.Name, Pct(-faller.ChangePercent!.Value)),
                Tr.T("{0} menos al mes que antes.", money(faller.PreviousAverage!.Value - faller.AveragePerMonth))));

        // 5. Microgastos.
        var m = r.Micro;
        if (m.Count > 0 && m.ShareOfSpending >= 0.03m)
        {
            list.Add(new(m.ShareOfSpending >= 0.1m ? InsightKind.Watch : InsightKind.Info,
                Tr.T("Tus microgastos suman {0} al año", money(m.AnnualProjection)),
                Tr.T("{0} compras de {1} o menos: el {2} de tus movimientos, pero el {3} de tu dinero.", m.Count, money(m.Threshold), Pct(m.ShareOfMovements), Pct(m.ShareOfSpending))));
            if (m.Payees is [var p, ..])
                list.Add(new(InsightKind.Info, Tr.T("«{0}» es tu microgasto más caro", p.Name),
                    Tr.T("{0} veces, {1} de media: {2} al año a este ritmo.", p.Count, money(p.Average), money(p.AnnualProjection))));
        }

        return list;
    }

    private static string Pct(decimal fraction) => $"{Math.Round(fraction * 100, 0):0}\u00A0%";
}
