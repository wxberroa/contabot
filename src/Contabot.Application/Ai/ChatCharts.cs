using System.Text.RegularExpressions;

namespace Contabot.Application.Ai;

public enum ChatChartKind { Columns, Line, Bars }

/// <param name="Role">"income", "expense" o "accent": la interfaz decide el color y el nombre; así el modelo no toca la línea gráfica.</param>
public sealed record ChatChartSeries(string Role, IReadOnlyList<decimal> Values);

/// <summary>
/// Una gráfica que pidió el modelo, ya con los datos reales. El modelo solo elige cuál (por su id); las cifras salen de
/// Contabot, nunca del texto del modelo, y cada pantalla (web, Android) la dibuja con su propio estilo.
/// </summary>
/// <param name="Dates">Eje de tiempo (columnas y línea): un mes, o un día si <paramref name="Daily"/>.</param>
/// <param name="Names">Eje de nombres (barras por categoría).</param>
/// <param name="From">Solo en las gráficas que el modelo pidió con la herramienta <c>grafica</c>: el rango y la agrupación (dia, semana, mes).</param>
public sealed record ChatChart(
    string Id, ChatChartKind Kind, string Currency, bool Daily,
    IReadOnlyList<DateOnly> Dates, IReadOnlyList<string> Names, IReadOnlyList<ChatChartSeries> Series, bool LastInProgress,
    DateOnly? From = null, DateOnly? To = null, string? Grain = null);

/// <summary>El catálogo de gráficas del chat, y cómo se piden: <c>[[grafica:id]]</c> o <c>[[grafica:id:MONEDA]]</c> en la respuesta.</summary>
public static partial class ChatCharts
{
    public const string IncomeExpenses = "ingresos-gastos";
    public const string NetWorth = "patrimonio";
    public const string DailySpending = "gasto-diario";
    public const string MonthSpending = "gasto-mes";
    public const string Categories = "categorias";
    public const int MaxPerAnswer = 2;
    private const int MaxCategories = 8;

    public static readonly IReadOnlyList<string> Ids = [IncomeExpenses, NetWorth, DailySpending, MonthSpending, Categories];

    [GeneratedRegex(@"\[\[\s*grafica\s*:\s*([a-z-]+)\s*(?::\s*([A-Za-z]{3,4}))?\s*\]\]", RegexOptions.IgnoreCase)]
    private static partial Regex Marker();

    [GeneratedRegex(@"gr[aá]fic|diagrama|chart|plot", RegexOptions.IgnoreCase)]
    private static partial Regex Asked();

    /// <summary>Quita los marcadores del texto y devuelve las gráficas pedidas (sin repetir, solo ids conocidos).</summary>
    public static (string Text, IReadOnlyList<ChatChart> Charts) Extract(string text, string question, ChatData data, IReadOnlyList<AiTurn>? history = null)
    {
        var charts = new List<ChatChart>();
        foreach (Match m in Marker().Matches(text))
            if (charts.Count < MaxPerAnswer && Build(m.Groups[1].Value.ToLowerInvariant(), m.Groups[2].Value, data) is { } chart
                && !charts.Any(c => c.Id == chart.Id && c.Currency == chart.Currency))
                charts.Add(chart);
        var clean = Marker().Replace(text, string.Empty).Trim();

        // Un modelo pequeño a veces explica la gráfica y se olvida del marcador: si la pregunta la pedía, se deduce de ella.
        if (charts.Count == 0 && (Asked().IsMatch(question) || IsFollowUp(question, history)) && Build(GuessId(question), null, data) is { } guessed) charts.Add(guessed);
        return (clean, charts);
    }

    /// <summary>El texto sin los marcadores <c>[[grafica:…]]</c> (las gráficas de la herramienta no los necesitan).</summary>
    public static string StripMarkers(string text) => Marker().Replace(text, string.Empty).Trim();

    /// <summary>¿La pregunta pide una gráfica (o sigue la anterior)? Sirve para cargar los datos de las gráficas solo cuando hacen falta.</summary>
    public static bool Wants(string question, IReadOnlyList<AiTurn>? history) => Asked().IsMatch(question) || IsFollowUp(question, history);

