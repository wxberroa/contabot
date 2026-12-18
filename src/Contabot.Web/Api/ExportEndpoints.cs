using System.Globalization;
using System.Text;
using Contabot.Application.Queries;
using Contabot.Domain.Transactions;

namespace Contabot.Web.Api;

public static class ExportEndpoints
{
    /// <summary>
    /// Exporta todos los movimientos en CSV con las columnas de Firefly III, que el importador ya entiende
    /// (type, date, amount, currency_code, description, source_name, destination_name, category_name).
    /// Sesión por cookie (política por defecto); lo exportado es solo lo que la persona ya puede ver.
    /// </summary>
    public static IEndpointRouteBuilder MapExports(this IEndpointRouteBuilder app)
    {
        app.MapGet("/exportar/movimientos.csv", async (IFinanceQueries queries, TimeProvider clock, CancellationToken ct) =>
        {
            var sb = new StringBuilder("﻿");
            sb.Append("type,date,amount,currency_code,description,source_name,destination_name,category_name\r\n");

            const int page = 1000;
            for (var skip = 0; ; skip += page)
            {
                var rows = await queries.GetTransactionsAsync(new TransactionFilter(Take: page, Skip: skip), ct);
                foreach (var t in rows.OrderBy(t => t.Date))
                {
                    var type = t.Type switch { TransactionType.Income => "deposit", TransactionType.Expense => "withdrawal", _ => "transfer" };
                    sb.AppendJoin(',', Cell(type), Cell(t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                        Cell(t.Amount.ToString("0.00", CultureInfo.InvariantCulture)), Cell(t.Currency), Cell(t.Description),
                        Cell(t.SourceName), Cell(t.DestinationName), Cell(t.CategoryName ?? string.Empty)).Append("\r\n");
                }
                if (rows.Count < page) break;
            }

            var name = $"contabot-movimientos-{clock.GetLocalNow():yyyyMMdd}.csv";
            return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", name);
        });
        return app;
    }

    // Campos con comillas y comillas dobles escapadas; un prefijo evita que Excel ejecute fórmulas.
    private static string Cell(string value)
    {
        if (value.Length > 0 && value[0] is '=' or '+' or '@' or '\t' or '\r') value = "'" + value;
        return "\"" + value.Replace("\"", "\"\"") + "\"";
    }
}
