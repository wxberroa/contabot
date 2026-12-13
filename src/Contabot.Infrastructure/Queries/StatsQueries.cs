using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

/// <summary>Carga los datos de una moneda y delega el cálculo en <see cref="StatsCalculator"/> (que es puro y se prueba aparte).</summary>
internal sealed class StatsQueries(ContabotDbContext db) : IStatsQueries
{
    private const string NoPayee = "Sin comercio";

    public async Task<StatsReport> GetAsync(StatsRequest request, CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking().ToListAsync(ct);
        var own = accounts.Where(a => a.Kind != AccountKind.Expense && a.Kind != AccountKind.Revenue && a.IsActive).ToList();

        // Mismo criterio que el Resumen: una sola moneda (sin tipos de cambio no se pueden sumar), la más usada por defecto.
        var defaultCode = (await db.Currencies.AsNoTracking().Where(c => c.IsDefault).Select(c => c.Id).ToListAsync(ct))
            .Select(c => c.Code).FirstOrDefault() ?? Currency.Eur.Code;
        var inUse = own.GroupBy(a => a.Currency.Code)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key != defaultCode).ThenBy(g => g.Key)
            .Select(g => g.Key).ToList();
        var code = request.Currency?.Trim().ToUpperInvariant() is { Length: > 0 } c ? c : inUse.FirstOrDefault() ?? defaultCode;
        var currency = Currency.Of(code);

        var main = own.Where(a => a.Currency == currency).ToList();
        var names = accounts.ToDictionary(a => a.Id, a => a.Name);
        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(x => x.Id, x => x.Name, ct);

        var rows = await db.Transactions.AsNoTracking()
            .Where(t => t.Amount.Currency == currency && t.Date <= request.Today)
            .Select(t => new { t.Date, t.Amount.Amount, t.Type, t.SourceAccountId, t.DestinationAccountId, t.CategoryId, t.Description })
            .ToListAsync(ct);

        var transactions = rows.Select(t =>
        {
            var destination = names.GetValueOrDefault(t.DestinationAccountId, NoPayee);
            // Sin comercio indicado, la descripción es lo único que distingue un gasto de otro.
            if (destination == NoPayee && !string.IsNullOrWhiteSpace(t.Description)) destination = t.Description.Trim();
            var category = t.CategoryId is { } id && categories.TryGetValue(id, out var name) ? name : StatsCalculator.Uncategorized;
            return new StatTransaction(t.Date, t.Amount, t.Type, t.SourceAccountId, t.DestinationAccountId, destination, category);
        }).ToList();

        var statAccounts = main
            .Select(a => new StatAccount(a.Id, a.Group == AccountGroup.Liability ? -a.OpeningBalance.Amount : a.OpeningBalance.Amount, a.OpeningDate))
            .ToList();

        return StatsCalculator.Build(request, code, inUse.Order().ToList(), transactions, statAccounts);
    }
}
