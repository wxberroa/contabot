using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

internal sealed class RecurringQueries(ContabotDbContext db) : IRecurringQueries
{
    public async Task<IReadOnlyList<RecurringDto>> ListAsync(CancellationToken ct = default) =>
        await (
            from r in db.RecurringTransactions.AsNoTracking()
            join s in db.Accounts on r.SourceAccountId equals s.Id
            join d in db.Accounts on r.DestinationAccountId equals d.Id
            join c in db.Categories on r.CategoryId equals c.Id into cats
            from c in cats.DefaultIfEmpty()
            orderby r.IsActive descending, r.NextDue, r.Description
            select new RecurringDto(r.Id, r.Description, r.Amount.Amount, r.Amount.Currency.Code, r.Type,
                r.SourceAccountId, s.Name, r.DestinationAccountId, d.Name,
                r.CategoryId, c != null ? c.Name : null,
                r.Frequency, r.NextDue, r.EndDate, r.IsActive, r.LastError, r.Anchor))
            .ToListAsync(ct);
}

internal sealed class BudgetQueries(ContabotDbContext db) : IBudgetQueries
{
    public async Task<BudgetOverview> GetAsync(DateOnly month, string currency, CancellationToken ct = default)
    {
        var cur = Currency.Of(currency);
        var from = new DateOnly(month.Year, month.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var categories = await db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
        var limits = await db.Budgets.AsNoTracking().Where(b => b.Limit.Currency == cur).ToListAsync(ct);
        var spent = await db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Expense && t.Amount.Currency == cur
                        && t.CategoryId != null && t.Date >= from && t.Date <= to)
            .GroupBy(t => t.CategoryId!.Value)
            .Select(g => new { Id = g.Key, Total = g.Sum(t => t.Amount.Amount) })
            .ToDictionaryAsync(x => x.Id, x => x.Total, ct);

        var budgets = new List<BudgetLine>();
        var unbudgeted = new List<BudgetLine>();
        foreach (var c in categories)
        {
            var used = spent.GetValueOrDefault(c.Id);
            var budget = limits.FirstOrDefault(b => b.CategoryId == c.Id);
            if (budget is not null)
                budgets.Add(new BudgetLine(budget.Id, c.Id, c.Name, c.Color, budget.Limit.Amount, used));
            else if (used > 0)
                unbudgeted.Add(new BudgetLine(null, c.Id, c.Name, c.Color, 0m, used));
        }

        return new BudgetOverview(cur.Code, from,
            budgets.OrderByDescending(b => b.Limit == 0 ? 0 : b.Spent / b.Limit).ToList(),
            unbudgeted.OrderByDescending(b => b.Spent).ToList());
    }

    public async Task<IReadOnlyList<string>> CurrenciesAsync(CancellationToken ct = default) =>
        (await db.Accounts.AsNoTracking()
            .Where(a => a.Kind != AccountKind.Expense && a.Kind != AccountKind.Revenue && a.IsActive)
            .Select(a => a.Currency).Distinct().ToListAsync(ct))
        .Select(c => c.Code).Order().ToList();
}

internal sealed class CategoryQueries(ContabotDbContext db) : ICategoryQueries
{
    public async Task<IReadOnlyList<CategoryUsageDto>> ListWithUsageAsync(CancellationToken ct = default) =>
        await db.Categories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new CategoryUsageDto(c.Id, c.Name, c.Color,
                db.Transactions.Count(t => t.CategoryId == c.Id),
                db.Budgets.Count(b => b.CategoryId == c.Id),
                db.CategoryRules.Count(r => r.CategoryId == c.Id)))
            .ToListAsync(ct);
}

internal sealed class CategoryRuleQueries(ContabotDbContext db) : ICategoryRuleQueries
{
    public async Task<IReadOnlyList<RuleDto>> ListAsync(CancellationToken ct = default) =>
        await (from r in db.CategoryRules.AsNoTracking()
               join c in db.Categories on r.CategoryId equals c.Id
               orderby c.Name, r.Pattern
               select new RuleDto(r.Id, r.Pattern, c.Id, c.Name)).ToListAsync(ct);
}