    /// <summary>Marcadores de las gráficas que acompañaron una respuesta, para que el modelo vea en el historial que ya dio una.</summary>
    public static string WithMarkers(string text, IEnumerable<ChatChart> charts) =>
        string.Join('\n', new[] { text }.Concat(charts.Select(c => $"[[grafica:{c.Id}:{c.Currency}]]")));

    [GeneratedRegex(@"gast|ingres|categor|\bmes\b|d[ií]as?\b|patrimonio|ahorro", RegexOptions.IgnoreCase)]
    private static partial Regex Topic();

    /// <summary>«Solo los del mes» tras una gráfica: una petición corta sobre el mismo tema, cuando la respuesta anterior llevaba gráfica.</summary>
    private static bool IsFollowUp(string question, IReadOnlyList<AiTurn>? history) =>
        history is { Count: > 0 } && history[^1] is { FromUser: false } last && last.Text.Contains("[[grafica:", StringComparison.Ordinal)
        && question.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length <= 10 && !question.Contains('?') && Topic().IsMatch(question);

    /// <summary>Qué gráfica pide una pregunta, por sus palabras (cuando el modelo no la nombró).</summary>
    public static string GuessId(string question)
    {
        var q = question.ToLowerInvariant();
        if (q.Contains("patrimonio") || q.Contains("net worth")) return NetWorth;
        if (q.Contains("categor")) return Categories;
        var income = q.Contains("ingres") || q.Contains("income");
        var spending = q.Contains("gast") || q.Contains("spend") || q.Contains("expens");
        if (spending && !income && Regex.IsMatch(q, @"\bmes\b|month")) return MonthSpending;
        if (q.Contains("diari") || q.Contains("por día") || q.Contains("por dia") || q.Contains("daily") || (spending && !income)) return DailySpending;
        return IncomeExpenses;
    }

    public static ChatChart? Build(string id, string? currency, ChatData data)
    {
        if (data.Currencies.Count == 0) return null;
        var c = data.Currencies.FirstOrDefault(x => string.Equals(x.Code, currency, StringComparison.OrdinalIgnoreCase)) ?? data.Currencies[0];
        switch (id)
        {
            case IncomeExpenses when c.Months.Series.Count > 0:
                var months = c.Months.Series;
                return new ChatChart(id, ChatChartKind.Columns, c.Code, false, months.Select(s => s.Month).ToList(), [],
                    [new("income", months.Select(s => s.Income).ToList()), new("expense", months.Select(s => s.Expenses).ToList())], months[^1].InProgress);
            case NetWorth when c.Months.Series.Count > 1:
                return new ChatChart(id, ChatChartKind.Line, c.Code, false, c.Months.Series.Select(s => s.Month).ToList(), [],
                    [new("accent", c.Months.Series.Select(s => s.NetWorth).ToList())], false);
            case DailySpending when c.Last30.Series.Count > 0:
                return new ChatChart(id, ChatChartKind.Columns, c.Code, true, c.Last30.Series.Select(s => s.Month).ToList(), [],
                    [new("expense", c.Last30.Series.Select(s => s.Expenses).ToList())], false);
            case MonthSpending when c.MonthToDate is { Series.Count: > 0 }:
                return new ChatChart(id, ChatChartKind.Columns, c.Code, true, c.MonthToDate.Series.Select(s => s.Month).ToList(), [],
                    [new("expense", c.MonthToDate.Series.Select(s => s.Expenses).ToList())], false);
            case Categories when c.Last30.Categories.Count > 0:
                // En el modo por días, AveragePerMonth es el total del periodo.
                var top = c.Last30.Categories.OrderByDescending(x => x.AveragePerMonth).Take(MaxCategories).ToList();
                return new ChatChart(id, ChatChartKind.Bars, c.Code, false, [], top.Select(x => x.Name).ToList(),
                    [new("expense", top.Select(x => x.AveragePerMonth).ToList())], false);
            default:
                return null;
        }
    }
}
