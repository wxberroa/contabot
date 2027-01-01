using System.Globalization;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Domain.Security;

namespace Contabot.Web.Api;

/// <summary>Estadísticas y resumen: solo lectura, cada uno con su permiso.</summary>
internal static class ApiReportEndpoints
{
    public static RouteGroupBuilder MapReportEndpoints(this RouteGroupBuilder api)
    {
        api.MapGet("/stats", async (
                    [AsParameters] StatsServices services, CancellationToken ct,
                    int? months, int? days, bool? monthToDate, string? currency, decimal? microThreshold) =>
            {
                var today = DateOnly.FromDateTime(services.Clock.GetLocalNow().DateTime);
                // «Este mes»: del día 1 a hoy, comparado con el mismo tramo del mes anterior.
                var toDate = monthToDate == true;
                int? period = days is > 0 ? Math.Min(days.Value, 366) : null;
                if (toDate) period = today.Day;
                return Results.Ok(await services.Stats.GetAsync(new StatsRequest(today, Math.Clamp(months ?? 6, 1, 24), currency, microThreshold, period, toDate), ct));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.StatsRead))
            .WithSummary("Estadísticas de los últimos meses (1 a 24, por defecto 6) o, con days, de los últimos N días frente a los N anteriores (o, con monthToDate=true, lo que va del mes frente al mismo tramo del anterior), en una divisa: ingresos, gastos, ahorro, patrimonio, categorías y gastos hormiga.");

        api.MapGet("/summary", async (
                    IFinanceQueries queries, TimeProvider clock, CancellationToken ct, string? month, string? currency) =>
            {
                var today = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                var target = today;
                if (!string.IsNullOrWhiteSpace(month) && !TryParseMonth(month, out target))
                    return ApiEndpoints.Problem(Error.Validation("month debe tener el formato AAAA-MM (por ejemplo 2026-12)."));

                var first = new DateOnly(target.Year, target.Month, 1);
                return Results.Ok(ApiSummary.From(await queries.GetDashboardAsync(first, currency, ct), first));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.SummaryRead))
            .WithSummary("Resumen de un mes (por defecto el actual) en una divisa: activos, deudas, patrimonio, ingresos, gastos y gasto por categoría.");

        api.MapGet("/budgets", async (
                    IBudgetQueries budgets, IFinanceQueries finance, TimeProvider clock, CancellationToken ct, string? month, string? currency) =>
            {
                var target = DateOnly.FromDateTime(clock.GetLocalNow().DateTime);
                if (!string.IsNullOrWhiteSpace(month) && !TryParseMonth(month, out target))
                    return ApiEndpoints.Problem(Error.Validation("month debe tener el formato AAAA-MM (por ejemplo 2026-12)."));

                var first = new DateOnly(target.Year, target.Month, 1);
                // Sin moneda, la misma que elige el resumen (la predeterminada o la más usada).
                var code = string.IsNullOrWhiteSpace(currency) ? (await finance.GetDashboardAsync(first, null, ct)).Currency : currency;
                return Results.Ok(ApiBudgets.From(await budgets.GetAsync(first, code, ct)));
            })
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.SummaryRead))
            .WithSummary("Presupuestos de un mes (por defecto el actual) en una divisa: límite, gastado y porcentaje por categoría.");

        api.MapGet("/upcoming", async (IUpcomingQueries upcoming, TimeProvider clock, CancellationToken ct, int? days) =>
                Results.Ok(ApiUpcoming.From(await upcoming.GetAsync(
                    DateOnly.FromDateTime(clock.GetLocalNow().DateTime), Math.Clamp(days ?? 14, 1, 90), ct))))
            .RequireAuthorization(ApiAuth.PolicyFor(ApiScope.SummaryRead))
            .WithSummary("Próximos pagos (1 a 90 días, por defecto 14): recurrentes que tocan y fechas límite de tarjetas con lo que queda por pagar de su corte; más lo fijo que queda este mes.");

        return api;
    }

    /// <summary>Servicios de /stats agrupados para no alargar la firma; los parámetros de consulta siguen sueltos.</summary>
    private sealed record StatsServices(IStatsQueries Stats, TimeProvider Clock);

    private static bool TryParseMonth(string text, out DateOnly month) =>
        DateOnly.TryParseExact(text.Trim(), "yyyy-MM", CultureInfo.InvariantCulture, DateTimeStyles.None, out month);
}
