using Contabot.Application.Queries;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

internal sealed class CurrencyQueries(ContabotDbContext db) : ICurrencyQueries
{
    public async Task<IReadOnlyList<CurrencyDto>> ListAsync(CancellationToken ct = default)
    {
        var usage = await db.Accounts.AsNoTracking()
            .GroupBy(a => a.Currency)
            .Select(g => new { Code = g.Key, Count = g.Count() })
            .ToListAsync(ct);
        var counts = usage.ToDictionary(x => x.Code.Code, x => x.Count);

        var rows = await db.Currencies.AsNoTracking().ToListAsync(ct);
        return rows
            .OrderByDescending(c => c.IsDefault).ThenByDescending(c => c.IsEnabled).ThenBy(c => c.Id.Code)
            .Select(c => new CurrencyDto(c.Id.Code, c.Name, c.Symbol, c.Country, c.DecimalPlaces,
                c.IsEnabled, c.IsDefault, counts.GetValueOrDefault(c.Id.Code)))
            .ToList();
    }
}
