using Contabot.Application.Queries;
using Contabot.Domain.Goals;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

internal sealed class GoalQueries(ContabotDbContext db, IFinanceQueries finance) : IGoalQueries
{
    public async Task<IReadOnlyList<GoalDto>> ListAsync(DateOnly today, CancellationToken ct = default)
    {
        var goals = await db.Goals.AsNoTracking().Where(g => !g.IsArchived).ToListAsync(ct);
        if (goals.Count == 0) return [];

        var balances = (await finance.GetOwnAccountsAsync(ct)).ToDictionary(a => a.Id);
        return goals.Select(g =>
        {
            AccountDto? account = g.AccountId is { } id && balances.TryGetValue(id, out var a) ? a : null;
            // Con cuenta asociada el avance es su saldo (un saldo negativo no resta de la meta).
            var saved = account is not null ? Math.Max(account.SignedBalance, 0m) : g.Saved.Amount;
            var remaining = Math.Max(g.Target.Amount - saved, 0m);
            return new GoalDto(g.Id, g.Name, g.Target.Currency.Code, g.Target.Amount, saved, g.TargetDate,
                g.AccountId, account?.Name,
                g.TargetDate is { } date ? GoalMath.MonthsLeft(today, date) : null,
                GoalMath.MonthlyNeeded(remaining, g.TargetDate, today));
        })
        .OrderBy(g => g.IsComplete)
        .ThenBy(g => g.TargetDate ?? DateOnly.MaxValue)
        .ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)
        .ToList();
    }
}
