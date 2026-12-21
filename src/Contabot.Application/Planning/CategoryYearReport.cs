using System.Globalization;
using System.Text;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Planning;

/// <summary>Una categoría con lo que sumó cada mes del año (índice 0 = enero).</summary>
public sealed record CategoryYearRow(string Name, bool Uncategorized, IReadOnlyList<decimal> Months)
{
    public decimal Total => Months.Sum();
}

/// <summary>Informe de un año en una moneda: ingresos y gastos por categoría y mes. Las transferencias no cuentan.</summary>
public sealed record CategoryYearReport(
    int Year, string Currency, IReadOnlyList<CategoryYearRow> Income, IReadOnlyList<CategoryYearRow> Expenses)
{
    public decimal IncomeTotal => Income.Sum(r => r.Total);
    public decimal ExpenseTotal => Expenses.Sum(r => r.Total);
    public bool IsEmpty => Income.Count == 0 && Expenses.Count == 0;
}

public static class CategoryYearReportBuilder
{
    public const string NoCategory = "Sin categoría";

    public static CategoryYearReport Build(int year, string currency, IEnumerable<TransactionDto> transactions)
    {
        var inYear = transactions
            .Where(t => t.Date.Year == year && string.Equals(t.Currency, currency, StringComparison.OrdinalIgnoreCase)
                        && t.Type is TransactionType.Income or TransactionType.Expense)
            .ToList();
        return new CategoryYearReport(year, currency,
            Rows(inYear.Where(t => t.Type == TransactionType.Income)),
            Rows(inYear.Where(t => t.Type == TransactionType.Expense)));
    }

    /// <summary>Mayor a menor total; «Sin categoría» al final aunque sea la más grande, para que no tape a las demás.</summary>
    private static List<CategoryYearRow> Rows(IEnumerable<TransactionDto> transactions) =>
    [
        .. transactions
            .GroupBy(t => t.CategoryId)
            .Select(g =>
            {
                var months = new decimal[12];
                foreach (var t in g) months[t.Date.Month - 1] += t.Amount;
                return new CategoryYearRow(g.Key is null ? NoCategory : g.First().CategoryName ?? NoCategory, g.Key is null, months);
            })
            .OrderBy(r => r.Uncategorized)
            .ThenByDescending(r => r.Total)
            .ThenBy(r => r.Name, StringComparer.CurrentCultureIgnoreCase),
    ];

    /// <summary>CSV para una hoja de cálculo o un contador: una fila por categoría con los doce meses y el total.</summary>
    public static string ToCsv(CategoryYearReport report)
    {
        var sb = new StringBuilder("\uFEFFtype,category,");
        for (var m = 1; m <= 12; m++) sb.Append($"{report.Year}-{m:00},");
        sb.Append("total,currency_code\r\n");

        foreach (var (type, rows) in new[] { ("income", report.Income), ("expense", report.Expenses) })
            foreach (var row in rows)
            {
                sb.Append(type).Append(',').Append(Cell(row.Uncategorized ? Tr.T(NoCategory) : row.Name)).Append(',');
                foreach (var amount in row.Months) sb.Append(Money(amount)).Append(',');
                sb.Append(Money(row.Total)).Append(',').Append(Cell(report.Currency)).Append("\r\n");
            }
        return sb.ToString();
    }

    private static string Money(decimal value) => value.ToString("0.00", CultureInfo.InvariantCulture);

    // Comillas dobles escapadas; un prefijo evita que la hoja de cálculo ejecute una fórmula.
    private static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '@' or '-' or '\t' or '\r') value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}

public interface ICategoryYearReports
{
    Task<CategoryYearReport> GetAsync(int year, string currency, CancellationToken ct = default);
}

/// <summary>Lee los movimientos del año por páginas y arma el informe; no hay una consulta propia que mantener.</summary>
public sealed class CategoryYearReports(IFinanceQueries finance) : ICategoryYearReports
{
    private const int Page = 1000;

    public async Task<CategoryYearReport> GetAsync(int year, string currency, CancellationToken ct = default)
    {
        var all = new List<TransactionDto>();
        var skip = 0;
        while (true)
        {
            var rows = await finance.GetTransactionsAsync(
                new TransactionFilter(new DateOnly(year, 1, 1), new DateOnly(year, 12, 31), Take: Page, Skip: skip), ct);
            all.AddRange(rows);
            if (rows.Count < Page) break;
            skip += Page;
        }
        return CategoryYearReportBuilder.Build(year, currency, all);
    }
}
