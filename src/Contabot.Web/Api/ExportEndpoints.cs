using Contabot.Web.Services;
using System.Globalization;
using System.Text;
using Contabot.Application.Abstractions;
using Contabot.Application.Respaldo;
using Contabot.Application.Planning;
using Contabot.Application.Queries;
using Microsoft.AspNetCore.Mvc;
using Contabot.Domain.Transactions;

namespace Contabot.Web.Api;

public static class ExportEndpoints
{
    /// <summary>
    /// Exporta todos los movimientos en CSV con las columnas de Firefly III, que el importador ya entiende
    /// (type, date, amount, currency_code, description, source_name, destination_name, category_name) más foreign_amount / foreign_currency_code
    /// en las transferencias entre monedas.
    /// Sesión por cookie (política por defecto); lo exportado es solo lo que la persona ya puede ver.
    /// </summary>
    public static IEndpointRouteBuilder MapExports(this IEndpointRouteBuilder app)
    {
        app.MapGet("/exportar/movimientos.csv", async (IFinanceQueries queries, TimeProvider clock, CancellationToken ct) =>
        {
            var sb = new StringBuilder("﻿");
            sb.Append("type,date,amount,currency_code,description,source_name,destination_name,category_name,foreign_amount,foreign_currency_code\r\n");

            const int page = 1000;
            for (var skip = 0; ; skip += page)
            {
                var rows = await queries.GetTransactionsAsync(new TransactionFilter(Take: page, Skip: skip), ct);
                foreach (var t in rows.OrderBy(t => t.Date))
                {
                    var type = t.Type switch { TransactionType.Income => "deposit", TransactionType.Expense => "withdrawal", _ => "transfer" };
                    sb.AppendJoin(',', Cell(type), Cell(t.Date.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture)),
                        Cell(t.Amount.ToString("0.00", CultureInfo.InvariantCulture)), Cell(t.Currency), Cell(t.Description),
                        Cell(t.SourceName), Cell(t.DestinationName), Cell(t.CategoryName ?? string.Empty),
                        Cell(t.DestinationAmount?.ToString("0.00", CultureInfo.InvariantCulture) ?? string.Empty), Cell(t.DestinationCurrency ?? string.Empty)).Append("\r\n");
                }
                if (rows.Count < page) break;
            }

            var name = $"contabot-movimientos-{clock.GetLocalNow():yyyyMMdd}.csv";
            return Results.File(Encoding.UTF8.GetBytes(sb.ToString()), "text/csv; charset=utf-8", name);
        });

        // Informe anual por categoría (CSV con los doce meses), para la declaración o el contador.
        app.MapGet("/exportar/informe-anual.csv", async (int? year, string? currency, ICategoryYearReports reports, IFinanceQueries finance,
            TimeProvider clock, CancellationToken ct) =>
        {
            var y = year is >= 1900 and <= 2200 ? year.Value : clock.GetLocalNow().Year;
            var code = string.IsNullOrWhiteSpace(currency) ? (await finance.GetDashboardAsync(new DateOnly(y, 1, 1), null, ct)).Currency : currency.Trim();
            var report = await reports.GetAsync(y, code, ct);
            return Results.File(Encoding.UTF8.GetBytes(CategoryYearReportBuilder.ToCsv(report)), "text/csv; charset=utf-8",
                $"contabot-informe-{y}-{code}.csv");
        });

        // Respaldo completo (todo, con usuarios y tokens), cifrado con una contraseña. POST con antiforgery para que
        // la contraseña no viaje en la URL; el comando exige rol de administrador.
        app.MapPost("/exportar/respaldo", async ([FromForm] string passphrase, ICommandHandler<CreateBackupCommand, byte[]> handler,
            TimeProvider clock, CancellationToken ct) =>
        {
            var result = await handler.HandleAsync(new CreateBackupCommand(passphrase), ct);
            if (result.IsFailure)
                return result.Error!.Code == "forbidden" ? Results.Forbid() : Results.BadRequest(Loc.OfError(result.Error));
            return Results.File(result.Value, "application/octet-stream", $"contabot-respaldo-{clock.GetLocalNow():yyyyMMdd-HHmm}.ctbk");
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
